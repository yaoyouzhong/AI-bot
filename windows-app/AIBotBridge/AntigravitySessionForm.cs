namespace AIBotBridge;

internal sealed class AntigravitySessionForm : Form
{
    private readonly TextBox executable = new() { ReadOnly = true, Dock = DockStyle.Fill, Name = "antigravity-executable" };
    private readonly TextBox workspace = new() { ReadOnly = true, Dock = DockStyle.Fill, Name = "antigravity-workspace" };
    private readonly TextBox draft = new() { Multiline = true, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Vertical,
        MaxLength = 2000, Name = "antigravity-local-draft", AcceptsReturn = true };
    private readonly Label status = WrappedLabel("antigravity-status");
    private readonly CheckBox shareTab5=new(){Name="antigravity-share-tab5",AutoSize=false,Dock=DockStyle.Fill,UseMnemonic=false,TextAlign=ContentAlignment.MiddleLeft,Checked=false};
    private readonly Func<Tab5Service?>? tab5Target;
    private Tab5Service? sharedTab5;
    private AntigravityAcpConnection? sharedConnection;
    private bool changingShare,connectionSelected;
    private readonly Button start = new(){Name="antigravity-start"}, disconnect = new(){Name="antigravity-disconnect"},
        copy = new(){Name="antigravity-copy"}, guide = new(), chooseExecutable = new(), chooseWorkspace = new();
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 350 };
    private AntigravityAcpConnection? connection;
    private readonly bool previewOnly;
    private AntigravitySessionState? previewState;
    private bool cleanedUp;
    internal AntigravitySessionForm(bool previewOnly=false,Func<Tab5Service?>? tab5Target=null)
    {
        this.previewOnly=previewOnly;this.tab5Target=tab5Target;
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(680, 595);
        MinimumSize = new Size(600, 470);
        ShowInTaskbar = false;
        UiText.Bind(this, form => form.Text = UiText.Get("antigravity.session.title"));
        var grid = new TableLayoutPanel { Name="antigravity-layout", Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 1, RowCount = 12 };
        Controls.Add(grid);
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        // Text is measured, not clipped to fixed heights. The status gets its
        // own full-width row independently of the localized action buttons.
        var textRows = new Dictionary<int,Label>();
        var actionRows = new List<Control>();
        for (int i = 0; i < 12; i++)
            grid.RowStyles.Add(i == 10 ? new RowStyle(SizeType.Percent, 100) :
                i is 0 or 1 or 3 or 5 or 7 or 8 or 9 ? new RowStyle(SizeType.Absolute, 24) :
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
        grid.Controls.Add(LabelFor("antigravity.session.scope","antigravity-scope",0),0,0);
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
        grid.Controls.Add(Buttons(start,disconnect),0,6);
        UiText.SetText(shareTab5,"antigravity.session.share_tab5_status");shareTab5.CheckedChanged+=(_,_)=>ShareChanged();
        grid.Controls.Add(shareTab5,0,7);
        grid.Controls.Add(LabelFor("antigravity.session.share_tab5_status_note","antigravity-share-tab5-note",8),0,8);
        grid.Controls.Add(LabelFor("antigravity.session.draft_help","antigravity-draft-help",9),0,9);
        grid.Controls.Add(draft,0,10);
        Bind(copy,"antigravity.session.copy",(_,_)=>CopyDraft());
        Bind(guide,"antigravity.session.guide",(_,_)=>OpenGuide());
        grid.Controls.Add(Buttons(copy,guide),0,11);

        // Reflow against the actual native client width and control font.
        // Labels use the GDI word-break renderer, without ellipsis. The
        // percent-height editor receives the remaining space; reserve enough
        // height at minimum width for the notes and a usable draft.
        bool fitting = false;
        int Logical(int value) => (int)Math.Ceiling(value * DeviceDpi / 96.0);
        int RowHeight(Label label,int width) =>
            WrappedTextHeight(label,Math.Max(1,width-label.Margin.Horizontal)) + label.Margin.Vertical + Logical(3);
        int ShareHeight(int width)=>Math.Max(shareTab5.Font.Height+Logical(8),TextRenderer.MeasureText(shareTab5.Text,shareTab5.Font,
            new Size(Math.Max(1,width-shareTab5.Margin.Horizontal-shareTab5.Font.Height-Logical(18)),int.MaxValue),
            TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix).Height+Logical(6))+shareTab5.Margin.Vertical;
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
                int shareHeight=ShareHeight(width);
                if(grid.RowStyles[7].Height!=shareHeight){grid.RowStyles[7].Height=shareHeight;changed=true;}
                int minWidth=Logical(570), minBodyWidth=Math.Max(1,minWidth-grid.Padding.Horizontal);
                int minHeight=grid.Padding.Vertical+Logical(100)+draft.Margin.Vertical+
                    textRows.Values.Sum(label=>RowHeight(label,minBodyWidth))+ShareHeight(minBodyWidth)+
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
        grid.Layout+=(_,_)=>FitRows();
        grid.ClientSizeChanged+=(_,_)=>FitRows();
        Shown+=(_,_)=>FitRows();
        UiText.Bind(status, _ => RefreshStatus());
        draft.TextChanged += (_,_)=> RefreshStatus();
        timer.Tick += (_,_)=> RefreshStatus(); timer.Start();
        FormClosing += (_,e)=>{
            if(!previewOnly && e.CloseReason==CloseReason.UserClosing && !string.IsNullOrEmpty(draft.Text) &&
                MessageBox.Show(this,UiText.Get("antigravity.session.discard_confirm"),Text,
                    MessageBoxButtons.OKCancel,MessageBoxIcon.Information)!=DialogResult.OK)e.Cancel=true;
        };
        FormClosed+=(_,_)=>StopSharing();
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
        if(previewOnly)return;
        using var dialog = new OpenFileDialog { CheckFileExists = true, Multiselect = false, Filter = "Antigravity CLI (agy.exe)|agy.exe" };
        if (dialog.ShowDialog(this) == DialogResult.OK && AntigravityAcpConnection.ValidExecutable(dialog.FileName) && executable.Text!=dialog.FileName)
        {StopSharing();connectionSelected=false;executable.Text = dialog.FileName;}
        RefreshStatus();
    }
    private void ChooseWorkspace()
    {
        if(previewOnly)return;
        using var dialog = new FolderBrowserDialog { ShowNewFolderButton = false };
        if (dialog.ShowDialog(this) == DialogResult.OK && workspace.Text!=dialog.SelectedPath){StopSharing();connectionSelected=false;workspace.Text=dialog.SelectedPath;}
        RefreshStatus();
    }
    private async Task ConnectAsync()
    {
        if (previewOnly || !start.Enabled) return;
        if (MessageBox.Show(this, UiText.Get("antigravity.session.connect_confirm"), Text,
                MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK) return;
        StopSharing();connection?.Dispose();
        var owned = new AntigravityAcpConnection();
        connection = owned;connectionSelected=true;
        var opening = owned.OpenAsync(executable.Text, workspace.Text);
        RefreshStatus();
        await opening;
        if (!IsDisposed && ReferenceEquals(owned,connection)) RefreshStatus();
    }
    private void Disconnect()
    {
        StopSharing();connectionSelected=false;connection?.Dispose();
        RefreshStatus();
    }
    private void OpenGuide()
    {
        if(previewOnly)return;
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://antigravity.google/docs/cli/acp/"){UseShellExecute=true}); }
        catch(System.ComponentModel.Win32Exception){
            MessageBox.Show(this,UiText.Get("antigravity.session.guide_failed"),Text,MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }
    }
    private void CopyDraft()
    {
        // Explicit local copy only; never inspect clipboard, simulate keys, paste or submit.
        if(previewOnly)return;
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
        executable.Text=@"C:\Synthetic\agy.exe";workspace.Text=@"C:\Synthetic\Project";draft.Text="合成草稿 / Synthetic draft";
        previewState=value;RefreshStatus();
    }
    protected override void Dispose(bool disposing)
    {
        if(disposing&&!cleanedUp){cleanedUp=true;StopSharing();timer.Stop();timer.Dispose();connection?.Dispose();connection=null;}
        base.Dispose(disposing);
    }
    private void StopSharing(){
        if(sharedTab5 is not null&&sharedConnection is not null)sharedTab5.StopAntigravityShare(sharedConnection);
        sharedTab5=null;sharedConnection=null;
        changingShare=true;try{shareTab5.Checked=false;}finally{changingShare=false;}
    }
    private void ShareChanged(){
        if(changingShare||previewOnly)return;
        if(!shareTab5.Checked){StopSharing();return;}
        var target=tab5Target?.Invoke();var owner=connection;
        if(connectionSelected&&target is not null&&owner is not null&&target.ShareAntigravity(owner,owner.State,begin:true)){
            sharedTab5=target;sharedConnection=owner;
        }else StopSharing();
    }
    private void RefreshSharing(AntigravitySessionState state){
        if(previewOnly){shareTab5.Enabled=state!=AntigravitySessionState.Idle;return;}
        var target=tab5Target?.Invoke();var owner=connection;
        bool available=connectionSelected&&owner is not null&&target?.AntigravitySharingAvailable==true;
        if(sharedTab5 is not null&&(!available||!ReferenceEquals(target,sharedTab5)||!ReferenceEquals(owner,sharedConnection)||
            !shareTab5.Checked||!sharedTab5.ShareAntigravity(sharedConnection!,state,begin:false)))StopSharing();
        shareTab5.Enabled=available;
    }
    private void RefreshStatus()
    {
        var state = previewState ?? connection?.State ?? AntigravitySessionState.Idle;
        var caption=UiText.Get("antigravity.session.state." + state.ToString().ToLowerInvariant());
        if(status.Text!=caption)status.Text=caption;
        RefreshSharing(state);
        bool active = state is AntigravitySessionState.Connecting or AntigravitySessionState.Connected;
        start.Enabled = !active && (previewOnly ? executable.Text.Length>0 : AntigravityAcpConnection.ValidExecutable(executable.Text) && Directory.Exists(workspace.Text));
        disconnect.Enabled = active;
        chooseExecutable.Enabled = chooseWorkspace.Enabled = !active;
        copy.Enabled = !string.IsNullOrWhiteSpace(draft.Text) && System.Text.Encoding.UTF8.GetByteCount(draft.Text) <= 2000;
    }
}
