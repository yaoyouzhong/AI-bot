namespace AIBotBridge;

internal sealed class FirstInstallForm : Form
{
    private const string WriteVerified = "写入校验通过，原固件已备份。";
    private static readonly Color ConfirmedInk = Color.FromArgb(18, 106, 90);
    private static readonly Color ConfirmedSurface = Color.FromArgb(233, 245, 241);
    private readonly Tab5Service? _service;
    private readonly HardwareKind _kind;
    private readonly Func<IReadOnlyList<FlashUsbDevice>> _discover;
    private readonly Icon _appIcon = AppIcon.Load();
    private readonly bool _preview;
    private readonly bool _returnToAdd;
    private readonly ComboBox _ports = new() { DropDownStyle = ComboBoxStyle.DropDownList, DisplayMember = "Name", AccessibleName = "", Margin = new(0, 0, 0, 8) };
    private readonly Label _heading = new() { AutoSize = true, Margin = new(0, 0, 0, 6), Font = new Font("Microsoft YaHei UI", 14f, FontStyle.Bold) };
    private readonly Label _instruction = new() { AutoSize = true, Margin = new(0, 0, 0, 12) };
    private readonly Label _usbStatus = new() { AutoSize = true, Margin = new(0, 0, 0, 8), Padding = new(9, 3, 9, 3) };
    private readonly Label _status = new() { AutoSize = true, Visible = false, Margin = new(0, 0, 0, 6), Padding = new(9, 3, 9, 3) };
    private readonly CheckBox? _backupBefore;
    private readonly Label _backup = new() { AutoSize = true, Visible = false, ForeColor = SettingsWindow.Muted, Margin = new(0, 4, 0, 8) };
    private readonly Button _install = Button("install.action", true), _check = Button("install.check", true),
        _done = Button("install.pair", true), _cancel = Button("install.close");
    private readonly LinkLabel _local = UiText.Localize(new LinkLabel() { Text = "", AutoSize = true, Margin = new(0, 4, 16, 2) },"install.local");
    private readonly LinkLabel _restore = UiText.Localize(new LinkLabel() { Text = "", AutoSize = true, Margin = new(0, 4, 8, 2) },"install.restore");
    private readonly FlowLayoutPanel _options;
    private readonly System.Windows.Forms.Timer _scan = new() { Interval = 1200 };
    private readonly ProgressBar _progress = new() { Dock = DockStyle.Fill, Height = 8, Visible = false, Style = ProgressBarStyle.Marquee };
    private CancellationTokenSource? _operation;
    private string? _mac, _version, _elfSha, _selectedIdentity;
    private bool _busy, _writing, _downloadFailed, _hasRecoveryBackup, _installed;
    private FlashUsbDevice[] _devices = [];
    private string _stageText = "";
    private int _lastPercent = -1;
    private UiText.Value? _stagePresentation;
    internal FlashUsbDevice? VerifiedDevice { get; private set; }
    internal UsbDeviceInfo? VerifiedEsp { get; private set; }

