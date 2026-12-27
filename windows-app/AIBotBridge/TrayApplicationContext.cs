using System.Text.Json;

namespace AIBotBridge;

internal sealed class TrayApplicationContext : ApplicationContext
{
    private readonly WindowsDisplayPower _displayPower = new();
    private readonly System.Collections.Concurrent.ConcurrentQueue<Action> _flashActions = new();
    private readonly CancellationTokenSource _shutdown = new();
    private readonly EventWaitHandle _exitSignal = BridgeLifetime.Listen();
    private readonly BridgeSettings _settings;
    private readonly BridgeRuntime _runtime;
    private readonly RuntimeHealthGuard? _healthGuard;
    private readonly SerialPublisher _serial;
    private Tab5Service? _tab5=>_services.Tab5;
    private readonly DeviceRegistryStore _devices;
    private readonly DeviceServiceManager _services;
    private readonly Task _otaControlTask;
    private Task _screenshots=Task.CompletedTask;

    private Task<Bitmap> CaptureTab5Async(CancellationToken token)
    {
        var service=_tab5??throw new InvalidOperationException();
        var device=_devices.Snapshot.Devices.SingleOrDefault(d=>d.Enabled&&d.Kind==HardwareKind.Tab5);
        if(device is null||string.IsNullOrEmpty(device.HardwareId))throw new InvalidOperationException();
        return DeviceScreenshot.Tab5Async(service.ScreenPreview,()=>
            ReferenceEquals(service,_tab5)&&service.PairedId==device.HardwareId&&
            _devices.Snapshot.Devices.Any(d=>d.Id==device.Id&&d.Enabled&&d.HardwareId==device.HardwareId)
                ?service.ScreenPreviewContext:null,token);
    }

