namespace AIBotBridge;

internal sealed class AntigravitySessionForm : Form
{
    private readonly TextBox executable = new() { ReadOnly = true, Dock = DockStyle.Fill, Name = "antigravity-executable" };
    private readonly TextBox workspace = new() { ReadOnly = true, Dock = DockStyle.Fill, Name = "antigravity-workspace" };
    private readonly TextBox draft = new() { Multiline = true, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Vertical,
        MaxLength = 2000, Name = "antigravity-local-draft", AcceptsReturn = true };
    private readonly Label status = WrappedLabel("antigravity-status");
    private readonly CheckBox shareTab5=new(){Name="antigravity-share-tab5",AutoSize=false,Dock=DockStyle.Fill,UseMnemonic=false,TextAlign=ContentAlignment.MiddleLeft,Checked=false};
    private readonly CheckBox sharePreview=new(){Name="antigravity-share-reviewed",AutoSize=false,Dock=DockStyle.Fill,UseMnemonic=false,TextAlign=ContentAlignment.MiddleLeft,Checked=false};
    private readonly Func<Tab5Service?>? tab5Target;
    private Tab5Service? sharedTab5;
    private AntigravityAcpConnection? sharedConnection;
    private Tab5Service? previewTab5;
    private AntigravityAcpConnection? previewOwner;
    private IReadOnlyList<AntigravityApprovedPreview>? sharedPreview;
    private bool changingShare,changingPreview,connectionSelected,browsing;
    private CancellationTokenSource? browseCancellation;
    private IReadOnlyList<AntigravityApprovedPreview>? reviewedPreview;
    private AntigravitySessionState? localNotice;
    internal IReadOnlyList<AntigravityApprovedPreview>? ReviewedPreview=>connection?.Replays is not null?reviewedPreview:null;
    private readonly Button start = new(){Name="antigravity-start"}, disconnect = new(){Name="antigravity-disconnect"},
        copy = new(){Name="antigravity-copy"}, guide = new(), chooseExecutable = new(), chooseWorkspace = new(),
        browse=new(){Name="antigravity-browse-saved"},review=new(){Name="antigravity-review-history"};
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 350 };
    private AntigravityAcpConnection? connection;
    private readonly bool previewOnly;
    private readonly object? readRequest;
    private readonly Tab5Service? requestService;
    private bool RequestedReadOnly=>readRequest is not null;
    private bool RequestCurrent()=>!RequestedReadOnly||previewOnly||
        requestService is not null&&ReferenceEquals(tab5Target?.Invoke(),requestService)&&requestService.AntigravityReadRequestCurrent(readRequest!);
    private bool CanRead()=>!previewOnly&&!cleanedUp&&!IsDisposed&&!Disposing&&RequestCurrent();
    private void EndRequest(){if(readRequest is not null)requestService?.EndAntigravityReadRequest(readRequest);}
    internal static string SafeProjectLabel(string basename,string fallback)
    {
        if(string.IsNullOrWhiteSpace(basename)||basename is "." or ".." ||
            basename.Any(c=>!char.IsLetterOrDigit(c)&&c is not (' ' or '-' or '_' or '.')))return fallback;
        return AntigravityPreviewText.Safe(basename,AntigravityTab5ReviewedShare.MaximumProjectTitleBytes)??fallback;
    }
    private string ProjectLabel()=>SafeProjectLabel(Path.GetFileName(Path.TrimEndingDirectorySeparator(workspace.Text)),
        UiText.Get("antigravity.session.project_unknown"));
    private AntigravitySessionState? previewState;
    private bool cleanedUp;
    internal AntigravitySessionForm(bool previewOnly=false,Func<Tab5Service?>? tab5Target=null,object? readRequest=null)
    {
        this.previewOnly=previewOnly;this.tab5Target=tab5Target;this.readRequest=readRequest;requestService=readRequest is not null?tab5Target?.Invoke():null;
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = RequestedReadOnly?FormStartPosition.CenterScreen:FormStartPosition.CenterParent;
        ClientSize = new Size(700, RequestedReadOnly?500:700);
        MinimumSize = new Size(600, 470);
        ShowInTaskbar = false;
        UiText.Bind(this, form => form.Text = UiText.Get(RequestedReadOnly?"antigravity.session.request_title":"antigravity.session.title"));
        var grid = new TableLayoutPanel { Name="antigravity-layout", Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 1, RowCount = RequestedReadOnly?12:15 };
        Controls.Add(grid);
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        // Text is measured, not clipped to fixed heights. The status gets its
        // own full-width row independently of the localized action buttons.
        var textRows = new Dictionary<int,Label>();
        var actionRows = new List<Control>();
        for (int i = 0; i < grid.RowCount; i++)
            grid.RowStyles.Add(i == 13 ? new RowStyle(SizeType.Percent, 100) :
                i is 0 or 1 or 3 or 5 or 8 or 9 or 10 or 11 or 12 ? new RowStyle(SizeType.Absolute, 24) :
                    new RowStyle(SizeType.AutoSize));
        Label LabelFor(string key, string name, int row) {
            var label = WrappedLabel(name);
            UiText.Bind(label, l => l.Text = UiText.Get(key));
            textRows.Add(row,label);
            return label;
        }
        void Bind(Button button, string key, EventHandler click) {
            button.AutoSize = true; button.MinimumSize = new Size(100,32); button.Margin = new Padding(0,0,8,0);
            UiText.Bind(button, b => b.Text = UiText.Get(key)); button.Click += click;
        }
        Control PathRow(TextBox path, Button choose) {
            var row = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = new Padding(0,0,0,6) };
            row.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100)); row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            path.Margin = new Padding(0,4,8,4); row.Controls.Add(path,0,0); row.Controls.Add(choose,1,0);
            actionRows.Add(row);return row;
        }
        Control Buttons(params Button[] buttons) {
            var row = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = new Padding(0,0,0,6) };
            row.Controls.AddRange(buttons);actionRows.Add(row);return row;
        }
        grid.Controls.Add(LabelFor(RequestedReadOnly?"antigravity.session.request_scope":"antigravity.session.scope","antigravity-scope",0),0,0);
        grid.Controls.Add(LabelFor("antigravity.session.executable","antigravity-executable-label",1),0,1);
        Bind(chooseExecutable,"antigravity.session.browse",(_,_)=>ChooseExecutable());
        grid.Controls.Add(PathRow(executable, chooseExecutable),0,2);
        grid.Controls.Add(LabelFor("antigravity.session.workspace","antigravity-workspace-label",3),0,3);
        Bind(chooseWorkspace,"antigravity.session.browse",(_,_)=>ChooseWorkspace());
        grid.Controls.Add(PathRow(workspace, chooseWorkspace),0,4);
        textRows.Add(5,status);
        grid.Controls.Add(status,0,5);
        Bind(start,"antigravity.session.start",async(_,_)=>await ConnectAsync());
        Bind(disconnect,"antigravity.session.disconnect",(_,_)=>Disconnect());
        grid.Controls.Add(RequestedReadOnly?Buttons(disconnect):Buttons(start,disconnect),0,6);
        Bind(browse,"antigravity.session.browse_saved",async(_,_)=>await BrowseSavedAsync());
        Bind(review,"antigravity.session.review_history",(_,_)=>ReviewHistory());
        grid.Controls.Add(Buttons(browse,review),0,7);
        UiText.SetText(shareTab5,"antigravity.session.share_tab5_status");shareTab5.CheckedChanged+=(_,_)=>ShareChanged();
        grid.Controls.Add(shareTab5,0,8);
        grid.Controls.Add(LabelFor("antigravity.session.share_tab5_status_note","antigravity-share-tab5-note",9),0,9);
        UiText.SetText(sharePreview,"antigravity.session.share_reviewed");sharePreview.CheckedChanged+=(_,_)=>PreviewSharingChanged();
        grid.Controls.Add(sharePreview,0,10);
        grid.Controls.Add(LabelFor("antigravity.session.share_reviewed_note","antigravity-share-preview-note",11),0,11);
        if(!RequestedReadOnly){
            grid.Controls.Add(LabelFor("antigravity.session.draft_help","antigravity-draft-help",12),0,12);
            grid.Controls.Add(draft,0,13);
            Bind(copy,"antigravity.session.copy",(_,_)=>CopyDraft());
            Bind(guide,"antigravity.session.guide",(_,_)=>OpenGuide());
            grid.Controls.Add(Buttons(copy,guide),0,14);
        }else{start.Visible=copy.Visible=guide.Visible=draft.Visible=false;}

        // Reflow against the actual native client width and control font.
        // Labels use the GDI word-break renderer, without ellipsis. The
        // percent-height editor receives the remaining space; reserve enough
        // height at minimum width for the notes and a usable draft.
        bool fitting = false;
        int Logical(int value) => (int)Math.Ceiling(value * DeviceDpi / 96.0);
        int RowHeight(Label label,int width) =>
            WrappedTextHeight(label,Math.Max(1,width-label.Margin.Horizontal)) + label.Margin.Vertical + Logical(3);
        int ShareHeight(CheckBox box,int width)=>Math.Max(box.Font.Height+Logical(8),TextRenderer.MeasureText(box.Text,box.Font,
            new Size(Math.Max(1,width-box.Margin.Horizontal-box.Font.Height-Logical(18)),int.MaxValue),
            TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix).Height+Logical(6))+box.Margin.Vertical;
        void FitRows() {
            if(fitting || cleanedUp || IsDisposed || Disposing || grid.ClientSize.Width<=grid.Padding.Horizontal)return;
            fitting=true;
            try {
                int width=grid.ClientSize.Width-grid.Padding.Horizontal;
                bool changed=false;
                foreach(var (row,label) in textRows) {
                    int height=RowHeight(label,width);
                    if(grid.RowStyles[row].Height!=height){grid.RowStyles[row].Height=height;changed=true;}
                }
                int shareHeight=ShareHeight(shareTab5,width),reviewHeight=ShareHeight(sharePreview,width);
                if(grid.RowStyles[8].Height!=shareHeight){grid.RowStyles[8].Height=shareHeight;changed=true;}
                if(grid.RowStyles[10].Height!=reviewHeight){grid.RowStyles[10].Height=reviewHeight;changed=true;}
                int minWidth=Logical(570), minBodyWidth=Math.Max(1,minWidth-grid.Padding.Horizontal);
                int minHeight=grid.Padding.Vertical+(RequestedReadOnly?0:Logical(100)+draft.Margin.Vertical)+
                    textRows.Values.Sum(label=>RowHeight(label,minBodyWidth))+ShareHeight(shareTab5,minBodyWidth)+ShareHeight(sharePreview,minBodyWidth)+
                    actionRows.Sum(row=>row.GetPreferredSize(new Size(minBodyWidth,0)).Height+row.Margin.Vertical);
                var minimum=SizeFromClientSize(new Size(minWidth,Math.Max(Logical(425),minHeight)));
                if(MinimumSize!=minimum)MinimumSize=minimum;
                if(changed)grid.PerformLayout();
            }finally{fitting=false;}
        }
        foreach(var label in textRows.Values) {
            label.TextChanged+=(_,_)=>FitRows();
            label.FontChanged+=(_,_)=>FitRows();
        }
        shareTab5.TextChanged+=(_,_)=>FitRows();shareTab5.FontChanged+=(_,_)=>FitRows();
        sharePreview.TextChanged+=(_,_)=>FitRows();sharePreview.FontChanged+=(_,_)=>FitRows();
        grid.Layout+=(_,_)=>FitRows();
        grid.ClientSizeChanged+=(_,_)=>FitRows();
        Shown+=(_,_)=>FitRows();
        UiText.Bind(status, _ => RefreshStatus());
        draft.TextChanged += (_,_)=> RefreshStatus();
        timer.Tick += (_,_)=>{if(!RequestCurrent()){Close();return;}RefreshStatus();}; timer.Start();
        FormClosing += (_,e)=>{
            if(!previewOnly && !RequestedReadOnly && e.CloseReason==CloseReason.UserClosing && !string.IsNullOrEmpty(draft.Text) &&
                MessageBox.Show(this,UiText.Get("antigravity.session.discard_confirm"),Text,
                    MessageBoxButtons.OKCancel,MessageBoxIcon.Information)!=DialogResult.OK)e.Cancel=true;
        };
        FormClosed+=(_,_)=>{StopSharing();EndRequest();};
        RefreshStatus();FitRows();
    }

    private static Label WrappedLabel(string name) => new() {
        Name=name, Dock=DockStyle.Fill, AutoSize=false, AutoEllipsis=false, UseMnemonic=false,
        UseCompatibleTextRendering=false, TextAlign=ContentAlignment.TopLeft, Margin=new Padding(0,3,0,4)
    };
    internal static int WrappedTextHeight(Label label,int width) =>
        TextRenderer.MeasureText(label.Text,label.Font,new Size(Math.Max(1,width-label.Padding.Horizontal),int.MaxValue),
            TextFormatFlags.WordBreak|TextFormatFlags.TextBoxControl|TextFormatFlags.NoPrefix).Height+label.Padding.Vertical;

    private void ChooseExecutable()
    {
        if(!CanRead())return;
        using var dialog = new OpenFileDialog { CheckFileExists = true, Multiselect = false, Filter = "Antigravity CLI (agy.exe)|agy.exe" };
        if (dialog.ShowDialog(this) == DialogResult.OK && CanRead() && AntigravityAcpConnection.ValidExecutable(dialog.FileName) && executable.Text!=dialog.FileName)
        {ResetSelection();executable.Text = dialog.FileName;}
        if(CanRead())RefreshStatus();
    }
    private void ChooseWorkspace()
    {
        if(!CanRead())return;
        using var dialog = new FolderBrowserDialog { ShowNewFolderButton = false };
        if (dialog.ShowDialog(this) == DialogResult.OK && CanRead() && workspace.Text!=dialog.SelectedPath){ResetSelection();workspace.Text=dialog.SelectedPath;}
        if(CanRead())RefreshStatus();
    }
    private async Task ConnectAsync()
    {
        if (RequestedReadOnly || !CanRead() || !start.Enabled) return;
        if (MessageBox.Show(this, UiText.Get("antigravity.session.connect_confirm"), Text,
                MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK || !CanRead()) return;
        ResetSelection();
        var owned = new AntigravityAcpConnection();
        connection = owned;connectionSelected=true;
        var opening = owned.OpenAsync(executable.Text, workspace.Text);
        RefreshStatus();
        await opening;
        if (!IsDisposed && ReferenceEquals(owned,connection)) RefreshStatus();
    }
    private void Disconnect()
    {
        ResetSelection();localNotice=AntigravitySessionState.Disconnected;
        RefreshStatus();
    }
    private void ResetSelection(){
        StopSharing();reviewedPreview=null;localNotice=null;connectionSelected=false;
        connection?.Dispose();connection=null;
    }
    private bool Confirm(string key)=>MessageBox.Show(this,UiText.Get(key),Text,MessageBoxButtons.OKCancel,MessageBoxIcon.Information)==DialogResult.OK;
    private async Task BrowseSavedAsync(){
        if(!CanRead()||!browse.Enabled||!Confirm("antigravity.session.browse_confirm")||!CanRead())return;
        ResetSelection();browsing=true;var cancellation=new CancellationTokenSource();browseCancellation=cancellation;
        var selectedExecutable=executable.Text;var selectedDirectory=workspace.Text;RefreshStatus();
        AntigravitySessionList list;
        try {list=await AntigravityAcpConnection.BrowseAsync(selectedExecutable,selectedDirectory,cancellation.Token);}
        finally {if(ReferenceEquals(browseCancellation,cancellation)){browseCancellation=null;browsing=false;}cancellation.Dispose();}
        if(!CanRead())return;
        if(list.State!=AntigravitySessionState.Connected){
            localNotice=list.State;RefreshStatus();MessageBox.Show(this,UiText.Get("antigravity.session.state."+list.State.ToString().ToLowerInvariant()),Text,MessageBoxButtons.OK,MessageBoxIcon.Information);return;
        }
        if(list.Choices.Count==0){
            RefreshStatus();MessageBox.Show(this,UiText.Get("antigravity.session.list_empty"),Text,MessageBoxButtons.OK,MessageBoxIcon.Information);return;
        }
        // The locally browsed list is not shared or persisted. No default selection.
        browsing=true;RefreshStatus();
        var choices=ChooseSaved(list);
        browsing=false;if(!CanRead())return;RefreshStatus();
        if(choices is null||!CanRead()||!Confirm("antigravity.session.load_confirm")||!CanRead()||executable.Text!=selectedExecutable||workspace.Text!=selectedDirectory)return;
        ResetSelection();var owned=new AntigravityAcpConnection();connection=owned;connectionSelected=true;
        var loading=owned.OpenSelectedAsync(selectedExecutable,selectedDirectory,choices);
        RefreshStatus();await loading;
        if(!IsDisposed&&ReferenceEquals(connection,owned))RefreshStatus();
    }
    private Form SelectionDialog(string titleKey){
        var dialog=new Form{Text=UiText.Get(titleKey),StartPosition=FormStartPosition.CenterParent,ClientSize=new Size(600,420),
            MinimumSize=new Size(480,340),AutoScaleMode=AutoScaleMode.Dpi,ShowInTaskbar=false};
        return dialog;
    }
    private static FlowLayoutPanel SelectionActions(Form dialog,out Button accept){
        var row=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,FlowDirection=FlowDirection.RightToLeft,WrapContents=false};
        var cancel=new Button{Text=UiText.Get("common.cancel"),AutoSize=true,MinimumSize=new Size(100,32),DialogResult=DialogResult.Cancel};
        accept=new Button{Text=UiText.Get("antigravity.session.confirm"),AutoSize=true,MinimumSize=new Size(100,32),DialogResult=DialogResult.OK,Enabled=false};
        row.Controls.Add(cancel);row.Controls.Add(accept);dialog.CancelButton=cancel;dialog.AcceptButton=accept;return row;
    }
    private IReadOnlyList<AntigravitySessionChoice>? ChooseSaved(AntigravitySessionList result){
        using var dialog=SelectionDialog("antigravity.session.select_saved_title");
        var grid=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(12),ColumnCount=1,RowCount=4};
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));grid.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute,48));grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        dialog.Controls.Add(grid);
        var note=new Label{Text=result.Partial?UiText.Get("antigravity.session.list_partial"):"",AutoSize=true,Dock=DockStyle.Fill};
        var list=new ListBox{Dock=DockStyle.Fill,HorizontalScrollbar=true,SelectionMode=SelectionMode.MultiExtended};
        string Display(int index)=>result.Choices[index].Title??UiText.Get("antigravity.session.untitled")+" · "+(index+1).ToString();
        for(int i=0;i<result.Choices.Count;i++)list.Items.Add(Display(i));
        var detail=new TextBox{ReadOnly=true,Multiline=true,Dock=DockStyle.Fill,ScrollBars=ScrollBars.Vertical};
        grid.Controls.Add(note,0,0);grid.Controls.Add(list,0,1);grid.Controls.Add(detail,0,2);
        grid.Controls.Add(SelectionActions(dialog,out var ok),0,3);
        list.SelectedIndexChanged+=(_,_)=>{
            ok.Enabled=list.SelectedIndices.Count is >=1 and <=AntigravityPreviewText.MaxSelectedSessions;
            detail.Text=string.Join(Environment.NewLine,list.SelectedIndices.Cast<int>().Select(Display));
        };
        return dialog.ShowDialog(this)==DialogResult.OK&&ok.Enabled?list.SelectedIndices.Cast<int>().Select(i=>result.Choices[i]).ToArray():null;
    }
    private static string HistoryBody(AntigravityApprovedPreview approved,int index)
    {
        var parts=new List<string>{(index+1).ToString()+". "+approved.Title};
        if(approved.Filtered)parts.Add(UiText.Get("antigravity.session.history_filtered"));
        if(approved.Truncated)parts.Add(UiText.Get("antigravity.session.history_truncated"));
        if(approved.Messages.Count==0)parts.Add(UiText.Get("antigravity.session.reviewed_empty"));
        parts.AddRange(approved.Messages.Select(m=>UiText.Get("antigravity.session."+m.Role)+": "+m.Text));
        return string.Join(Environment.NewLine+Environment.NewLine,parts);
    }
    private void ReviewHistory(){
        var owner=connection;if(!CanRead()||owner?.Replays is not {} replays)return;
        // Changing reviewed selections immediately revokes prior paired grant.
        StopPreviewSharing();reviewedPreview=null;RefreshStatus();
        var approvals=new List<AntigravityApprovedPreview>();
        for(int i=0;i<replays.Count;i++){
            var replay=replays[i];
            var approved=new AntigravityApprovedPreview(replay.Title??UiText.Get("antigravity.session.untitled"),replay.Messages,replay.Filtered,replay.Truncated);
            using var dialog=SelectionDialog("antigravity.session.review_title");
            var grid=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(12),ColumnCount=1,RowCount=3};
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute,85));grid.RowStyles.Add(new RowStyle(SizeType.Percent,100));grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            dialog.Controls.Add(grid);
            grid.Controls.Add(new Label{Text=UiText.Get("antigravity.session.review_note"),Dock=DockStyle.Fill,UseMnemonic=false},0,0);
            var body=new TextBox{ReadOnly=true,Multiline=true,Dock=DockStyle.Fill,ScrollBars=ScrollBars.Vertical,
                MaxLength=int.MaxValue,Text=HistoryBody(approved,i)};
            grid.Controls.Add(body,0,1);
            var actions=SelectionActions(dialog,out var ok);actions.Controls[0].Text=UiText.Get("antigravity.session.review_skip");
            grid.Controls.Add(actions,0,2);
            // Title-only approval is truthful only when omission was reported.
            ok.Enabled=approved.Messages.Count>0||approved.Filtered||approved.Truncated;
            var result=dialog.ShowDialog(this);
            if(!CanRead()||!ReferenceEquals(connection,owner)||!ReferenceEquals(owner.Replays,replays))return;
            if(result==DialogResult.OK&&ok.Enabled)approvals.Add(approved);
        }
        reviewedPreview=approvals.Count>0?approvals.AsReadOnly():null;RefreshStatus();
    }
    private bool ConfirmPreview(IReadOnlyList<AntigravityApprovedPreview> approved,string? projectLabel){
        using var dialog=SelectionDialog("antigravity.session.review_title");
        var grid=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(12),ColumnCount=1,RowCount=3};
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute,80));grid.RowStyles.Add(new RowStyle(SizeType.Percent,100));grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        dialog.Controls.Add(grid);
        grid.Controls.Add(new Label{Text=UiText.Get("antigravity.session.share_reviewed_confirm"),Dock=DockStyle.Fill,UseMnemonic=false},0,0);
        var body=new TextBox{ReadOnly=true,Multiline=true,Dock=DockStyle.Fill,ScrollBars=ScrollBars.Vertical,MaxLength=int.MaxValue,
            Text=(projectLabel is null?"":string.Format(UiText.Get("antigravity.session.project_label"),projectLabel)+Environment.NewLine+Environment.NewLine)+
                string.Join(Environment.NewLine+Environment.NewLine,approved.Select(HistoryBody))};
        grid.Controls.Add(body,0,1);grid.Controls.Add(SelectionActions(dialog,out var ok),0,2);ok.Enabled=true;
        return dialog.ShowDialog(this)==DialogResult.OK;
    }
    private void StopPreviewSharing(){
        if(previewTab5 is not null&&previewOwner is not null)previewTab5.StopAntigravityPreview(previewOwner);
        previewTab5=null;previewOwner=null;sharedPreview=null;
        changingPreview=true;try{sharePreview.Checked=false;}finally{changingPreview=false;}
    }
    private void PreviewSharingChanged(){
        if(changingPreview)return;
        if(previewOnly){changingPreview=true;try{sharePreview.Checked=false;}finally{changingPreview=false;}return;}
        if(!sharePreview.Checked){StopPreviewSharing();return;}
        var target=tab5Target?.Invoke();var owner=connection;var approved=ReviewedPreview;
        if(!CanRead()||target is null||owner is null||approved is null||!shareTab5.Checked){StopPreviewSharing();return;}
        var projectLabel=RequestedReadOnly?ProjectLabel():null;var selectedDirectory=workspace.Text;
        // Capture the exact opaque pairing/registration/status grant BEFORE
        // opening a nested modal run loop. Never recapture after confirmation:
        // the service must compare that same recipient when committing.
        var consent=ConfirmBoundPreview(
            ()=>target.CaptureAntigravityPreviewRecipient(owner),
            ()=>ConfirmPreview(approved,projectLabel),
            ()=>CanRead()&&workspace.Text==selectedDirectory&&sharePreview.Checked&&shareTab5.Checked&&
                ReferenceEquals(connection,owner)&&owner.Replays is not null&&
                ReferenceEquals(ReviewedPreview,approved)&&ReferenceEquals(tab5Target?.Invoke(),target),
            recipient=>target.ShareAntigravityHistory(owner,approved,recipient,projectLabel,readRequest));
        if(consent!=PreviewConsentOutcome.Granted){
            StopPreviewSharing();
            if(consent==PreviewConsentOutcome.Unavailable&&!IsDisposed&&!Disposing)
                if(CanRead())MessageBox.Show(this,UiText.Get("antigravity.session.share_reviewed_unavailable"),Text,MessageBoxButtons.OK,MessageBoxIcon.Information);
            return;
        }
        previewTab5=target;previewOwner=owner;sharedPreview=approved;
    }
    internal enum PreviewConsentOutcome { Granted, Cancelled, Unavailable }
    internal static PreviewConsentOutcome ConfirmBoundPreview(Func<object?> capture,Func<bool> confirm,Func<bool> stillSelected,Func<object,bool> begin)
    {
        var recipient=capture();
        if(recipient is null)return PreviewConsentOutcome.Unavailable;
        if(!confirm())return PreviewConsentOutcome.Cancelled;
        if(!stillSelected())return PreviewConsentOutcome.Unavailable;
        return begin(recipient)?PreviewConsentOutcome.Granted:PreviewConsentOutcome.Unavailable;
    }
    private void RefreshPreviewSharing(AntigravitySessionState state){
        if(previewOnly){sharePreview.Enabled=state==AntigravitySessionState.Connected;return;}
        var target=tab5Target?.Invoke();var owner=connection;
        bool available=CanRead()&&shareTab5.Checked&&owner?.Replays is not null&&ReviewedPreview is not null&&state==AntigravitySessionState.Connected&&target?.AntigravitySharingAvailable==true;
        if(previewTab5 is not null&&(!available||!ReferenceEquals(previewTab5,target)||!ReferenceEquals(previewOwner,owner)||
            !ReferenceEquals(sharedPreview,ReviewedPreview)||!sharePreview.Checked||!previewTab5.ObserveAntigravityPreview(previewOwner!,true)))StopPreviewSharing();
        sharePreview.Enabled=available;
    }

    private void OpenGuide()
    {
        if(previewOnly||RequestedReadOnly)return;
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://antigravity.google/docs/cli/acp/"){UseShellExecute=true}); }
        catch(System.ComponentModel.Win32Exception){
            MessageBox.Show(this,UiText.Get("antigravity.session.guide_failed"),Text,MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }
    }
    private void CopyDraft()
    {
        // Explicit local copy only; never inspect clipboard, simulate keys, paste or submit.
        if(previewOnly||RequestedReadOnly)return;
        var text = draft.Text;
        if (string.IsNullOrWhiteSpace(text) || System.Text.Encoding.UTF8.GetByteCount(text) > 2000) return;
        if (MessageBox.Show(this, UiText.Get("antigravity.session.copy_confirm"), Text,
                MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK) return;
        try { Clipboard.SetText(text); }
        catch (System.Runtime.InteropServices.ExternalException) {
            MessageBox.Show(this, UiText.Get("antigravity.session.copy_failed"), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
    internal void SetPreview(AntigravitySessionState value)
    {
        if(!previewOnly)throw new InvalidOperationException();
        executable.Text=@"C:\Synthetic\agy.exe";workspace.Text=@"C:\Synthetic\Project";if(!RequestedReadOnly)draft.Text="合成草稿 / Synthetic draft";
        previewState=value;RefreshStatus();
    }
    protected override void Dispose(bool disposing)
    {
        if(disposing&&!cleanedUp){
            cleanedUp=true;browseCancellation?.Cancel();EndRequest();ResetSelection();timer.Stop();timer.Dispose();
            if(RequestedReadOnly){start.Dispose();copy.Dispose();guide.Dispose();draft.Dispose();}
        }
        base.Dispose(disposing);
    }
    private void StopSharing(){
        StopPreviewSharing();
        if(sharedTab5 is not null&&sharedConnection is not null)sharedTab5.StopAntigravityShare(sharedConnection);
        sharedTab5=null;sharedConnection=null;
        changingShare=true;try{shareTab5.Checked=false;}finally{changingShare=false;}
    }
    private bool ShareConnectionStatus(Tab5Service target,AntigravityAcpConnection owner,AntigravitySessionState state,bool begin)=>
        readRequest is null?target.ShareAntigravity(owner,state,begin):target.ShareAntigravityRequestedStatus(owner,state,begin,readRequest);
    private void ShareChanged(){
        if(changingShare||previewOnly)return;
        if(!shareTab5.Checked){StopSharing();return;}
        var target=tab5Target?.Invoke();var owner=connection;
        if(CanRead()&&connectionSelected&&target is not null&&owner is not null&&ShareConnectionStatus(target,owner,owner.State,begin:true)){
            sharedTab5=target;sharedConnection=owner;
        }else StopSharing();
    }
    private void RefreshSharing(AntigravitySessionState state){
        if(previewOnly){shareTab5.Enabled=state!=AntigravitySessionState.Idle;return;}
        var target=tab5Target?.Invoke();var owner=connection;
        bool available=CanRead()&&connectionSelected&&owner is not null&&target?.AntigravitySharingAvailable==true;
        if(sharedTab5 is not null&&(!available||!ReferenceEquals(target,sharedTab5)||!ReferenceEquals(owner,sharedConnection)||
            !shareTab5.Checked||!ShareConnectionStatus(sharedTab5,sharedConnection!,state,begin:false)))StopSharing();
        shareTab5.Enabled=available;
    }
    private void RefreshStatus()
    {
        var state = previewState ?? (browsing?AntigravitySessionState.Connecting:connection?.State??localNotice??AntigravitySessionState.Idle);
        var caption=UiText.Get("antigravity.session.state." + state.ToString().ToLowerInvariant());
        if(status.Text!=caption)status.Text=caption;
        RefreshSharing(state);
        bool active = state is AntigravitySessionState.Connecting or AntigravitySessionState.Connected;
        bool canOpen=!active && (previewOnly ? executable.Text.Length>0 : CanRead()&&AntigravityAcpConnection.ValidExecutable(executable.Text) && AntigravityAcpConnection.ValidWorkspace(workspace.Text));
        start.Enabled = !RequestedReadOnly&&canOpen;
        disconnect.Enabled = active&&!browsing;
        browse.Enabled=canOpen;
        if(connection?.Replays is null)reviewedPreview=null;
        review.Enabled=previewOnly?state==AntigravitySessionState.Connected:connection?.Replays is not null;
        RefreshPreviewSharing(state);
        chooseExecutable.Enabled = chooseWorkspace.Enabled = !active;
        copy.Enabled = !RequestedReadOnly&&!string.IsNullOrWhiteSpace(draft.Text) && System.Text.Encoding.UTF8.GetByteCount(draft.Text) <= 2000;
    }
}
