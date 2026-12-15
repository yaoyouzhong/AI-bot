using System.Diagnostics;
using System.Text.RegularExpressions;

namespace AIBotBridge;

internal sealed class FirmwareFlashForm : Form
{
    private readonly Label _deviceLabel = UiText.Localize(new Label() { Text = "", AutoSize = true, AccessibleName = UiText.Get("flash.access.device"), Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 12, 0) },"flash.identifying");
    private readonly Label _deviceDetails = new() { AutoSize = true, Dock = DockStyle.Top };
    private readonly FlashDeviceSelection _selection;
    private IReadOnlyList<FlashUsbDevice> _devices = [];
    private readonly System.Windows.Forms.Timer _deviceTimer = new() { Interval = 750 };
    private bool _scanning;
    private readonly Button _refresh = UiText.Localize(new Button() { Text = "", AutoSize = true, Anchor = AnchorStyles.Right },"flash.refresh");
    private readonly TextBox _firmware = new() { ReadOnly = true, Dock = DockStyle.Fill, AccessibleName = UiText.Get("flash.access.file") };
    private readonly Button _browse = UiText.Localize(new Button() { Text = "", AutoSize = true },"flash.browse");
    private readonly Button _start = UiText.Localize(new Button() { Text = "", AutoSize = true, Enabled = false },"flash.start");
    private readonly CheckBox _backupBefore = UiText.Localize(new CheckBox { Name = "esp-backup-before", AutoSize = true, Margin = new Padding(0, 8, 0, 0) }, "flash.backup_before");
    private readonly Button _backup = UiText.Localize(new Button() { Text = "", AutoSize = true },"flash.backup");
    private readonly Button _cancel = UiText.Localize(new Button() { Text = "", AutoSize = true, Enabled = false },"flash.cancel");
    private readonly Label _status = new() { Text = "", AutoSize = true, Dock = DockStyle.Fill, ForeColor = Color.DimGray };
    private readonly ProgressBar _progress = new() { Dock = DockStyle.Fill, Height = 6, Margin = new Padding(0, 0, 0, 8) };
    private readonly TextBox _log = new() { Multiline = true, ReadOnly = true, WordWrap = false, ScrollBars = ScrollBars.Both, BorderStyle = BorderStyle.None, BackColor = Color.FromArgb(246, 248, 250), ForeColor = Color.FromArgb(86, 99, 111), Dock = DockStyle.Fill, Font = new Font("Microsoft YaHei UI", 8.5f), AccessibleName = UiText.Get("flash.access.log") };
    private string _firmwarePath = "";
    private readonly bool _preview;
    private readonly bool _bridgeRunning;
    private readonly Func<EspFlashUsbHandshake?>? _observeHandshake;
    private Func<string, Task<EspFlashUsbHandshake?>>? _queryHandshake;
    private bool _queryPending;
    private EspFlashReconnectReceipt? _reconnectReceipt;

    internal static FirmwareFlashForm Standalone(string? preferredPort, bool preview = false, string? testPipe = null) =>
        new(preview: preview, preferredPort: preferredPort)
        {
            _queryHandshake = identity => FlashUsbLease.QueryHandshakeAsync(identity, testPipe)
        };
    private EspFlashReconnectState? _reconnectState;
    private readonly Panel _details = new() { Dock = DockStyle.Fill, Visible = false };
    private readonly LinkLabel _more = UiText.Localize(new LinkLabel() { Text = "", AutoSize = true, Anchor = AnchorStyles.Right, LinkBehavior = LinkBehavior.NeverUnderline, LinkColor = Color.FromArgb(86, 99, 111) },"flash.more");
    private bool _busy;
    private bool _writing;
    private string _stageText = "";
    private UiText.Value? _stagePresentation;
    private void PresentStage() { if(_stagePresentation is {} value)UiText.SetText(_status,_lastProgressPercent>=0?UiText.Message("flash.stage.percent",value,_lastProgressPercent):value); }
    private long _lastProgressUpdate;
    private int _lastProgressPercent = -1;
    private CancellationTokenSource? _cancelSource;
    private bool _acceptance;
    private string? _evidencePath;
    internal bool LastSucceeded { get; private set; }

    // Explicit hardware acceptance entry: uses this window's normal discovery,
    // button handler, bridge handoff and pipeline. No alternate flashing path.
    internal void AcceptCurrentFirmware(string firmware, string evidencePath)
    {
        _acceptance = true; _evidencePath = evidencePath; _backupBefore.Checked = true; _backupBefore.Enabled = false;
        _firmwarePath = Path.GetFullPath(firmware); _firmware.Text = Path.GetFileName(firmware);
        Shown += async (_, _) => {
            while (_scanning) await Task.Delay(50);
            await RefreshDevicesAsync();
            if (_selection.Selected is null) { File.WriteAllText(evidencePath, "FAILED: no identified screen"); Environment.ExitCode = 1; Close(); return; }
            UpdateButtons(); _start.PerformClick();
        };
    }

    private readonly bool _backupOnlyMode;
    internal FirmwareFlashForm(bool preview = false, string? preferredPort = null, string? preparedFirmware = null, bool bridgeRunning = false, string? expectedUsbIdentity = null, bool startAutomatically = false, bool backupBefore = false, Func<EspFlashUsbHandshake?>? observeHandshake = null, bool backupOnlyMode = false)
    {
        _backupOnlyMode = backupOnlyMode;
        SuspendLayout();_preview = preview;_bridgeRunning=bridgeRunning;_observeHandshake=observeHandshake;
        _selection = new FlashDeviceSelection(preferredPort,expectedUsbIdentity);
        UiText.SetText(this,backupOnlyMode?"flash.backup":"flash.title");
        using (var icon = typeof(FirmwareFlashForm).Assembly.GetManifestResourceStream("AIBotBridge.Assets.flash-icon.ico"))
            if (icon is not null) Icon = new Icon(icon);
        foreach(var (control,key) in new (Control,string)[]{(_deviceLabel,"flash.access.device"),(_firmware,"flash.access.file"),(_log,"flash.access.log")}) UiText.Bind(control,c=>c.AccessibleName=UiText.Get(key),"accessibility");
        UiText.BindPlaceholder(_firmware,"flash.placeholder");
        Font = SettingsWindow.BodyFont();
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        ClientSize = new Size(560, 340); MinimumSize = new Size(500, 330);
        BackColor = Color.White;
        ForeColor = Color.FromArgb(32, 44, 55);
        StartPosition = FormStartPosition.CenterScreen;
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(24), ColumnCount = 1, RowCount = 7 };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (var i = 0; i < 6; i++) root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.Controls.Add(UiText.Localize(new Label { Text = "", Font = SettingsWindow.TitleFont(), AutoSize = true, Margin = new Padding(0, 0, 0, 16) },backupOnlyMode?"flash.backup":"flash.heading"));
        var portRow = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, ColumnCount = 3, BackColor = SettingsWindow.Surface, Padding = new Padding(12, 8, 12, 8), Margin = new Padding(0, 0, 0, 18) };
        portRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        portRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        portRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        portRow.Controls.Add(UiText.Localize(new Label { Text = "", AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Color.DimGray, Margin = new Padding(0, 0, 16, 0) },"flash.device"));
        portRow.Controls.Add(_deviceLabel); portRow.Controls.Add(_refresh); root.Controls.Add(portRow);
        var fileGroup = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, ColumnCount = 1, Margin = new Padding(0, 0, 0, 18) };
        fileGroup.Controls.Add(UiText.Localize(new Label { Text = "", AutoSize = true, ForeColor = Color.FromArgb(86, 99, 111), Margin = new Padding(0, 0, 0, 6) },"flash.firmware"));
        var fileRow = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, ColumnCount = 2, Margin = Padding.Empty };
        fileRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); fileRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _firmware.BackColor = Color.White; _firmware.BorderStyle = BorderStyle.FixedSingle; _firmware.Margin = new Padding(0, 5, 10, 0);
        UiText.SetText(_browse,"flash.pick");
        fileRow.Controls.Add(_firmware); fileRow.Controls.Add(_browse); fileGroup.Controls.Add(fileRow);
        _backupBefore.Checked = backupBefore; fileGroup.Controls.Add(_backupBefore); fileGroup.Visible = !backupOnlyMode; root.Controls.Add(fileGroup);
        _firmware.PlaceholderText = UiText.Get("flash.placeholder");
        if(preparedFirmware is not null){_firmwarePath=Path.GetFullPath(preparedFirmware);_firmware.Text=Path.GetFileName(preparedFirmware);UiText.SetText(_status,"flash.prepared");}
        var actionRow = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, ColumnCount = 2, Margin = Padding.Empty };
        actionRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); actionRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var actions = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true, Margin = Padding.Empty };
        _start.ForeColor = Color.White; _start.FlatStyle = FlatStyle.Flat; _start.FlatAppearance.BorderSize = 0;
        _start.Padding = new Padding(16, 6, 16, 6); _start.Margin = new Padding(0, 0, 8, 0);
        _start.Visible = !backupOnlyMode;
        actions.Controls.Add(_start); if (backupOnlyMode) actions.Controls.Add(_backup); actions.Controls.Add(_cancel); actionRow.Controls.Add(actions); actionRow.Controls.Add(_more); root.Controls.Add(actionRow);
        foreach(var button in new[]{_refresh,_browse,_start,_backup,_cancel})SettingsWindow.StyleButton(button,button==_start);
        SettingsWindow.FitScreen(this);
        _status.Margin = new Padding(0, 14, 0, 8); root.Controls.Add(_status);
        _progress.Visible = false; root.Controls.Add(_progress);
        var detailLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        detailLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        detailLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); detailLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var extra = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 8, 0, 12) };
        var backups = UiText.Localize(new Button { Text = "", AutoSize = true },"flash.backups");
        foreach (var button in new[] { _refresh, _browse, _cancel, _backup, backups }) {
            button.FlatStyle = FlatStyle.Flat; button.FlatAppearance.BorderColor = Color.FromArgb(216, 224, 230);
            button.BackColor = Color.White; button.ForeColor = ForeColor; SettingsWindow.StyleButton(button);
            button.Margin = new Padding(0, 0, 8, 0);
        }
        _refresh.Margin = _browse.Margin = Padding.Empty;
        _deviceDetails.ForeColor = Color.FromArgb(102, 114, 124); _deviceDetails.Margin = Padding.Empty;
        _details.Margin = new Padding(0, 10, 0, 0);
        backups.Click += (_, _) => {
            try {
                string folder = FirmwareFlasher.NormalizeLocalBackupDirectory(EspBackupDirectoryChoice.CurrentDirectory());
                Directory.CreateDirectory(folder);
                Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or System.ComponentModel.Win32Exception) {
                UiText.SetText(_status,"flash.backup_directory_invalid");
            }
        };
        if (backupOnlyMode) SettingsWindow.StyleButton(_backup,true);
        else extra.Controls.Add(_backup);
        extra.Controls.Add(backups); detailLayout.Controls.Add(_deviceDetails); detailLayout.Controls.Add(extra); detailLayout.Controls.Add(_log);
        _details.Controls.Add(detailLayout); root.Controls.Add(_details); Controls.Add(root);ResumeLayout(true);
        _more.LinkClicked += (_, _) => { _details.Visible = !_details.Visible; UiText.SetText(_more,_details.Visible ? "flash.less" : "flash.more"); ResizeForDetails(); };
        _refresh.Click += async (_, _) => await RefreshDevicesAsync();
        _deviceTimer.Tick += async (_, _) => { await PollReconnectAsync(); await RefreshDevicesAsync(); };
        FormClosed += (_, _) => _deviceTimer.Dispose();
        _browse.Click += (_, _) => {
            using var dialog = new OpenFileDialog { Title = UiText.Get("flash.pick_title"), Filter = UiText.Get("flash.pick_filter") };
            if (dialog.ShowDialog(this) == DialogResult.OK) { _firmwarePath = dialog.FileName; _firmware.Text = Path.GetFileName(dialog.FileName); UpdateButtons(); }
        };
        _start.Click += async (_, _) => await RunAsync(false);
        _backup.Click += async (_, _) => await RunAsync(true);
        _cancel.Click += (_, _) => _cancelSource?.Cancel();
        FormClosing += (_, e) => { if (_busy) { e.Cancel = true; _status.Text = _writing ? UiText.Get("flash.closing.write") : UiText.Get("flash.closing.busy"); } };
        if (backupOnlyMode) UpdateButtons();
        if (preview) { UiText.SetText(_deviceLabel,"flash.connected"); _deviceLabel.ForeColor = Color.FromArgb(18, 116, 94); _firmware.Text = "firmware.bin"; UpdateButtons(); }
        else Shown += async (_, _) => {
            await RefreshDevicesAsync();
            if (IsDisposed) return;
            _deviceTimer.Start();
            if (startAutomatically && preparedFirmware is not null && expectedUsbIdentity is not null &&
                _selection.Selected is { } device && device.Identity == expectedUsbIdentity && device.Port == preferredPort)
                await RunAsync(false);
        };
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        ResizeForDetails();
    }

    internal void ShowCompletedPreview()
    {
        if (!_preview) throw new InvalidOperationException("Preview only");
        _details.Visible = true; UiText.SetText(_more,"flash.less");
        _firmware.Text = ""; _start.Enabled = false; _start.BackColor = Color.FromArgb(232, 237, 240);
        _deviceDetails.Text = "COM7 · USB-SERIAL CH340";
        UiText.SetText(_status,"flash.backup_ok"); _status.ForeColor = Color.FromArgb(18, 116, 94);
        _progress.Visible = true; _progress.Value = 100;
        _log.Text = "正在备份（4 MB）…\r\n95%\r\n100%\r\n备份校验通过\r\n已恢复设备连接";
        ResizeForDetails();
    }

    private void ResizeForDetails()
    {
        var scale = DeviceDpi / 96f;
        var area = Screen.FromControl(this).WorkingArea;
        ClientSize = new Size(Math.Min((int)(560 * scale), area.Width - 80), Math.Min((int)((_details.Visible ? 520 : 340) * scale), area.Height - 100));
    }

    private async Task RefreshDevicesAsync()
    {
        if (_preview || _busy || _scanning || IsDisposed) return;
        _scanning = true;
        try
        {
            var devices = await Task.Run(FlashDeviceDiscovery.Read);
            if (IsDisposed || _busy) return;
            _devices = devices; _selection.Update(devices); ShowSelection();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException)
        {
            if (!IsDisposed && !_busy) { _selection.ScanFailed(); ShowSelection(); UiText.SetText(_deviceDetails,"flash.scan_error",ex.Message); }
        }
        finally { _scanning = false; }
    }

    private void ShowSelection()
    {
        UiText.SetText(_deviceLabel,"flash.device."+_selection.MessageCode);
        _deviceLabel.ForeColor = _selection.Selected is null ? Color.DimGray : Color.FromArgb(18, 116, 94);
        if(_selection.Selected is {} device)UiText.SetRawText(_deviceDetails,$"{device.Port} · {device.Name}");else UiText.SetText(_deviceDetails,"flash.no_device");
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        _refresh.Enabled = _browse.Enabled = !_busy;
        _backupBefore.Enabled = !_busy && !_acceptance;
        _backup.Enabled = !_busy && (_preview || _selection.Selected is not null);
        _start.Enabled = !_backupOnlyMode && _backup.Enabled && (_preview || File.Exists(_firmwarePath));
        _start.BackColor = _start.Enabled ? SettingsWindow.Accent : Color.FromArgb(232, 237, 240);
        _start.ForeColor = _start.Enabled ? Color.White : Color.FromArgb(132, 143, 151);
        UiText.SetText(_start,_busy ? "flash.busy" : "flash.start");
        _cancel.Enabled = _busy && !_writing; _cancel.Visible = _busy;
    }

    private void Log(string line)
    {
        if (IsDisposed) return;
        var stage = _stageText;
        BeginInvoke(() => {
            var percent = Regex.Match(line, @"(\d+)\s*%");
            if (_busy && stage == _stageText && percent.Success) {
                var value = Math.Clamp(int.Parse(percent.Groups[1].Value), 0, 100);
                var now = Stopwatch.GetTimestamp();
                var show = value != _lastProgressPercent &&
                    (_lastProgressPercent < 0 || value == 100 || Stopwatch.GetElapsedTime(_lastProgressUpdate, now).TotalSeconds >= 1);
                // Suppress only repetitive progress records, never diagnostic lines.
                if (!show && Regex.IsMatch(line, @"^\s*\d+\s*\(\d+\s*%\)\s*$")) return;
                if (show) {
                _lastProgressPercent = value; _lastProgressUpdate = now;
                _progress.Style = ProgressBarStyle.Continuous;
                _progress.Value = value;
                if(_stagePresentation is null)UiText.SetRawText(_status,_stageText.TrimEnd('…', '。') + $" · {_progress.Value}%");else PresentStage();
                }
            }
            if (_log.TextLength > 120_000) _log.Clear();
            _log.AppendText(line + Environment.NewLine);
        });
    }

    internal async Task PollReconnectAsync()
    {
        if (IsDisposed || _queryPending || _reconnectReceipt is not { } receipt) return;
        if (_queryHandshake is null) { RefreshReconnectReceipt(Environment.TickCount64); return; }
        _queryPending = true;
        try
        {
            var pong = await _queryHandshake(receipt.Identity);
            // Starting another operation invalidates any outstanding reply.
            if (!IsDisposed && ReferenceEquals(receipt, _reconnectReceipt))
                RefreshReconnectReceipt(Environment.TickCount64, pong);
        }
        finally { _queryPending = false; }
    }

    private void RefreshReconnectReceipt(long now, EspFlashUsbHandshake? remote = null)
    {
        if (IsDisposed || _reconnectReceipt is not { } receipt) return;
        var state = receipt.Observe(remote ?? _observeHandshake?.Invoke(), now);
        if (_reconnectState != state) {
            _reconnectState = state;
            UiText.SetText(_status,EspFlashReconnectReceipt.TextKey(state));
            _status.ForeColor = state == EspFlashReconnectState.Connected ? Color.FromArgb(18, 116, 94) : Color.DimGray;
        }
        // A real matching pong certifies the completed operation. After the
        // bounded wait use an honest "unconfirmed" receipt; the existing
        // discovery timer may still observe a later natural reconnection.
        if (state == EspFlashReconnectState.Connected) _reconnectReceipt = null;
    }

    private void CompleteVerifiedOperation(bool backupOnly, bool resumed, string identity, long writeStartedAt, long now)
    {
        _stageText = ""; _stagePresentation = null;
        _reconnectReceipt = null; _reconnectState = null;
        UiText.SetText(_status,backupOnly ? "flash.backup_ok" : resumed ? "flash.write_unconfirmed" : "flash.write_start_bridge");
        _status.ForeColor = Color.FromArgb(18, 116, 94);
        _progress.Visible = true; _progress.Style = ProgressBarStyle.Continuous; _progress.Value = 100;
        LastSucceeded = true;
        if (!backupOnly && resumed && (_observeHandshake is not null || _queryHandshake is not null)) {
            _reconnectReceipt = EspFlashReconnectReceipt.Begin(identity,writeStartedAt,now);
            RefreshReconnectReceipt(now);
        }
    }

    // Actual result label and refresh path for the existing isolated visual
    // fixture. No discovery or hardware operation can start in preview mode.
    internal void PreviewVerifiedOperation(bool backupOnly, bool resumed, string identity, long writeStartedAt, long now)
    {
        if (!_preview) throw new InvalidOperationException("Preview only");
        CompleteVerifiedOperation(backupOnly,resumed,identity,writeStartedAt,now);
    }

    internal void PreviewReconnectTick(long now)
    {
        if (!_preview) throw new InvalidOperationException("Preview only");
        RefreshReconnectReceipt(now);
    }

    private async Task RunAsync(bool backupOnly)
    {
        if ((_backupOnlyMode && !backupOnly) || _preview || _busy || _selection.Selected is not { } selected) return;
        bool backupBefore = _acceptance || _backupBefore.Checked;
        _busy = true; _writing = false; _log.Clear(); _progress.Visible = false;
        _reconnectReceipt = null; _reconnectState = null; _status.ForeColor = Color.DimGray;
        LastSucceeded = false;
        long writeStartedAt = long.MaxValue;
        using var cancellation = new CancellationTokenSource(); _cancelSource = cancellation;
        UpdateButtons();
        void Stage(string text) { _stagePresentation=null; _stageText = text; _lastProgressPercent = -1; UiText.SetRawText(_status,text); _status.ForeColor = Color.DimGray; _progress.Value = 0; _progress.Style = ProgressBarStyle.Marquee; Log(text); }
        try
        {
            // The explicit acceptance runner keeps its existing private default
            // path (no modal picker in the scripted acceptance). Every normal
            // backup request uses the same native chooser, including updates.
            var choice = _acceptance
                ? (Proceed: true, Directory: (string?)FirmwareFlasher.BackupDirectory)
                : EspBackupDirectoryChoice.Select(this, backupOnly || backupBefore);
            if (!choice.Proceed || cancellation.IsCancellationRequested) {
                UiText.SetText(_status,"flash.cancelled"); return;
            }
            _progress.Visible = true;
            var (backup, resumed) = await FirmwareFlasher.RunUsbAsync(selected, backupOnly ? null : _firmwarePath, _bridgeRunning, _acceptance,
                Stage, (exe, args, token) => FirmwareFlasher.RunProcessAsync(exe, args, Log, token),
                () => { writeStartedAt = Environment.TickCount64; _writing = true; UpdateButtons(); }, Log, cancellation.Token,stage=>{_stagePresentation=stage.Presentation;PresentStage();}, backupBefore: backupBefore, backupDirectory: choice.Directory);
            CompleteVerifiedOperation(backupOnly,resumed,selected.Identity,writeStartedAt,Environment.TickCount64);
            if (backup is not null) Log(UiText.Format("install.backup_path",backup));
        }
        catch (OperationCanceledException) { UiText.SetText(_status,cancellation.IsCancellationRequested ? "flash.cancelled" : "flash.timeout"); }
        catch (Exception ex) { UiText.SetText(_status,"flash.failure",ex.Message); Log(ex.Message); }
        finally
        {
            _busy = false; _writing = false; _cancelSource = null;
            // Keep the explicit backup choice on a canceled or failed
            // backup-required operation; a retry cannot accidentally flash
            // directly merely because folder selection was canceled.
            if (!_acceptance && (LastSucceeded || !backupBefore)) _backupBefore.Checked = false;
            if (_progress.Style == ProgressBarStyle.Marquee) { _progress.Style = ProgressBarStyle.Continuous; _progress.Value = 0; }
            UpdateButtons();
            if (_acceptance && _evidencePath is not null)
            {
                // Let queued tool-output callbacks reach the log before recording it.
                await Task.Delay(150);
                File.WriteAllText(_evidencePath, (LastSucceeded ? "FORM_ACCEPTANCE_OK" : "FORM_ACCEPTANCE_FAILED") + Environment.NewLine + _status.Text + Environment.NewLine + _log.Text);
                using var bitmap = new Bitmap(Width, Height);
                DrawToBitmap(bitmap, new Rectangle(Point.Empty, Size)); bitmap.Save(_evidencePath + ".png");
                Environment.ExitCode = LastSucceeded ? 0 : 1;
                Close();
            }
        }
    }
}