    private Task<Bitmap> CaptureEspAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if(!_devices.Snapshot.Devices.Any(d=>d.Enabled&&d.Kind==HardwareKind.Esp8266))throw new InvalidOperationException();
        return Task.FromResult(DeviceScreenshot.Esp(_runtime.Capture(),_selectedMode,_serial.DisplayLanguage));
    }
    private DeviceCenterForm? _center;
    private QuotaTrendForm? _trend;
    private BridgeStatusForm? _statusForm;
    private UpdateCenterForm? _updatesForm;
    private readonly UpdateService _updates=new();
    private readonly DateTimeOffset _firstUpdateCheck=DateTimeOffset.UtcNow.AddSeconds(30);
    private DateTimeOffset _nextUpdateNotice;
    private bool _checkingUpdates,_updateBalloon;
    private string? _updateBalloonDevice;
    private bool _healthBalloon;
    private bool _weatherBalloon,_weatherLocationNoticeShown;
    private bool _requestingWeatherLocation;
    private string _healthSession="";
    private long _healthSequence;
    private readonly BridgeNotifications _notifications=new();
    private readonly QuotaEscalations _quotaEscalations=new();
    private bool _notificationAttention;
    private long _attentionSequence;
    private readonly Dictionary<string,List<Form>> _deviceWindows=new();
    private readonly WindowWorkspace _panels=new();
    private bool _changingDevices;
    private bool _exiting;
    private bool _startupObserved;
    private bool _exitPending;
    internal bool StartupReady => _startupObserved && !_exitPending && !_exiting;
    internal event Action? StartupUnavailable;
    private DeviceDataDemand _demand=new([],[]);
    private Tab5ConnectionForm? _tab5Form;
    private Task? _pairedGeminiRead;
    private void PollAntigravityReadRequest()
    {
        if(_exiting||_exitPending||_pairedGeminiRead is {IsCompleted:false}||_tab5 is not {} service)return;
        if(service.TakeAntigravityReadRequest() is {} ticket)
            _pairedGeminiRead=Task.Run(()=>service.ReadPairedGeminiAsync(ticket));
    }
    private string? _tab5Error;
    private readonly NotifyIcon _icon;
    private readonly System.Windows.Forms.Timer _timer;
    private int _screenSaverMinutes;
    private string _selectedMode = "auto";
    private bool _automaticScreenSaver;
    private bool _lastAiWorking;
    private bool _lastMusicPlaying;
    private DateTimeOffset? _temporaryWakeUntil;
    private MirrorForm? _mirror;
    private Tab5ScreenPreviewForm? _tab5Preview;
    private PetGalleryForm? _petGallery;
    private SettingsForm? _settingsForm;
    private MigratedWeather.WeatherSettingsForm? _weatherSettings;
    private bool _deviceOperationBusy;
    private bool _refreshBusy;
    private bool _startupBusy;
    private DateTimeOffset _nextQuotaWarning;
    private long _lastCompletionSequence, _lastGeminiCompletion;
    private bool _codexWasForeground;
    private bool _lastAttention;
    private long _lastWakeCompletion;
    private long _cycleStartedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    internal void OpenTab5Connection() {var tab=_devices.Snapshot.Devices.SingleOrDefault(d=>d.Kind==HardwareKind.Tab5&&d.Enabled);if(tab is null)ShowDevices();else HandleDeviceAction(tab.Id,"tab5");}
    internal void OpenDevices()=>ShowDevices();
    internal void OfferTab5Ota(string path) {
        if(_tab5 is null||!_tab5.HasPairedDevice)throw new InvalidOperationException(UiText.Get("tray.pair_first"));
        _tab5.OfferOta(path);
        Console.WriteLine("TAB5_OTA_OFFER_READY installation_not_started");
    }


    internal TrayApplicationContext(Action<string>? startupTiming = null)
    {
        _settings = BridgeSettings.Load();
        UiText.Initialize(_settings.Get(UiText.SettingKey));
        _devices = new DeviceRegistryStore();
        if(!_devices.Snapshot.MigrationComplete){var pair=new Tab5PairingStore().Current;var appData=AppPaths.GetFolderPath(Environment.SpecialFolder.ApplicationData);_devices.Migrate(pair?.DeviceId,!string.IsNullOrWhiteSpace(_settings.Get("serial_port"))||!string.IsNullOrWhiteSpace(_settings.Get("device_host")),File.Exists(Path.Combine(appData,"AI-bot","codex-quota-history.json"))||File.Exists(Path.Combine(appData,"AI-bot","usage-cache.json"))||!string.IsNullOrWhiteSpace(_settings.Get("domestic_provider")));}
        _runtime = new BridgeRuntime(startRefresh:false);
        _selectedMode = DisplayModes.Load(_settings).SelectedMode;
        PublishDisplayPolicy();
        _screenSaverMinutes = int.TryParse(_settings.Get("screensaver_timeout_minutes"), out var timeout)
            && timeout is > 0 and <= 1440 ? timeout : 0;
        var httpPort = int.TryParse(Environment.GetEnvironmentVariable("AIBOT_HTTP_PORT"), out var configuredPort)
            && configuredPort is > 0 and <= 65535
            ? configuredPort
            : BridgeFirewall.DefaultHttpPort;
        _services=new DeviceServiceManager(_runtime,httpPort,_shutdown.Token);
        _services.QuotaRegistryCapture=()=>_devices.Snapshot;
        _services.AntigravityRegistryAllows=id=>_devices.Snapshot.Devices.SingleOrDefault(d=>d.Kind==HardwareKind.Tab5&&d.Enabled&&d.HardwareId==id&&d.Sources.Contains("activity"))?.Id;
        _devices.Tab5ActivityBindingChanged+=()=>_tab5?.RevokeAntigravityShare();
        _otaControlTask=Tab5OtaControl.RunAsync(()=>_tab5,_shutdown.Token,enabled:id=>
            _devices.Snapshot.Devices.Any(d=>d.Kind==HardwareKind.Tab5&&d.Enabled&&d.HardwareId==id));
        if(!AppPaths.IsPublicSelfTest) {
            try{_healthGuard=RuntimeHealthGuard.Start();_runtime.GuardCheck=()=>_healthGuard.Capture(DateTimeOffset.UtcNow);}
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException) {
                _runtime.GuardCheck=()=>RuntimeHealthGuard.Check(5,DateTimeOffset.UtcNow) with{Detail="独立守护未启动（"+ex.GetType().Name+"）。"};
            }
        }
        _runtime.MusicArtworkChanged+=()=>_tab5?.Publish(_runtime.Capture());
        _serial=_services.Serial;
        _runtime.EspDisplayLanguage=()=>_serial.DisplayLanguage;
        _serial.AcceptUsbIdentity=(oldIdentity,device,deviceId)=>{
            var registered=_devices.Snapshot.Devices.SingleOrDefault(d=>d.Kind==HardwareKind.Esp8266&&d.Enabled&&d.UsbIdentity==oldIdentity);
            if(registered is null||_shutdown.IsCancellationRequested)return false;
            if(!_devices.AcceptEspUsbIdentity(registered.Id,oldIdentity,device,deviceId))return false;
            _flashActions.Enqueue(()=>_center?.Reload());return true;
        };
        _runtime.Domestic.Tab5Paired=()=>_devices.Snapshot.Devices.Any(d=>d.Enabled&&d.Kind==HardwareKind.Tab5);
        _runtime.Domestic.DeviceProviders=()=>new(_demand.Providers);
        var menu=DeviceCenterMenu.Build(_devices.Snapshot,HandleDeviceAction,HandleMenuAction);

        _icon = new NotifyIcon
        {
            Icon = AppIcon.Load(),
            Text = _devices.Snapshot.Devices.Any(d=>d.Kind==HardwareKind.Esp8266&&d.Enabled)?UiText.Get("tray.tip_preview"):UiText.Get("tray.tip_center"),
            ContextMenuStrip = menu,
            Visible = true
        };
        UiText.Bind(_icon,icon=>icon.Text=UiText.Get(_devices.Snapshot.Devices.Any(d=>d.Kind==HardwareKind.Esp8266&&d.Enabled)?"tray.tip_preview":"tray.tip_center"),"tooltip");
        _icon.MouseUp += (_, e) => {
            if(e.Button!=MouseButtons.Left)return;
            var esp=_devices.Snapshot.Devices.SingleOrDefault(d=>d.Kind==HardwareKind.Esp8266&&d.Enabled);
            if(esp is null)ShowDevices();else if(_mirror?.Visible==true)_mirror.Hide();else HandleDeviceAction(esp.Id,"mirror");
        };
        _icon.BalloonTipClicked+=(_,_)=>{if(_weatherBalloon){_weatherBalloon=false;ShowWeatherSettings();}else if(_healthBalloon){_healthBalloon=false;HandleMenuAction("runtime-health");}else if(_updateBalloon){_updateBalloon=false;ShowUpdates(_updateBalloonDevice);}};
        _updates.Changed+=RefreshUpdateEntry;
        _icon.BalloonTipShown+=(_,_)=>_notifications.BalloonShown();

        // The first refresh need not wait a complete recurring two-second
        // period. Run the same Tick work on the UI thread, then restore the
        // existing cadence. Start only after service initialization below.
        const int recurringInterval = 2000;
        _timer = new System.Windows.Forms.Timer { Interval = 100 };
        bool firstTick = true;
        _timer.Tick += (_, _) =>
        {
            if (firstTick)
            {
                firstTick = false;
                _timer.Interval = recurringInterval;
                startupTiming?.Invoke("first_tick");
                _screenshots=Task.WhenAll(DeviceScreenshot.ServeAsync("tab5",CaptureTab5Async,_shutdown.Token),
                    DeviceScreenshot.ServeAsync("esp8266",CaptureEspAsync,_shutdown.Token));
            }
            if(ClaudeWorkspace.TakeElevationNotice())
                Notify("attention","claude-terminal-integrity","Claude Code",UiText.Get("tray.claude_terminal_integrity"),ToolTipIcon.Warning);
            using var timing=new Tab5UiWorkTiming("tray");
            if(_exitSignal.WaitOne(0)) {
                _exitPending=true;
                StartupUnavailable?.Invoke();
            }
            if(_exitPending) {
                if(!_changingDevices&&!_deviceOperationBusy&&!_serial.FlashBusy&&!_services.Busy) {
                    _exitPending=false;
                    ExitThread(); // A cancelled close keeps the user's windows open.
                }
                return;
            }
            bool firstRefresh = !_startupObserved;
            if (firstRefresh) startupTiming?.Invoke("first_refresh_entered");
            _startupObserved = true;
            while (_flashActions.TryDequeue(out var action)) action();
            PollAntigravityReadRequest();
            timing.Step("actions");
            int collectorFaults=_runtime.FaultedCollectors;
            _healthGuard?.Pulse(_runtime.Health.Snapshot,_runtime.MonitorExpected,_runtime.Health.Options.Enabled,collectorFaults+_services.FaultedServices,_services.FaultSources|(collectorFaults>0?RuntimeFaultSource.Collectors:0));
            timing.Step("health");
            var status = _runtime.Capture();
            if(_runtime.Weather.LocationNeedsPermission&&!_weatherLocationNoticeShown&&!_requestingWeatherLocation) {
                _weatherLocationNoticeShown=true;
                Notify("attention","weather-location",UiText.Get("desktop.weather_location_not_updated"),UiText.Get("notification.location_permission_hint"),ToolTipIcon.Warning);
            }
            if(_quotaEscalations.Capture(status,UiText.Language=="en") is {} escalation)
                Notify("quota",escalation.Key,escalation.Title,escalation.Message,ToolTipIcon.Warning,quotaEscalation:true);
            if(status.Forecasts!=null)foreach(var (provider,estimate) in status.Forecasts){
                if(provider is "codex" or "claude" or "gemini")continue;
                if(!estimate.Risk||estimate.EmptyAt is not long end)continue;
                bool en=UiText.Language=="en";
                string period=estimate.Window=="week"?(en?"weekly":"周额度"):(en?"current window":"当前周期额度");
                bool urgent=estimate.Level=="critical";
                string title=urgent?(en?"Quota nearly exhausted":"额度即将耗尽"):(en?"Quota may run out early":"额度可能提前用完");
                string time=estimate.TimeLeft(status.EpochUtc,en);
                string message=end<=status.EpochUtc?time:en?$"about {time} left":$"预计还能用 {time}";
                Notify("quota",$"pace-{provider}-{estimate.Window}-{estimate.Reset}",title,
                    $"{provider} · {period} · {message}",ToolTipIcon.Warning);
            }
            timing.Step("capture");
            if(status.RuntimeHealth is {} health&&(health.Session!=_healthSession||health.Sequence>_healthSequence)) {
                _healthSession=health.Session;_healthSequence=health.Sequence;
                var alerts=health.Alerts.Where(a=>!a.HandledExternally).ToArray();
                if(alerts.Length>0)Notify("health",health.Session+":"+health.Sequence,
                    UiText.Format("tray.health",string.Join(" · ",alerts.Select(a=>a.Title).Distinct().Take(2))),
                    string.Join(" · ",alerts.Select(a=>a.ShortAdvice).Where(s=>s.Length>0).Distinct().Take(1)),
                    alerts.Any(a=>a.State=="error")?ToolTipIcon.Error:ToolTipIcon.Warning);
            }
            _services.ObserveConnections(_devices.Snapshot);
            timing.Step("connections");
            RefreshUpdateEntry();
            PollUpdates();
            timing.Step("updates");
            var codexForeground = ForegroundObserver.CodexVisible();
            timing.Step("foreground");
            if (codexForeground && !_codexWasForeground && status.Codex.CompletionActive)
                SessionActivityReader.Signals.Acknowledge();
            _codexWasForeground = codexForeground;
            if (status.Codex.CompletionSequence > _lastCompletionSequence)
            {
                _lastCompletionSequence = status.Codex.CompletionSequence;
                if (status.EpochUtc - status.Codex.CompletionAt < DisplayModes.CompletionNoticeSeconds)
                    Notify("completion",_lastCompletionSequence.ToString(),UiText.Get("desktop.task_completed"),UiText.Get("desktop.the_codex_task_has_completed_view_the_reply_on_your_computer_or_tab5"),ToolTipIcon.Info);
            }
            if(status.Gemini is {CompletionActive:true} gemini && gemini.CompletionSequence>_lastGeminiCompletion &&
               status.EpochUtc-gemini.CompletionAt is >=0 and <8){
                _lastGeminiCompletion=gemini.CompletionSequence;
                Notify("completion","gemini-"+_lastGeminiCompletion,"Gemini · "+UiText.Get("desktop.task_completed"),
                    UiText.Language=="en"?"View the reply in Antigravity or on TAB5.":"请在 Antigravity 或 TAB5 查看回复。",ToolTipIcon.Info);
            }
            bool needsInput=status.Codex.NeedsInput||status.Claude.NeedsInput||status.DomesticActivity?.NeedsInput==true;
            if(needsInput&&!_notificationAttention)Notify("attention",(++_attentionSequence).ToString(),UiText.Get("desktop.task_needs_attention"),UiText.Get("desktop.check_your_computer_for_an_action_that_needs_confirmation"),ToolTipIcon.Info);
            _notificationAttention=needsInput;
            if(_services.EspEnabled)UpdateAutomaticScreenSaver(status);
            timing.Step("notifications");
            PublishDisplayPolicy();
            timing.Step("display");
            var quotaPolicy=DisplayModes.Load(BridgeSettings.Load(),_selectedMode);
            timing.Step("policy");
            _runtime.Domestic.RefreshNext(quotaPolicy);
            timing.Step("quota");
            if (DateTimeOffset.UtcNow >= _nextQuotaWarning && _runtime.Domestic.TakeRefreshWarning(status.DomesticQuotas) is string warning) {
                _nextQuotaWarning=DateTimeOffset.UtcNow.AddSeconds(30);
                Notify("quota",warning,UiText.Get("desktop.could_not_update_model_quotas"),warning,ToolTipIcon.Warning);
            }
            timing.Step("warning");
            if (firstRefresh) startupTiming?.Invoke("first_refresh_completed");
        };

        _ = Task.Run(() => FlashUsbLease.ServeAsync(_serial.PauseForFlashAsync,
            _serial.ResumeAfterFlash, token =>
            {
                var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _flashActions.Enqueue(() => { RestartCycle(); done.TrySetResult(); });
                return done.Task.WaitAsync(token);
            }, _shutdown.Token, observeHandshake: _serial.ObserveFlashHandshake));
        var server = new LocalStatusServer(httpPort, _serial.ReadDeviceInfo, () => _tab5?.DiagnosticSummary ?? _tab5Error ?? "TAB5 未启用",_runtime.AcceptBrowserArtworkAsync,()=>_tab5?.CrashDiagnostic??"[]",()=>_runtime.MusicDiagnostic,tab5LiveInfo: token=>_tab5?.RefreshDiagnosticSummaryAsync(token)??Task.FromResult(_tab5Error??"TAB5 未启用"),espUsbInfo:()=>_serial.Diagnostics);
        _ = Task.Run(() => server.RunAsync(_runtime.Capture, _shutdown.Token));
        try{_services.ApplyAsync(_devices.Snapshot).GetAwaiter().GetResult();UpdateDemandAsync().GetAwaiter().GetResult();}
        catch(Exception ex){_tab5Error=ex.Message;}
        _flashActions.Enqueue(async ()=> {
            try{if(_tab5Error is not null)throw new InvalidOperationException(_tab5Error);}
            catch(Exception ex){_tab5Error=ex.Message;MessageBox.Show(ex.Message,UiText.Get("tray.service_failed"));ShowDevices();}
            if(_devices.Snapshot.Devices.Length==0||_devices.Snapshot.LegacyDecisionPending)ShowDevices();
            var token=_shutdown.Token;
            await RequestStartupWeatherLocationAsync();
            Tab5VoicePermission.OfferAtStartup(Tab5VoicePermission.RelevantAtStartup(_devices.Snapshot),_center,token);
        });
        // No first Tick before ApplyAsync/UpdateDemand and the startup queue
        // have been installed. The original readiness and exit checks remain
        // in the Tick/Idle handshake, not in this timer start.
        startupTiming?.Invoke("service_initialization_returned");
        _timer.Start();
    }

    private Task UpdateDemandAsync() {
        _demand=DeviceDataDemand.From(_devices.Snapshot,DisplayModes.Load(BridgeSettings.Load(),_selectedMode),BridgeSettings.Load().Get("domestic_provider","qwen"),QuotaProviderSelection.LegacyGoogleChoice(BridgeSettings.Load()));
        return _runtime.ApplyDemandAsync(_demand);
    }
    private void ShowDevices(string page="devices") {
        if(_center is null||_center.IsDisposed) {
            _center=new DeviceCenterForm(_devices,_services.View,HandleDeviceAction,ChangeDeviceAsync,AddDevice,HandleMenuAction,
                key=>key=="startup"?StartupRegistration.IsEnabled:_devices.Snapshot.DesktopQuotaHistory,ChangeStartupAsync);
            _center.FormClosing+=(_,e)=>{if(!e.Cancel&&!ClosePanels())e.Cancel=true;};
        }
        _center.SetAvailableUpdates(AvailableUpdateCount());
        _center.Reload();_center.ShowPage(page);SettingsWindow.Present(_center);
    }
    private bool ClosePanels() {
        if(!_panels.CloseAll())return false;
        foreach(var form in _center?.OwnedForms.ToArray()??[]) {if(form.IsDisposed)continue;form.Close();if(!form.IsDisposed&&form.Visible)return false;}
        return true;
    }
    private Form PanelOwner() {if(_center is null||_center.IsDisposed||!_center.Visible)ShowDevices();return _center!;}
    private Task<DialogResult> ShowPanelAsync(string key,Form form) {
        UnsavedChanges.TrackKnown(form);
        return _panels.ShowAsync(key,form,PanelOwner());
    }
    private void PresentPanel(string key,Form form) {UnsavedChanges.TrackKnown(form);_panels.Present(key,form,PanelOwner());}
    private void ShowCommonSettings(bool bridge) {
        ShowDevices(bridge?"bridge-settings":"accounts");
    }
    private void RebuildMenu() {
        var old=_icon.ContextMenuStrip;
        _icon.ContextMenuStrip=DeviceCenterMenu.Build(_devices.Snapshot,HandleDeviceAction,HandleMenuAction);
        RefreshUpdateEntry();
        _icon.Text=_devices.Snapshot.Devices.Any(d=>d.Kind==HardwareKind.Esp8266&&d.Enabled)
            ?UiText.Get("tray.tip_preview"):UiText.Get("tray.tip_center");
        old?.Dispose();
        _center?.Reload();
    }

    private IReadOnlyDictionary<string,GalleryUpdate>? _badgeGalleryCatalog;
    private long _badgeGalleryRevision=-1;
    private int _badgeGalleryCount;
    private int AvailableUpdateCount() {
        int devices=_updates.Available.Count==0?0:UpdateReminder.AvailableDevices(UpdateDevices(),_updates.Available).Length;
        // Refresh device reports on the UI tick without rereading unchanged gallery manifests.
        long revision=GalleryPack.Revision;
        if(!ReferenceEquals(_badgeGalleryCatalog,_updates.Galleries)||_badgeGalleryRevision!=revision) {
            _badgeGalleryCount=_updates.Galleries.Count>0&&GalleryUpdateCatalog.Overview(_updates.Galleries).Available>0?1:0;
            _badgeGalleryCatalog=_updates.Galleries;_badgeGalleryRevision=revision;
        }
        return devices+_badgeGalleryCount;
    }

    private void RefreshUpdateEntry() {
        if(!_exiting&&_center is { IsDisposed:false })_center.SetAvailableUpdates(AvailableUpdateCount());
    }
    private async void AddDevice() {
        if(_changingDevices){MessageBox.Show(SettingsWindow.DialogOwner(_center),UiText.Get("tray.updating_retry"),UiText.Get("tray.add"));return;}
        _changingDevices=true;
        try{
        using var dialog=new AddDeviceForm(_devices.Snapshot);
        if(dialog.ShowDialog(SettingsWindow.DialogOwner(_center))!=DialogResult.OK||dialog.Added is not {} device)return;
        try{_devices.Add(device);await _services.ApplyAsync(_devices.Snapshot);await UpdateDemandAsync();RebuildMenu();if(_center is {IsDisposed:false})_center.SelectDevice(device.Id);}
        catch(Exception ex){_devices.Remove(device.Id);await _services.ApplyAsync(_devices.Snapshot);MessageBox.Show(ex.Message,UiText.Get("tray.add_failed"));RebuildMenu();return;}
        if(device.Kind==HardwareKind.Tab5)Tab5VoicePermission.OfferAtStartup(_tab5?.HasPairedDevice==true,_center,_shutdown.Token);
        }catch(Exception ex){MessageBox.Show(ex.Message,UiText.Get("tray.add_incomplete"));}finally{_changingDevices=false;}
    }
    private async Task ChangeDeviceAsync(RegisteredDevice device,bool remove) {
        if(_changingDevices||(device.Kind==HardwareKind.Esp8266?(_deviceOperationBusy||_serial.FlashBusy):_tab5?.Busy==true))throw new InvalidOperationException(UiText.Get("tray.operation_busy"));
        _changingDevices=true;var previous=_devices.Snapshot;
        try {
            CloseDeviceWindows(device.Id);
            var candidate=previous with {Devices=remove?previous.Devices.Where(d=>d.Id!=device.Id).ToArray():previous.Devices.Select(d=>d.Id==device.Id?d with{Enabled=!d.Enabled}:d).ToArray()};
            await _services.ApplyAsync(candidate);
            try{if(remove)_devices.Remove(device.Id);else _devices.Update(candidate.Devices.Single(d=>d.Id==device.Id));}
            catch{await _services.ApplyAsync(previous);throw;}
            await UpdateDemandAsync();RebuildMenu();
        }finally{_changingDevices=false;}
    }
    private void CloseDeviceWindows(string id) {
        var windows=_deviceWindows.GetValueOrDefault(id)?.ToList()??[];
        if(_devices.Snapshot.Devices.Any(d=>d.Id==id&&d.Kind==HardwareKind.Tab5)&&_tab5?.VoiceSettingsWindow is {} voice)windows.Add(voice);
        foreach(var form in windows.Distinct()) {
            if(form.IsDisposed)continue;form.Close();
            if(!form.IsDisposed&&form.Visible)throw new InvalidOperationException(UiText.Get("tray.draft_busy"));
            form.Dispose();
        }
        _deviceWindows.Remove(id);
    }
    private T DeviceWindow<T>(RegisteredDevice d,T form,string title,string? titleKey=null) where T:Form {
        form.Text=$"{d.Name} · {title}";
        if(titleKey is not null){var store=_devices;UiText.DeviceTitle(form,()=>store.Snapshot.Devices.FirstOrDefault(item=>item.Id==d.Id)?.Name??d.Name,titleKey);}
        if(!_deviceWindows.TryGetValue(d.Id,out var forms))_deviceWindows[d.Id]=forms=[];forms.Add(form);form.FormClosed+=(_,_)=>forms.Remove(form);return form;
    }
    private async void HandleDeviceAction(string id,string action) {
        try {
            if(_changingDevices)throw new InvalidOperationException(UiText.Get("tray.updating"));
            if(action=="open-device"){
                if(!_devices.Snapshot.Devices.Any(d=>d.Id==id))throw new InvalidOperationException(UiText.Get("tray.removed"));
                ShowDevices();_center!.SelectDevice(id);return;
            }
            if(action=="dismiss-legacy"){_devices.DismissLegacy();RebuildMenu();return;}
            if(action=="migrate-legacy") {
                if(MessageBox.Show(UiText.Get("tray.legacy_body"),UiText.Get("tray.legacy_title"),MessageBoxButtons.OKCancel)!=DialogResult.OK)return;
                _devices.Add(DeviceRegistryStore.Create(HardwareKind.Esp8266,"ESP8266 小屏",null));await _services.ApplyAsync(_devices.Snapshot);await UpdateDemandAsync();RebuildMenu();return;
            }
            if(action is "renamed" or "data-changed"){
                if(action=="renamed"){
                    await _services.ApplyAsync(_devices.Snapshot);
                    var renamed=_devices.Snapshot.Devices.Single(d=>d.Id==id);
                    if(_deviceWindows.TryGetValue(id,out var windows))foreach(var window in windows.Where(f=>!f.IsDisposed)){int suffix=window.Text.IndexOf(" · ",StringComparison.Ordinal);if(suffix>=0)window.Text=renamed.Name+window.Text[suffix..];}
                }
                await UpdateDemandAsync();RebuildMenu();return;
            }
            var current=_devices.Snapshot.Devices.SingleOrDefault(d=>d.Id==id)??throw new InvalidOperationException(UiText.Get("tray.removed"));
            var d=DeviceCapabilities.Require(_devices.Snapshot,id,action,_services.View(current).Online);
            if(action.StartsWith("mode:")){SelectDisplayMode(action[5..]);await UpdateDemandAsync();return;}
            if(action.StartsWith("animation:")){MigratedWeather.WeatherMonitor.Animation=action[10..];return;}
            bool Mode(string mode){try{DeviceCapabilities.Require(_devices.Snapshot,id,"mode:"+mode,true);bool applied=SelectDisplayMode(mode);if(applied)_=UpdateDemandAsync();return applied;}catch(Exception ex){MessageBox.Show(ex.Message);return false;}}
            string panelKey="device:"+id+":"+(action=="upgrade-tab5"?"tab5":action);
            if(action is "flash" or "backup" && _panels.Activate("device:"+id+":"+(action=="flash"?"backup":"flash")))
                throw new InvalidOperationException(UiText.Get("tray.close_upgrade"));
            if(_panels.Activate(panelKey)){
                if(action is "tab5" or "upgrade-tab5" && _tab5Form is {} tools) {
                    tools.SelectTools(action=="upgrade-tab5");
                    UiText.DeviceTitle(tools,()=>_devices.Snapshot.Devices.FirstOrDefault(item=>item.Id==id)?.Name??d.Name,action=="upgrade-tab5"?"tab5.connection.upgrade":"tray.connection");
                }
                return;
            }
            switch(action) {
                case "gallery-browser":
                    using(var form=DeviceWindow(d,new GalleryBrowserForm(),UiText.Get("gallery.browser"),"gallery.browser"))await ShowPanelAsync(panelKey,form);
                    RefreshUpdateEntry();break;
                case "tab5-display":
                    if(_tab5 is null)throw new InvalidOperationException(UiText.Get("tray.tab5_service"));
                    using(var form=DeviceWindow(d,new Tab5DisplaySettingsForm(_tab5.DisplaySettingsAsync),UiText.Get("display.title"),"display.title"))await ShowPanelAsync(panelKey,form);break;
                case "task-pins":
                    using(var form=DeviceWindow(d,new Tab5TaskPinsForm(),UiText.Get("pins.title"),"pins.title"))await ShowPanelAsync(panelKey,form);break;
                case "computer-control":
                    using(var form=DeviceWindow(d,new ComputerControlForm(),UiText.Get("computer.title"),"computer.title"))await ShowPanelAsync(panelKey,form);break;
                case "agenda":
                    using(var form=DeviceWindow(d,new AgendaForm(),UiText.Get("agenda.title"),"agenda.title"))await ShowPanelAsync(panelKey,form);break;
                case "data":
                    using(var form=DeviceWindow(d,new DeviceDataForm(_devices,d.Id,_runtime.ReadConfigurationForSettings),UiText.Get("data.title"),"data.title"))if(await ShowPanelAsync(panelKey,form)==DialogResult.OK){
                        if(d.Kind==HardwareKind.Tab5&&_tab5 is {} service)service.ActivitySourceEnabled=_devices.Snapshot.Devices.Any(x=>x.Id==d.Id&&x.Enabled&&x.Sources.Contains("activity"));
                        await UpdateDemandAsync();RebuildMenu();}break;
                case "upgrade-tab5":
                    if(_tab5?.Busy==true)throw new InvalidOperationException(UiText.Get("tray.upgrade_busy"));
                    goto case "tab5";
                case "tab5":
                    if(_tab5 is null)throw new InvalidOperationException(_services.Error??UiText.Get("tray.service_restart"));
                    string toolsTitle=action=="upgrade-tab5"?"tab5.connection.upgrade":"tray.connection";
                    if(_tab5Form is null||_tab5Form.IsDisposed)_tab5Form=DeviceWindow(d,new Tab5ConnectionForm(_tab5,showUpgrade:action=="upgrade-tab5"),UiText.Get(toolsTitle),toolsTitle);
                    else _tab5Form.SelectTools(action=="upgrade-tab5");
                    PresentPanel(panelKey,_tab5Form);break;
                case "voice": if(_tab5 is null)throw new InvalidOperationException(UiText.Get("tray.not_connected"));_tab5.ShowVoiceSettings(PanelOwner());break;
                case "birthday-settings": using(var form=DeviceWindow(d,new BirthdaySettingsForm(),UiText.Get("birthday.title"),"birthday.title"))await ShowPanelAsync(panelKey,form);break;
                case "legacy-settings":
                    using(var form=DeviceWindow(d,new LegacyDeviceSettingsForm(_serial,d.ConnectionMode,
                         ()=>_services.View(_devices.Snapshot.Devices.Single(x=>x.Id==d.Id)),
                         ()=>HandleDeviceAction(d.Id,"reset"),()=>EspUsbReady(d.Id),
                         ()=>HandleDeviceAction(d.Id,"info"),()=>HandleDeviceAction(d.Id,"fallback")),UiText.Get("connection.title"),"connection.title"))if(await ShowPanelAsync(panelKey,form)==DialogResult.OK){
                        var previous=_devices.Snapshot;
                        var updated=previous.Devices.Single(x=>x.Id==d.Id) with {ConnectionMode=form.SelectedMode};
                        var candidate=previous with {Devices=previous.Devices.Select(x=>x.Id==d.Id?updated:x).ToArray()};
                        await _services.ApplyAsync(candidate);
                        try{_devices.Update(updated);}catch{await _services.ApplyAsync(previous);throw;}
                        _runtime.ReloadSettings();var value=BridgeSettings.Load().Get("screensaver_timeout_minutes");
                        _screenSaverMinutes=int.TryParse(value,out int minutes)&&minutes is >0 and <=1440?minutes:0;
                        RebuildMenu();
                    }break;
                case "cycle":
                    using(var form=DeviceWindow(d,new CycleSettingsForm(_serial,policy=>{
                        _selectedMode=policy.SelectedMode;_automaticScreenSaver=false;_temporaryWakeUntil=null;
                        _cycleStartedAt=DateTimeOffset.UtcNow.ToUnixTimeSeconds();PublishDisplayPolicy();_serial.SendDisplayMode(policy.SelectedMode);_=UpdateDemandAsync();
                     }),UiText.Get("display.title"),"display.title"))await ShowPanelAsync(panelKey,form);break;
                case "mirror":
                    if(d.Kind==HardwareKind.Tab5) {
                        if(_tab5 is null)throw new InvalidOperationException(UiText.Get("tray.not_connected"));
                        if(_tab5Preview is null||_tab5Preview.IsDisposed)_tab5Preview=DeviceWindow(d,new Tab5ScreenPreviewForm(_tab5,()=>_devices.Snapshot.Devices.Any(current=>current.Id==d.Id&&current.Enabled)),UiText.Get("preview.title"),"preview.title");
                        _tab5Preview.Restart();SettingsWindow.Present(_tab5Preview);break;
                    }
                    if(_mirror is null||_mirror.IsDisposed)_mirror=DeviceWindow(d,new MirrorForm(_runtime.Capture,()=>_selectedMode,Mode,_serial.SendBrightness,()=>_serial.ReadDisplayInfoAsync(),deviceLanguage:()=>_serial.DisplayLanguage),UiText.Get("tray.mirror"),"tray.mirror");_mirror.ShowAtTray();break;
                case "appearance": await ShowAppearanceAsync(d);break;
                case "pet-gallery":
                    if(_petGallery is null||_petGallery.IsDisposed)_petGallery=DeviceWindow(d,new PetGalleryForm(mode=>Mode(mode)),UiText.Get("petgallery.assets"),"petgallery.assets");PresentPanel(panelKey,_petGallery);break;
                case "backup":
                case "flash":
                    string flashTitle=action=="backup"?"flash.backup":"tray.flash";
                    using(var form=DeviceWindow(d,new FirmwareFlashForm(preferredPort:_serial.PortName,bridgeRunning:true,expectedUsbIdentity:d.UsbIdentity,
                        observeHandshake:_serial.ObserveFlashHandshake,backupOnlyMode:action=="backup"),UiText.Get(flashTitle),flashTitle))await ShowPanelAsync(panelKey,form);
                    break;
                case "info": if(EspUsbReady(id))await ManageDeviceAsync(false);break;
                case "reset": await ManageDeviceAsync(true);break;
                case "fallback": await TestFallbackAsync(id);break;
            }
        }catch(Exception ex){MessageBox.Show(ex.Message,UiText.Get("tray.operation_failed"));}
    }

    private async Task ShowAppearanceAsync(RegisteredDevice device) {
        using var form=DeviceWindow(device,new DeviceAppearanceForm(MigratedWeather.WeatherMonitor.Animation,
            value=>MigratedWeather.WeatherMonitor.Animation=value,owner=>ImportPet(owner),
            owner=>PetAnimationStore.Shared.RestoreDefault(owner),owner=>{
                HandleDeviceAction(device.Id,"pet-gallery");
            }),UiText.Get("appearance.title"),"appearance.title");await ShowPanelAsync("device:"+device.Id+":appearance",form);
    }

    private async void HandleMenuAction(string action)
    {
        try {
            string panelKey="common:"+action;
            if(_panels.Activate(panelKey))return;
            switch(action) {
                case "devices": ShowDevices();break;
                case "add-device": AddDevice();break;
                case "bridge-settings": ShowCommonSettings(true);break;
                case "microphone-permission": Tab5VoicePermission.ShowManually(PanelOwner(),Tab5VoiceSettings.Load().Provider=="doubao");break;
                case "accounts": ShowCommonSettings(false);break;
                case "refresh":
                    if(_refreshBusy)return;_refreshBusy=true;
                    try{await _runtime.RefreshAsync();_mirror?.Invalidate();}finally{_refreshBusy=false;}break;
                case "startup": await ChangeStartupAsync(!StartupRegistration.IsEnabled);RebuildMenu();break;
                case "quota-trend": if(_trend is null||_trend.IsDisposed)_trend=new QuotaTrendForm();PresentPanel(panelKey,_trend);break;
                case "settings": ShowSettings();break;
                case "stocks-settings": ShowSettings("stocks");break;
                case "weather-settings": ShowWeatherSettings();break;
                case "authorize": ShowDomesticAuth();break;
                case "status": ShowStatus();break;
                case "updates": ShowUpdates();break;
                case "notifications": using(var form=new NotificationSettingsForm(_notifications))await ShowPanelAsync(panelKey,form);break;
                case "runtime-health": using(var form=new RuntimeHealthForm(_runtime.Health))await ShowPanelAsync(panelKey,form);break;
                case "configuration-backup": using(var form=new ConfigurationBackupForm(()=>{
                    _runtime.ReloadSettings();_selectedMode=DisplayModes.Load(BridgeSettings.Load()).SelectedMode;_automaticScreenSaver=false;
                    _cycleStartedAt=DateTimeOffset.UtcNow.ToUnixTimeSeconds();PublishDisplayPolicy();if(_services.EspEnabled)_serial.SendDisplayMode(_selectedMode);_=UpdateDemandAsync();RebuildMenu();
                }))await ShowPanelAsync(panelKey,form);break;
                case "about": using(var dialog=new AboutForm())await ShowPanelAsync(panelKey,dialog);break;
                case "exit": ExitThread();break;
                default: ShowDevices();break;
            }
        }catch(Exception ex){MessageBox.Show(ex.Message,UiText.Get("tray.bridge_failed"),MessageBoxButtons.OK,MessageBoxIcon.Warning);}
    }

    private async Task ChangeStartupAsync(bool enabled)
    {
        if(_startupBusy)throw new InvalidOperationException(UiText.Get("tray.startup_busy"));
        _startupBusy=true;
        try{await Task.Run(()=>StartupRegistration.SetEnabled(enabled));}
        finally{_startupBusy=false;}
    }

    private void Notify(string kind,string key,string title,string message,ToolTipIcon icon,bool quotaEscalation=false) {
        var decision=_notifications.Evaluate(kind,key,title,DateTimeOffset.Now,completionOnDevice:kind=="completion"&&!key.StartsWith("gemini-",StringComparison.Ordinal)&&_tab5?.CompletionNoticeAvailable==true,quotaEscalation:quotaEscalation);
        if(decision.Show){_updateBalloon=false;_weatherBalloon=kind=="attention"&&key=="weather-location";_healthBalloon=kind=="health";_icon.ShowBalloonTip(10000,title,message,icon);}
        if(decision.Sound)_=Task.Run(kind=="health"?CompletionChime.PlayHealth:CompletionChime.Play);
    }
    private bool SelectDisplayMode(string mode)
    {
        if (!_services.EspEnabled||!DisplayModes.IsValid(mode)) return false;
        if (!DisplayModes.TrySelect(mode,out var policy,out var error))
        { MessageBox.Show(error, UiText.Get("tray.display_mode")); return false; }
        _selectedMode = mode;
        _automaticScreenSaver = false;
        _temporaryWakeUntil = null;
        if(mode=="auto")_cycleStartedAt=policy.CycleStartedAt;
        PublishDisplayPolicy();
        if (!_serial.SendDisplayMode(mode))
        {
            MessageBox.Show(UiText.Get("tray.display_saved"), "AI-bot",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        return true;
    }

    private void PublishDisplayPolicy()
    {
        var selected = _automaticScreenSaver
            ? _temporaryWakeUntil.HasValue ? DisplayModes.Resolve(_runtime.Capture(),"auto") : "screensaver"
            : _selectedMode;
        _runtime.SetDisplayPolicy(DisplayModes.Load(BridgeSettings.Load(), selected) with { CycleStartedAt = _cycleStartedAt });
    }

    private void RestartCycle()
    {
        if(!_services.EspEnabled)return;
        _selectedMode = "auto";
        _automaticScreenSaver = false;
        _temporaryWakeUntil = null;
        _cycleStartedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        PublishDisplayPolicy();
        _serial.SendDisplayMode("auto");
    }

    private void UpdateAutomaticScreenSaver(StatusSnapshot status)
    {
        var timeout = BridgeSettings.Load().Get("screensaver_timeout_minutes");
        _screenSaverMinutes = int.TryParse(timeout, out var minutes) && minutes is > 0 and <= 1440 ? minutes : 0;
        var aiWorking = status.Gemini?.State=="working" || status.Codex.State == "working" || status.Claude.State == "working" || status.DomesticActivity?.State == "working";
        var attention = status.Codex.NeedsInput || status.Claude.NeedsInput || status.DomesticActivity?.NeedsInput == true;
        var newAlert = attention && !_lastAttention || status.Codex.CompletionActive && status.Codex.CompletionSequence > _lastWakeCompletion;
        _lastAttention = attention; _lastWakeCompletion = status.Codex.CompletionSequence;
        var musicPlaying = status.Music?.Playing == true;
        if (_screenSaverMinutes == 0 || _selectedMode == "screensaver")
        {
            _automaticScreenSaver = false;
            _temporaryWakeUntil = null;
            _lastAiWorking = aiWorking;
            _lastMusicPlaying = musicPlaying;
            return;
        }
        var idle = SystemIdleTime.Read();
        if (!_automaticScreenSaver && idle >= TimeSpan.FromMinutes(_screenSaverMinutes))
        {
            _automaticScreenSaver = true;
            _serial.SendDisplayMode("screensaver");
            _temporaryWakeUntil = null;
        }
        else if (_automaticScreenSaver && idle < TimeSpan.FromSeconds(3))
        {
            _automaticScreenSaver = false;
            _temporaryWakeUntil = null;
            _serial.SendDisplayMode(_selectedMode);
        }
        else if (_automaticScreenSaver &&
                 (newAlert || (musicPlaying && !_lastMusicPlaying) || (aiWorking && !_lastAiWorking)))
        {
            var wakeMode = DisplayModes.Resolve(status,"auto");
            _temporaryWakeUntil = DateTimeOffset.UtcNow.AddSeconds(12);
            _serial.SendDisplayMode(wakeMode);
        }
        else if (_automaticScreenSaver && _temporaryWakeUntil <= DateTimeOffset.UtcNow)
        {
            _temporaryWakeUntil = null;
            _serial.SendDisplayMode("screensaver");
        }
        _lastAiWorking = aiWorking;
        _lastMusicPlaying = musicPlaying;
    }

    private void ShowStatus()
    {
        if(_statusForm is null||_statusForm.IsDisposed)
            _statusForm=new BridgeStatusForm(()=>BridgeStatusView.Capture(_devices.Snapshot,_services.View,_runtime.Capture(),_demand,_services.Error,_services.Health),ReconnectDeviceAsync,path=>_services.ExportDiagnostics(path,_devices.Snapshot));
        PresentPanel("common:status",_statusForm);
    }
    private UpdateDevice[] UpdateDevices()=>[new("bridge",UiText.Get("tray.update_bridge"),Application.ProductVersion.Split('+')[0],UiText.Get("tray.running"),true,"bridge",UiText.Get("tray.open_installer")),.._devices.Snapshot.Devices.Select(d=>{
        return UpdateDevice.From(d,_services.View(d));
    })];
    private PreparedUpdate? _installAfterExit;

    private async Task<bool> InstallUpdateAsync(UpdateDevice target,PreparedUpdate prepared,bool backupBefore) {
        prepared.VerifyUnchanged();
        if(_changingDevices||(target.Component=="bridge"?(_deviceOperationBusy||_services.Busy):target.Component=="esp8266"?(_deviceOperationBusy||_serial.FlashBusy):_tab5?.Busy==true))throw new InvalidOperationException(UiText.Get("tray.finish_operation"));
        var current=UpdateDevices().SingleOrDefault(d=>d.Id==target.Id);
        if(!UpdateService.SameTarget(target,current,prepared.Release))
            throw new InvalidOperationException(UiText.Get("tray.changed"));
        if(target.Component=="bridge") {
            string executable=Application.ExecutablePath;
#if AIBOT_USER_TRAY_TRIAL
            if(BridgeInstallation.IsMachineExecutable(executable)&&!BridgeElevation.IsAdministrator)
            {
                if(!StartupRegistration.IsOrdinaryTask(executable)||!DesktopUpdate.IsInstalled(executable))
                    throw new InvalidOperationException(UiText.Get("tray.changed"));
                return DesktopUpdate.OpenInteractive(prepared,start=>{
                    using var installer=System.Diagnostics.Process.Start(start);
                    return installer is not null;
                });
            }
#endif
            if(!DesktopUpdate.IsInstalled(executable)) {
                var start=new System.Diagnostics.ProcessStartInfo(prepared.File,DesktopUpdate.InstallerArguments){UseShellExecute=true};
                using var installer=System.Diagnostics.Process.Start(start);
                return installer is not null;
            }
            _installAfterExit=prepared;
            ExitThread();
            return _exiting;
        }
        var device=_devices.Snapshot.Devices.Single(d=>d.Id==target.Id);
        if(target.Component=="tab5") {
            if(_tab5 is null||!_tab5.HasPairedDevice||prepared.Tab5 is null)throw new InvalidOperationException(UiText.Get("tray.pair_connect"));
            if(_tab5Form is not null&&!_tab5Form.IsDisposed){_tab5Form.Close();if(!_tab5Form.IsDisposed&&_tab5Form.Visible)throw new InvalidOperationException(UiText.Get("tray.tab5_window_busy"));}
            _tab5.OfferOta(prepared.Tab5);
            _tab5Form=DeviceWindow(device,new Tab5ConnectionForm(_tab5,loadNetworks:false,showUpgrade:true),UiText.Get("tab5.connection.upgrade"),"tab5.connection.upgrade");PresentPanel("device:"+device.Id+":tab5",_tab5Form);
            if(Tab5Service.SupportsRemoteOta(target.Version))
                await _tab5.StartOtaAsync(_shutdown.Token);
        } else {
            if(UpdateService.IsLegacyEsp(target)&&MessageBox.Show(_updatesForm,
                UiText.Format("tray.prepare_esp_body",prepared.Release.Version),
                UiText.Get("tray.prepare_esp_title"),MessageBoxButtons.OKCancel,MessageBoxIcon.Information)!=DialogResult.OK)throw new OperationCanceledException();
            if(!UpdateService.SameTarget(target,UpdateDevices().SingleOrDefault(d=>d.Id==target.Id),prepared.Release))
                throw new InvalidOperationException(UiText.Get("tray.changed"));
            _deviceOperationBusy=true;
            try{string key="device:"+device.Id+":flash";if(_panels.Activate(key)||_panels.Activate("device:"+device.Id+":backup"))throw new InvalidOperationException(UiText.Get("tray.close_upgrade"));using var form=DeviceWindow(device,new FirmwareFlashForm(preferredPort:_serial.PortName,preparedFirmware:prepared.File,bridgeRunning:true,expectedUsbIdentity:device.UsbIdentity,
                startAutomatically:!UpdateService.IsLegacyEsp(target)&&target.Online&&_serial.PortName is not null&&device.UsbIdentity is not null,backupBefore:backupBefore,observeHandshake:_serial.ObserveFlashHandshake),UiText.Get("tray.firmware_upgrade"),"tray.firmware_upgrade");await ShowPanelAsync(key,form);}
            finally{_deviceOperationBusy=false;}
        }
        return true;
    }
    private async void PollUpdates() {
        if(_checkingUpdates||_exiting||DateTimeOffset.UtcNow<_nextUpdateNotice)return;
        _nextUpdateNotice=DateTimeOffset.UtcNow.AddSeconds(30);
        var preference=UpdateReminder.Read();if(!preference.Automatic)return;
        _checkingUpdates=true;
        try {
            if(DateTimeOffset.UtcNow>=_firstUpdateCheck&&_updates.IsCheckDue(UpdateCheckTrigger.Background))
                await _updates.CheckAsync(_shutdown.Token,UpdateCheckTrigger.Background);
            if(_exiting||_notifications.Options.IsQuiet(DateTime.Now))return;
            preference=UpdateReminder.Read();if(!preference.Automatic)return;
            var devices=UpdateDevices();var keys=UpdateReminder.Pending(devices,_updates.Available,preference);if(keys.Length==0)return;
            UpdateReminder.Remember(preference,keys);
            var pending=UpdateReminder.AvailableDevices(devices,_updates.Available)
                .Where(d=>keys.Contains(UpdateReminder.Key(d,_updates.Available[d.Component]))).ToArray();
            _updateBalloonDevice=pending[0].Id;
            string description=pending.Length==1
                ?$"{pending[0].Name}：{pending[0].Version} → {_updates.Available[pending[0].Component].Version}"
                :UiText.Format("tray.update_count",pending.Length);
            _notifications.IgnoreUntrackedBalloon();
            _weatherBalloon=false;_healthBalloon=false;_updateBalloon=true;
            _icon.ShowBalloonTip(10000,UiText.Get("tray.updates_available"),UiText.Format("tray.update_hint",description),ToolTipIcon.Info);
        }catch(Exception ex) when(ex is HttpRequestException or IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException or OperationCanceledException or KeyNotFoundException){
            // Query errors remain visible in the update center.
        }finally{_checkingUpdates=false;}
    }
    private void ShowUpdates(string? deviceId=null) {
        if(_updatesForm is null||_updatesForm.IsDisposed)_updatesForm=new UpdateCenterForm(UpdateDevices,InstallUpdateAsync,_updates);
        PresentPanel("common:updates",_updatesForm);
        _updatesForm.FocusUpdate(deviceId);
    }
    private async Task ReconnectDeviceAsync(string id) {
        if(_changingDevices||(_devices.Snapshot.Devices.SingleOrDefault(d=>d.Id==id)?.Kind==HardwareKind.Esp8266&&_deviceOperationBusy))throw new InvalidOperationException(UiText.Get("tray.operation_pending"));
        _changingDevices=true;
        try {
            CloseDeviceWindows(id);
            await _services.ReconnectAsync(_devices.Snapshot,id);
            _tab5?.Publish(_runtime.Capture());RebuildMenu();
        }finally{_changingDevices=false;}
    }

    private bool EspUsbReady(string id) =>
        !_deviceOperationBusy && !_changingDevices && !_services.Busy && !_serial.FlashBusy && _serial.UsbDataActive &&
        _devices.Snapshot.Devices.Any(d=>d.Id==id && d.Kind==HardwareKind.Esp8266 && d.Enabled && d.ConnectionMode!=EspConnectionMode.Wifi);

    internal static string EspDetails(UsbDeviceInfo info) =>
        UiText.Format("app.device_info_body",
            info.Firmware is {} version && EspFirmwareVersion.Read(version)==version ? version : "—",
            EspUsbRecovery.ValidId(info.DeviceId) ? info.DeviceId! : "—",
            SerialPublisher.IsPrivateIPv4(info.Ip) ? info.Ip : "—",info.UsbStatusCount,info.LanStatusCount);

    private async Task ManageDeviceAsync(bool reset)
    {
        if (_deviceOperationBusy) return;
        if (reset && MessageBox.Show(UiText.Get("tray.reset_body"),
                UiText.Get("tray.reset_title"), MessageBoxButtons.OKCancel, MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
        _deviceOperationBusy = true;
        try
        {
            var result = await Task.Run(() =>
            {
                if (reset) { _serial.ResetDeviceWiFi(); return UiText.Get("tray.reset_ok"); }
                return EspDetails(_serial.ReadDeviceInfo());
            });
            if (!_shutdown.IsCancellationRequested) MessageBox.Show(result, UiText.Get(reset?"tray.usb_admin":"connection.esp_details"));
        }
        catch (Exception ex)
        {
            if (!_shutdown.IsCancellationRequested) MessageBox.Show(
                reset ? UiText.Format("tray.usb_unconfirmed",ex.Message,UiText.Message("tray.usb_observe")) : UiText.Get("connection.esp_offline"), "AI-bot");
        }
        finally { _deviceOperationBusy = false; }
    }

    internal static bool ConfirmFallback(Func<bool> ready,Func<bool> confirm) => ready() && confirm() && ready();

    private async Task TestFallbackAsync(string id)
    {
        var port=_serial.PortName;
        bool Ready()=>port is not null && _serial.PortName==port && EspUsbReady(id) && _devices.Snapshot.Devices.Any(d=>d.Id==id && d.ConnectionMode==EspConnectionMode.Auto);
        if(!ConfirmFallback(Ready,()=>MessageBox.Show(UiText.Get("tray.fallback_body"), UiText.Get("tray.fallback_title"),
                MessageBoxButtons.OKCancel,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.OK))return;
        _deviceOperationBusy = true;
        try
        {
            await Task.Run(() => WifiFallbackTest.RunAsync(_serial, _shutdown.Token));
            if (!_shutdown.IsCancellationRequested) MessageBox.Show(UiText.Get("tray.fallback_ok"), "AI-bot");
        }
        catch (Exception ex)
        {
            if (!_shutdown.IsCancellationRequested) MessageBox.Show(UiText.Format("tray.test_failure",ex.Message), "AI-bot");
        }
        finally { _serial.ResumeTransmission(); _deviceOperationBusy = false; }
    }

    private void ShowSettings(string? section = null)
    {
        if(section=="weather"){ShowWeatherSettings();return;}
        if (_settingsForm is null || _settingsForm.IsDisposed)
        {
            _settingsForm = new SettingsForm(includeDeviceSettings:false,quotes:_runtime.Capture().Stocks?.Quotes);
            _settingsForm.FormClosed += (_,_)=>_runtime.ReloadSettings();
        }
        PresentPanel("common:settings",_settingsForm);
        _settingsForm.FocusSection(section);
    }

    internal void OpenZhipuAuthorization()
    {
        _runtime.Domestic.OpenAuthorization("zhipu");
    }

    private void ShowDomesticAuth()
    {
        var provider = BridgeSettings.Load().Get("domestic_provider", "qwen");
        _runtime.Domestic.OpenAuthorization(provider == "alibaba" ? "qwen" : provider);
    }

    private void ShowWeatherSettings()
    {
        if (_weatherSettings is null || _weatherSettings.IsDisposed)
            _weatherSettings = new MigratedWeather.WeatherSettingsForm(_runtime.Weather);
        PresentPanel("common:weather-settings",_weatherSettings);
    }

    private async Task RequestStartupWeatherLocationAsync()
    {
        if(AppPaths.IsPublicSelfTest||!MigratedWeather.WeatherMonitor.AutoLocation)return;
        const string requested="weather_location_prompted_for";
        var settings=BridgeSettings.Load();
        var identity=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(Application.ExecutablePath.ToUpperInvariant())));
        if(settings.Get(requested)==identity)return;
        _requestingWeatherLocation=true;
        try {
            var access=await MigratedWeather.WindowsLocation.RequestAccess();
            Tab5LocalDiagnostics.Write("WEATHER_LOCATION_CONSENT "+access);
            if(access is Windows.Devices.Geolocation.GeolocationAccessStatus.Allowed or Windows.Devices.Geolocation.GeolocationAccessStatus.Denied)
                settings.SaveEditable(new Dictionary<string,string>{{requested,identity}},out _);
            if(access==Windows.Devices.Geolocation.GeolocationAccessStatus.Allowed&&!_exiting)
                await _runtime.Weather.Refresh();
        }catch(Exception ex) when(ex is UnauthorizedAccessException or InvalidOperationException or PlatformNotSupportedException or System.Runtime.InteropServices.COMException) {
            Tab5LocalDiagnostics.Write("WEATHER_LOCATION_CONSENT_FAILED "+ex.GetType().Name);
        }finally {
            _requestingWeatherLocation=false;
        }
    }

    private void ImportPet(string? owner = null)
    {
        using var dialog = new OpenFileDialog
        {
            Title = UiText.Format("tray.pet_picker",owner is null?UiText.Message("tray.pet_common"):owner),
            Filter = UiText.Get("tray.pet_filter"),
            CheckFileExists = true,
            Multiselect = false
        };
        if (dialog.ShowDialog() != DialogResult.OK) return;
        if (!PetAnimation.TryImport(dialog.FileName, out var animation, out var licenseFile, out var error))
        {
            MessageBox.Show(error, "AI-bot", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        try
        {
            if (owner is null) PetAnimationStore.Shared.Save(animation!);
            else PetAnimationStore.Shared.Select(owner, animation!);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(UiText.Format("tray.pet_failure",ex.Message), "AI-bot",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        SelectDisplayMode(owner ?? "pet");
        MessageBox.Show(UiText.Format("tray.pet_saved",animation!.Frames.Length,Path.GetFileName(licenseFile)), "AI-bot",
            MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    protected override async void ExitThreadCore()
    {
        PreparedUpdate? update=_installAfterExit;_installAfterExit=null;
        if(_exiting||_updatesForm?.ShowActiveGalleryInstall()==true)return;
        if(!ClosePanels())return;
        if(update is not null) {
            try {DesktopUpdate.StartAfterExit(update,Application.ExecutablePath);}
            catch(Exception ex){MessageBox.Show(_center,ex.Message,UiText.Get("tray.update_cancelled"));return;}
        }
        _exiting=true;
        StartupUnavailable?.Invoke();
        _healthGuard?.BeginExit();
        _timer.Stop();
        _timer.Dispose();
        _exitSignal.Dispose();
        _serial.NotifyHostGoingAway();
        _mirror?.Close();_tab5Preview?.Close();
        _petGallery?.Close();
        _settingsForm?.Close();
        _weatherSettings?.Close();
        _tab5Form?.Close();
        Tab5VoicePermission.Close();
        _shutdown.Cancel();
        _updates.Dispose();
        await Task.WhenAll(_otaControlTask,_screenshots);
        await _services.StopAsync();
        _center?.Close();_trend?.Close();_statusForm?.Close();_updatesForm?.Close();
        _displayPower.Dispose();
        _runtime.Dispose();
        _healthGuard?.Dispose();
        _icon.Visible = false;
        _icon.Icon?.Dispose();
        _icon.Dispose();
        _shutdown.Dispose();
        base.ExitThreadCore();
    }
}