    internal FirstInstallForm(HardwareKind kind, Tab5Service? service = null, bool preview = false, bool returnToAdd = true,
        bool previewRestart = false, string? selectedIdentity = null, Func<IReadOnlyList<FlashUsbDevice>>? discover = null)
    {
        _kind = kind; _service = service; _preview = preview; _returnToAdd = returnToAdd; _selectedIdentity = selectedIdentity;
        if (kind == HardwareKind.Tab5) ArgumentNullException.ThrowIfNull(service);
        SuspendLayout();
        _discover = discover ?? (service is null ? FlashDeviceDiscovery.Read : service.UsbDevices);
        if (returnToAdd) UiText.SetText(_check,"install.verify_add");
        if (!preview && returnToAdd && kind == HardwareKind.Tab5) {
            try { _hasRecoveryBackup = Directory.EnumerateFiles(FirmwareFlasher.BackupDirectory, "tab5-*.bin.json").Any(); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        if (preview && previewRestart) { _installed = true; StageUi(UiText.Message(kind == HardwareKind.Tab5 ? "install.verified" : "install.esp_verified_direct"), confirmed: true); }
        UiText.SetText(this,"install.title"); Icon = _appIcon; Font = SettingsWindow.BodyFont();
        AutoScaleDimensions = new SizeF(96, 96); AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(508, kind == HardwareKind.Tab5 ? 306 : 340); MinimumSize = new Size(466, kind == HardwareKind.Tab5 ? 365 : 395); StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = MaximizeBox = false;
        BackColor = Color.White;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Margin = Padding.Empty };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 1));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(layout);
        var content = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false,
            AutoScroll = true, Margin = new Padding(22, 20, 14, 10) };
        layout.Controls.Add(content, 0, 0); SettingsWindow.FitFlow(content);
        _options = Row(FlowDirection.LeftToRight, _local, _restore);
        content.Controls.AddRange([_heading, _instruction, _usbStatus, _ports]);
        if (kind == HardwareKind.Esp8266) {
            _backupBefore = UiText.Localize(new CheckBox { Name = "esp-backup-before", AutoSize = true, Margin = new(0, 0, 0, 8) }, "flash.backup_before");
            content.Controls.Add(_backupBefore);
        }
        content.Controls.AddRange([_status, _backup, _options]);
        _progress.Margin = new Padding(22, 0, 22, 12);
        layout.Controls.Add(_progress, 0, 1);
        layout.Controls.Add(new Panel { Dock = DockStyle.Fill, BackColor = SettingsWindow.Border, Margin = Padding.Empty }, 0, 2);
        var footer = Row(FlowDirection.RightToLeft, _install, _check, _done, _cancel);
        footer.BackColor = SettingsWindow.Surface; footer.Padding = SettingsWindow.DialogActionPadding; footer.Margin = Padding.Empty;
        layout.Controls.Add(footer, 0, 3);
        _ports.SelectionChangeCommitted += (_, _) => {
            _selectedIdentity = (_ports.SelectedItem as FlashUsbDevice)?.Identity;
            if (_backupBefore is not null) _backupBefore.Checked = false;
            UpdateUsbStatus();
            UpdateButtons();
        };
        _install.Click += async (_, _) => await RunInstallAsync(null, null);
        _local.LinkClicked += async (_, _) => {
            var package = _kind == HardwareKind.Tab5 ? UiText.Get("install.package.tab5") : UiText.Get("install.package.esp");
            using var pick = new OpenFileDialog { Title = UiText.Format("install.pick_package",package), Filter = $"{package} (*.zip)|*.zip" };
            if (pick.ShowDialog(this) == DialogResult.OK) await RunInstallAsync(pick.FileName, null);
        };
        _restore.LinkClicked += async (_, _) => {
            using var pick = new OpenFileDialog { Title = UiText.Get("install.pick_backup"), Filter = UiText.Get("install.backup_filter"), InitialDirectory = FirmwareFlasher.BackupDirectory };
            if (pick.ShowDialog(this) == DialogResult.OK) await RunInstallAsync(null, pick.FileName);
        };
        _check.Click += async (_, _) => await CheckBootAsync();
        _done.Click += (_, _) => { DialogResult = DialogResult.OK; Close(); };
        _cancel.Click += (_, _) => { if (_busy) _operation?.Cancel(); else Close(); };
        FormClosing += (_, e) => { if (_busy) { e.Cancel = true; if (!_writing) _operation?.Cancel(); } };
        _scan.Tick += (_, _) => RefreshDevices();
        Shown += (_, _) => { if (!_preview) _scan.Start(); };
        CancelButton = _cancel;
        RefreshDevices();
        UiText.Bind(_ports,p=>p.AccessibleName=UiText.Get("install.port_access"),"accessibility");
        UiText.Bind(this,_=>UpdateButtons(),"install-layout");
        SettingsWindow.FitScreen(this);
        ResumeLayout(true);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _scan.Dispose(); _appIcon.Dispose(); }
        base.Dispose(disposing);
    }

    private static Button Button(string text, bool primary = false) { var b = UiText.Localize(new Button(),text); SettingsWindow.StyleButton(b, primary); return b; }
    private static FlowLayoutPanel Row(FlowDirection direction, params Control[] controls) {
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = true, FlowDirection = direction, Dock = DockStyle.Fill, Margin = new Padding(0, 6, 0, 0) };
        foreach (var control in controls) {
            if (control is Button) control.Margin = new Padding(8, 0, 0, 0);
            row.Controls.Add(control);
        }
        return row;
    }

    private void RefreshDevices(bool reselection = false)
    {
        if (_busy || _ports.DroppedDown) return;
        try {
            bool tab5 = _kind == HardwareKind.Tab5;
            var devices = _preview
                ? [new FlashUsbDevice("COM7", tab5 ? @"USB\VID_303A&PID_1001\PREVIEW" : @"USB\VID_1A86&PID_7523\PREVIEW", "USB (COM7)")]
                : _discover().Where(d => d.Identity.Contains("VID_303A", StringComparison.OrdinalIgnoreCase) == tab5 &&
                    (tab5 || !_installed || d.Identity.Equals(_selectedIdentity, StringComparison.OrdinalIgnoreCase))).ToArray();
            if (reselection || !_devices.SequenceEqual(devices)) {
                string? previousIdentity = (_ports.SelectedItem as FlashUsbDevice)?.Identity;
                _devices = devices;
                _ports.DataSource = devices;
                int selected = Array.FindIndex(devices, d => d.Identity.Equals(_selectedIdentity, StringComparison.OrdinalIgnoreCase));
                _ports.SelectedIndex = selected >= 0 ? selected : (_selectedIdentity is null && devices.Length == 1 ? 0 : -1);
                if (_backupBefore is not null && previousIdentity != (_ports.SelectedItem as FlashUsbDevice)?.Identity) _backupBefore.Checked = false;
            }
            UpdateUsbStatus();
        } catch (Exception ex) {
            _devices = [];
            if (_backupBefore is not null) _backupBefore.Checked = false;
            _ports.DataSource = null;
            UiText.SetText(_usbStatus,"install.usb_failure",ex.Message);
            StyleStatus(_usbStatus, false);
        }
        UpdateButtons();
    }

    private void UpdateUsbStatus()
    {
        bool connected = _ports.SelectedItem is FlashUsbDevice;
        UiText.SetText(_usbStatus,connected ? "install.connected" : _devices.Length == 0 ? "install.detecting" : "install.choose_port");
        StyleStatus(_usbStatus, connected);
    }

    private void UpdateButtons() {
        bool device = _ports.SelectedItem is FlashUsbDevice;
        bool restart = _installed;
        bool tab5 = _kind == HardwareKind.Tab5;
        bool complete = VerifiedDevice is not null;
        _heading.Text = complete ? UiText.Get("install.heading.complete") : restart ? (tab5 ? UiText.Get("install.heading.restart") : UiText.Get("install.heading.wait")) :
            _busy ? UiText.Get("install.heading.busy") : tab5 ? UiText.Get("install.heading.tab5") : UiText.Get("install.heading.esp");
        _instruction.Visible = !_busy && !complete;
        _instruction.Text = (tab5, restart) switch {
            (true, false) => UiText.Get("install.guide.tab5"),
            (true, true) => UiText.Get("install.guide.restart"),
            (false, false) => UiText.Get("install.guide.esp"),
            _ => UiText.Get("install.guide.wait")
        };
        bool needsPortChoice = _devices.Length > 1 || _devices.Length == 1 && !device;
        _usbStatus.Visible = !_busy && !complete && (!restart || !device || needsPortChoice);
        _ports.Visible = !_busy && !complete && needsPortChoice;
        if (_backupBefore is not null) {
            _backupBefore.Visible = !_busy && !restart && !complete;
            _backupBefore.Enabled = !_busy && device;
        }
        _install.Visible = !restart && !complete;
        _install.Enabled = !_busy && device;
        bool showLocal = !_busy && !restart && (!_returnToAdd || _downloadFailed);
        bool showRestore = tab5 && !_busy && (!_returnToAdd || !restart && _hasRecoveryBackup);
        _options.Visible = showLocal || showRestore;
        _local.Visible = showLocal;
        _local.Enabled = !_preview && device;
        _restore.Visible = showRestore;
        _restore.Enabled = !_preview && !_busy && device;
        _check.Visible = restart && !complete;
        _check.Enabled = !_busy && device && restart;
        _done.Visible = !_returnToAdd && complete;
        _done.Enabled = !_busy && VerifiedDevice is not null;
        AcceptButton = complete ? _done : restart ? _check : _install;
        _cancel.Enabled = !_writing; _cancel.Text = _busy ? UiText.Get("install.cancel") : UiText.Get("install.close"); _progress.Visible = _busy;
    }
    private static void StyleStatus(Label label, bool confirmed)
    {
        label.BackColor = confirmed ? ConfirmedSurface : SettingsWindow.Surface;
        label.ForeColor = confirmed ? ConfirmedInk : SettingsWindow.Ink;
    }

    private void Stage(string text, bool confirmed = false) {
        if (IsDisposed) return;
        if (InvokeRequired) { BeginInvoke(() => Stage(text, confirmed)); return; }
        _stagePresentation = null; _stageText = text; _lastPercent = -1; UiText.SetRawText(_status,text);
        StyleStatus(_status, confirmed);
        _status.Visible = true;
        _progress.Style = ProgressBarStyle.Marquee;
    }
    private void StageUi(UiText.Value value,bool confirmed=false) {
        if(IsDisposed)return;
        if(InvokeRequired){BeginInvoke(()=>StageUi(value,confirmed));return;}
        Stage(value.Key,confirmed);_stagePresentation=value;PresentStage();
    }
    private void PresentStage(){if(_stagePresentation is {} value)UiText.SetText(_status,_lastPercent>=0?UiText.Message("flash.stage.percent",value,_lastPercent):value);}
    private void PresentFirmware(FirmwareStage stage)=>StageUi(stage.Presentation);
    private async Task<string> RunToolAsync(string executable, string[] args, CancellationToken token) {
        var tail = new Queue<string>();
        void Report(string line) {
            lock (tail) { if (tail.Count >= 4) tail.Dequeue(); tail.Enqueue(line.Length > 200 ? line[..200] : line); }
            var match = System.Text.RegularExpressions.Regex.Match(line, @"(\d{1,3})\s*%");
            if (!match.Success) return;
            int value = Math.Clamp(int.Parse(match.Groups[1].Value), 0, 100);
            string stage = _stageText;
            BeginInvoke(() => {
                if (IsDisposed || stage != _stageText || value == _lastPercent) return;
                _lastPercent = value; if(_stagePresentation is null)UiText.SetRawText(_status,stage + " " + value + "%");else PresentStage();
                _progress.Style = ProgressBarStyle.Continuous; _progress.Value = value;
            });
        }
        try { return await FirmwareFlasher.RunProcessAsync(executable, args, Report, token); }
        catch (IOException ex) { lock (tail) throw new IOException("刷机工具未完成：" + string.Join("\n", tail) + "\n" + ex.Message, ex); }
    }
    private async Task RunInstallAsync(string? packagePath, string? backupRecord) {
        if (_busy || _preview || _ports.SelectedItem is not FlashUsbDevice device) return;
        bool tab5 = _kind == HardwareKind.Tab5;
        bool backupBefore = _backupBefore?.Checked == true;
        bool restore = backupRecord is not null;
        bool download = packagePath is null && !restore;
        string directory = Path.Combine(FirmwareFlasher.CacheDirectory, "first-install-" + Guid.NewGuid().ToString("N"));
        Tab5Installer? installer = null;
        _busy = true; _installed = false; VerifiedDevice = null; VerifiedEsp = null;
        _mac = _version = _elfSha = null; _operation = new();
        if (!tab5) { _backup.Visible = false; UiText.SetRawText(_backup, ""); }
        UpdateButtons();
        try {
            if (download) {
                StageUi(UiText.Message("install.download"));
                Directory.CreateDirectory(directory);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_operation.Token);
                timeout.CancelAfter(TimeSpan.FromSeconds(90));
                try {
                    using var updater = new UpdateService();
                    packagePath = await updater.DownloadFirstInstallAsync(_kind, directory, timeout.Token);
                    _downloadFailed = false;
                } catch (Exception ex) when (ex is not OperationCanceledException || !_operation.IsCancellationRequested) {
                    _downloadFailed = true;
                    StageUi(UiText.Message("install.download_failure"));
                    return;
                }
            }
            StageUi(UiText.Message("install.check_package"));
            Tab5InstallPackage? package = tab5 && !restore
                ? await Task.Run(() => Tab5InstallPackage.Load(packagePath!, directory), _operation.Token) : null;
            if (restore) await Task.Run(() => Tab5Installer.ReadBackup(backupRecord!), _operation.Token);
            _operation.Token.ThrowIfCancellationRequested();
            string model = tab5 ? "TAB5" : UiText.Get("desktop.esp8266_display");
            string version = package?.Manifest.Version ?? (download ? UpdateService.EspFirstInstallVersion : Path.GetFileName(packagePath) ?? "");
            var action = restore ? UiText.Message("install.confirm_restore") : UiText.Message("install.confirm_action",version);
            var confirmation = tab5 ? "install.confirm_body" : backupBefore ? "install.esp_confirm_body_backup" : "install.esp_confirm_body_direct";
            if (MessageBox.Show(this, UiText.Format(confirmation,model,device.Port,action), UiText.Get("install.confirm_title"),
                MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.OK) {
                StageUi(UiText.Message("install.cancelled")); return;
            }
            void Writing() { _writing = true; UpdateButtons(); }
            if (!tab5) {
                var choice = EspBackupDirectoryChoice.Select(this,backupBefore);
                if (!choice.Proceed || _operation.IsCancellationRequested) {
                    StageUi(UiText.Message("install.cancelled")); return;
                }
                var (backup, _) = await FirmwareFlasher.RunUsbAsync(device, packagePath!, bridgeRunning: true, requireCurrentFirmware: false,
                    text => Stage(text), RunToolAsync, Writing, _ => { }, _operation.Token, PresentFirmware, backupBefore: backupBefore, backupDirectory: choice.Directory);
                // The USB adapter keeps its identity on ESP8266 even when the COM number changes.
                _selectedIdentity = device.Identity;
                _installed = true;
                if (backup is not null) {
                    UiText.SetText(_backup, UiText.Message("install.backup_path", backup));
                    _backup.Visible = true;
                }
                StageUi(UiText.Message(backup is null ? "install.esp_verified_direct" : "install.verified"), confirmed: true);
                return;
            }
            using var tool = await FirmwareFlasher.PrepareToolAsync(text => Stage(text), _operation.Token, PresentFirmware);
            installer = new Tab5Installer((args, token) => RunToolAsync(tool.Executable, args, token), text => Stage(text), PresentFirmware);
            using var lease = await FlashUsbLease.AcquireAsync(_operation.Token);
            try {
                await _service!.WithInstallUsbAsync(device, async () => {
                    if (restore) await installer.RestoreAsync(device.Port, backupRecord!, directory, FirmwareFlasher.BackupDirectory, Writing, _operation.Token);
                    else await installer.InstallAsync(device.Port, package!, FirmwareFlasher.BackupDirectory, Writing, _operation.Token);
                }, _operation.Token);
                if (!restore) {
                    _mac = installer.DeviceMac; _version = package!.Manifest.Version;
                    _selectedIdentity = null;
                    byte[] app = File.ReadAllBytes(Path.Combine(directory, "application.bin"));
                    _elfSha = Convert.ToHexString(app.AsSpan(176, 32)).ToLowerInvariant();
                }
            } finally { await lease.ReleaseAsync(false); }
            _installed = !restore;
            StageUi(UiText.Message(restore ? "install.restored" : "install.verified"), confirmed: true);
        } catch (OperationCanceledException) { StageUi(UiText.Message("install.cancelled_preparation")); }
        catch (Exception ex) { StageUi(UiText.Message("install.failed",ex.Message,UiText.Message(_writing ? (tab5 ? "install.recover_tab5" : "install.recover_esp") : tab5 ? "install.not_written" : "install.not_written_esp"))); }
        finally {
            if (installer?.BackupPath is string path) {
                _hasRecoveryBackup |= installer.BackupVerified;
                UiText.SetText(_backup,installer.BackupVerified ? UiText.Message("install.backup_path",path) : UiText.Message("install.backup_failure"));
                _backup.Visible = !_installed || !_returnToAdd;
            }
            _writing = _busy = false; _operation?.Dispose(); _operation = null;
            if (_backupBefore is not null && (_installed || !backupBefore)) _backupBefore.Checked = false;
            try { FirmwareFlasher.CleanupTemporaryDirectory(directory, "first-install-"); } catch (IOException) { }
            RefreshDevices(reselection: _installed);
        }
    }
    private async Task CheckBootAsync() {
        if (_busy || _preview || !_installed || _ports.SelectedItem is not FlashUsbDevice device) return;
        _busy = true; VerifiedDevice = null; VerifiedEsp = null; _operation = new(); UpdateButtons();
        try {
            StageUi(UiText.Message("install.checking_boot"));
            if (_kind == HardwareKind.Tab5) {
                using var lease = await FlashUsbLease.AcquireAsync(_operation.Token);
                try { await _service!.CheckInstalledUsbAsync(device, _mac!, _version!, _elfSha!, _operation.Token); }
                finally { await lease.ReleaseAsync(false); }
            } else {
                VerifiedEsp = await DeviceProbe.VerifyEspAsync(device, _operation.Token);
            }
            VerifiedDevice = device; StageUi(UiText.Message(_returnToAdd ? "install.boot_ok" : "install.boot_pair"), confirmed: true);
        } catch (OperationCanceledException) { StageUi(UiText.Message("install.boot_cancelled")); }
        catch (Exception ex) { StageUi(UiText.Message("install.boot_failure",ex.Message)); }
        finally { _busy = false; _operation?.Dispose(); _operation = null; UpdateButtons(); }
        if(_returnToAdd&&VerifiedDevice is not null){DialogResult=DialogResult.OK;Close();}
    }
}
