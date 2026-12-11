namespace AIBotBridge;

internal sealed class AntigravitySessionForm : Form
{
    private readonly TextBox executable = new() { ReadOnly = true, Dock = DockStyle.Fill, Name = "antigravity-executable" };
    private readonly TextBox workspace = new() { ReadOnly = true, Dock = DockStyle.Fill, Name = "antigravity-workspace" };
    private readonly TextBox draft = new() { Multiline = true, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Vertical,
        MaxLength = 2000, Name = "antigravity-local-draft", AcceptsReturn = true };
    private readonly Label status = new() { Name="antigravity-status", Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly Button start = new(){Name="antigravity-start"}, disconnect = new(){Name="antigravity-disconnect"},
        copy = new(){Name="antigravity-copy"}, guide = new(), chooseExecutable = new(), chooseWorkspace = new();
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 350 };
    private AntigravityAcpConnection? connection;
    private readonly bool previewOnly;
    private AntigravitySessionState? previewState;
    private bool cleanedUp;
    internal AntigravitySessionForm(bool previewOnly=false)
    {
        this.previewOnly=previewOnly;
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(620, 515);
        MinimumSize = new Size(620, 550);
        ShowInTaskbar = false;
        UiText.Bind(this, form => form.Text = UiText.Get("antigravity.session.title"));
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 1, RowCount = 9 };
        Controls.Add(grid);
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < 9; i++)
            grid.RowStyles.Add(i == 7 ? new RowStyle(SizeType.Percent, 100) :
                new RowStyle(SizeType.Absolute, new[] {90,24,36,24,36,42,67,0,44}[i]));
        Label LabelFor(string key) {
            var label = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
            UiText.Bind(label, l => l.Text = UiText.Get(key));
            return label;
        }
        void Bind(Button button, string key, EventHandler click) {
            button.AutoSize = true; button.MinimumSize = new Size(100,32); button.Margin = new Padding(0,0,8,0);
            UiText.Bind(button, b => b.Text = UiText.Get(key)); button.Click += click;
        }
        Control PathRow(TextBox path, Button choose) {
            var row = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100)); row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            path.Margin = new Padding(0,4,8,4); row.Controls.Add(path,0,0); row.Controls.Add(choose,1,0);
            return row;
        }
        Control Buttons(params Button[] buttons) {
            var row = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = Padding.Empty };
            row.Controls.AddRange(buttons); return row;
        }
        grid.Controls.Add(LabelFor("antigravity.session.scope"),0,0);
        grid.Controls.Add(LabelFor("antigravity.session.executable"),0,1);
        Bind(chooseExecutable,"antigravity.session.browse",(_,_)=>ChooseExecutable());
        grid.Controls.Add(PathRow(executable, chooseExecutable),0,2);
        grid.Controls.Add(LabelFor("antigravity.session.workspace"),0,3);
        Bind(chooseWorkspace,"antigravity.session.browse",(_,_)=>ChooseWorkspace());
        grid.Controls.Add(PathRow(workspace, chooseWorkspace),0,4);
        var controlRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
        controlRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); controlRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        controlRow.Controls.Add(status,0,0);
        Bind(start,"antigravity.session.start",async(_,_)=>await ConnectAsync());
        Bind(disconnect,"antigravity.session.disconnect",(_,_)=>Disconnect());
        var actionRow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = Padding.Empty };
        actionRow.Controls.AddRange([start, disconnect]); controlRow.Controls.Add(actionRow,1,0);
        grid.Controls.Add(controlRow,0,5);
        grid.Controls.Add(LabelFor("antigravity.session.draft_help"),0,6);
        grid.Controls.Add(draft,0,7);
        Bind(copy,"antigravity.session.copy",(_,_)=>CopyDraft());
        Bind(guide,"antigravity.session.guide",(_,_)=>OpenGuide());
        grid.Controls.Add(Buttons(copy,guide),0,8);
        UiText.Bind(status, _ => RefreshStatus());
        draft.TextChanged += (_,_)=> RefreshStatus();
        timer.Tick += (_,_)=> RefreshStatus(); timer.Start();
        FormClosing += (_,e)=>{
            if(!previewOnly && e.CloseReason==CloseReason.UserClosing && !string.IsNullOrEmpty(draft.Text) &&
                MessageBox.Show(this,UiText.Get("antigravity.session.discard_confirm"),Text,
                    MessageBoxButtons.OKCancel,MessageBoxIcon.Information)!=DialogResult.OK)e.Cancel=true;
        };
        RefreshStatus();
    }

    private void ChooseExecutable()
    {
        if(previewOnly)return;
        using var dialog = new OpenFileDialog { CheckFileExists = true, Multiselect = false, Filter = "Antigravity CLI (agy.exe)|agy.exe" };
        if (dialog.ShowDialog(this) == DialogResult.OK && AntigravityAcpConnection.ValidExecutable(dialog.FileName))
            executable.Text = dialog.FileName;
        RefreshStatus();
    }
    private void ChooseWorkspace()
    {
        if(previewOnly)return;
        using var dialog = new FolderBrowserDialog { ShowNewFolderButton = false };
        if (dialog.ShowDialog(this) == DialogResult.OK) workspace.Text = dialog.SelectedPath;
        RefreshStatus();
    }
    private async Task ConnectAsync()
    {
        if (previewOnly || !start.Enabled) return;
        if (MessageBox.Show(this, UiText.Get("antigravity.session.connect_confirm"), Text,
                MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK) return;
        connection?.Dispose();
        var owned = new AntigravityAcpConnection();
        connection = owned;
        var opening = owned.OpenAsync(executable.Text, workspace.Text);
        RefreshStatus();
        await opening;
        if (!IsDisposed && ReferenceEquals(owned,connection)) RefreshStatus();
    }
    private void Disconnect()
    {
        connection?.Dispose();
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
        if(disposing&&!cleanedUp){cleanedUp=true;timer.Stop();timer.Dispose();connection?.Dispose();connection=null;}
        base.Dispose(disposing);
    }
    private void RefreshStatus()
    {
        var state = previewState ?? connection?.State ?? AntigravitySessionState.Idle;
        status.Text = UiText.Get("antigravity.session.state." + state.ToString().ToLowerInvariant());
        bool active = state is AntigravitySessionState.Connecting or AntigravitySessionState.Connected;
        start.Enabled = !active && (previewOnly ? executable.Text.Length>0 : AntigravityAcpConnection.ValidExecutable(executable.Text) && Directory.Exists(workspace.Text));
        disconnect.Enabled = active;
        chooseExecutable.Enabled = chooseWorkspace.Enabled = !active;
        copy.Enabled = !string.IsNullOrWhiteSpace(draft.Text) && System.Text.Encoding.UTF8.GetByteCount(draft.Text) <= 2000;
    }
}
