using System.IO.Ports;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AIBotBridge;

// One collector (BridgeRuntime), independent device sessions. Never writes old display settings.
internal sealed partial class Tab5Service : IDisposable
{
    private readonly Tab5PairingStore _store;
    private readonly object _lifecycle=new();
    private readonly CancellationTokenSource _lifetime=new();
    private bool _stopping;
    private int _voiceRequests;
    private volatile Tab5BleVoice? _usbRpcPump;
    private readonly Tab5VoiceTransportPriority _voiceTransportPriority=new();
    private const int UsbComputerControlPage = 14;
    private volatile bool _usbOnComputerControlPage;
    internal bool BackgroundAssetTransferPaused=>BackgroundTransferPaused||(_voice as Tab5VoiceHost)?.Busy==true||
        (_voice is not Tab5VoiceHost {SettingsEnabled:false}&&_voiceTransportPriority.Active)||_usbRpcPump?.ExchangeActive==true;
    internal CancellationToken LifetimeToken=>_lifetime.Token;
    internal void BeginStop(){lock(_lifecycle){if(Busy)throw new InvalidOperationException("TAB5 正在录音、升级或安装，请结束后再试。");_stopping=true;RevokeReviewedAndRequests();_lifetime.Cancel();}}

    private readonly SemaphoreSlim _usbGate = new(1,1);
    private SerialPort? _usbPort;
    private long _usbGeneration;
    private readonly Tab5UsbState _usbState=new();
    private bool _usbDelta;
    internal Func<IReadOnlyList<FlashUsbDevice>> UsbDevices {get;set;}=FlashDeviceDiscovery.Read;
    private volatile string _hidDiagnostic="未触发";
    internal Tab5UIAutomation UIAutomation {get;}=new();
    // Only an explicitly constructed diagnostic service injects test activity.
    internal Func<long?>? DiagnosticInputClock {get;init;}
    private readonly string _session=Guid.NewGuid().ToString("N");
    private sealed record StatusPublication(byte[] Frame, byte[] LegacyFrame, byte[] PlainFrame, byte[] PlainLegacyFrame, long PublishedAt, bool ActivityEnabled, bool MusicActive,long AntigravityGeneration,long QuotaGeneration)
    {
        internal byte[] ForMaximum(int maximum, bool plain = false) => plain
            ? (PlainFrame.Length <= maximum - 28 ? PlainFrame : PlainLegacyFrame)
            : (Frame.Length <= maximum - 28 ? Frame : LegacyFrame);
    }
    private StatusPublication? _publishedStatus;
    internal Func<StatusSnapshot,StatusSnapshot>? QuotaProjection {get;set;}
    internal Func<long>? QuotaSelectionGeneration {get;set;}
    private long QuotaGeneration()=>QuotaSelectionGeneration?.Invoke()??0;
    private long StatusConsentGeneration()=>AntigravityGeneration()+QuotaGeneration();
    private bool PublicationCurrent(StatusPublication status)=>AntigravityCurrent(status.AntigravityGeneration)&&status.QuotaGeneration==QuotaGeneration();
    private int _statusMaximum=Tab5Protocol.MaximumFrame,_usbStatusMaximum=Tab5Protocol.MaximumFrame;
    private StatusSnapshot? _lastSnapshot;
    private long _sequence;
    private readonly Tab5Assets _assets=new();
    private readonly object _publishLock=new();
    private readonly Tab5CodexTasks _codexTasks;
    private readonly ClaudeSessionSampler _claudeSessions=new();
    internal ClaudeReplyReader ClaudeReplies { get; }
    internal ClaudeWorkspace ClaudeWorkspace { get; }
    // Use a fresh opaque identity per pairing, without exposing the pairing key.
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<Tab5Pairing,object> _claudeReviewBindings=new();
    // This optional data source is separate from the public StatusSnapshot and
    // all ESP/loopback projections. The manager supplies the live registry gate.
    private readonly AntigravityTab5SessionShare _antigravityShare=new();
    internal Func<string,string?>? AntigravityRegistryAllows {get;set;}
    private string? AntigravityRegistration(Tab5Pairing? pair)=>pair is not null && ActivitySourceEnabled && !Volatile.Read(ref _stopping) ? AntigravityRegistryAllows?.Invoke(pair.DeviceId) : null;
    internal bool AntigravitySharingAvailable=>AntigravityRegistration(_store.Current) is not null;
    private (long Generation,AntigravitySessionSummary? Summary) CaptureAntigravityShare()=>CaptureAntigravityShare(_store.Current);
    private (long Generation,AntigravitySessionSummary? Summary) CaptureAntigravityShare(Tab5Pairing? pair)=>_antigravityShare.Capture(pair,AntigravityRegistration(pair),PublicationClock());
    internal long AntigravityGeneration()=>CaptureAntigravityShare().Generation;
    private bool AntigravityCurrent(long generation)=>AntigravityGeneration()==generation;
    internal bool ShareAntigravity(object owner,AntigravitySessionState state,bool begin){
        var pair=_store.Current;string? registration=AntigravityRegistration(pair);long now=PublicationClock();
        long previous=_antigravityShare.Generation;
        bool success=begin?_antigravityShare.Begin(owner,pair,registration,state,now):_antigravityShare.Observe(owner,pair,registration,state,now);
        if(AntigravityGeneration()!=previous)Republish();return success;
    }
    internal void RevokeAntigravityShare(){_antigravityShare.ClearAll();RevokeReviewedAndRequests();Republish();}
    internal void StopAntigravityShare(object owner){StopAntigravityPreview(owner);long previous=_antigravityShare.Generation;_antigravityShare.Clear(owner);if(AntigravityGeneration()!=previous)Republish();}
    private volatile bool _activitySourceEnabled;
    internal bool ActivitySourceEnabled {
        get=>_activitySourceEnabled;
        set {
            bool changed=_activitySourceEnabled!=value;_activitySourceEnabled=value;
            if(!value){RevokeReviewedAndRequests();_claudeSessions.Capture(false,DateTimeOffset.Now);ClaudeReplies?.Invalidate();ClaudeWorkspace?.StopOwners();_ = CaptureAntigravityShare();}
            if(changed)Republish();
        }
    }
    private Tab5OtaPackage? _ota;
    private readonly Tab5FirmwareObservation _firmware=new();
    private int _otaTransfers;
    internal bool BackgroundTransferPaused=>Volatile.Read(ref _firmwareProbeRunning)>0||Volatile.Read(ref _otaTransfers)>0||Environment.TickCount64<Interlocked.Read(ref _rpcOtaUntil);
    private volatile string _otaTransferDiagnostic="尚无升级传输";
    private volatile string _httpReadDiagnostic="尚无 HTTP 回复读取";
    internal void RecordHttpRead(string phase,long started,int status=0,int bytes=0)=>
        _httpReadDiagnostic=$"{DateTime.Now:HH:mm:ss} {phase}; elapsed={Environment.TickCount64-started}ms; status={status}; bytes={bytes}";
    internal async Task TransferOtaAsync(Stream stream,byte[] image,string id,string capability,CancellationToken token,string encoding="") {
        bool fast=Tab5OtaFlow.Fast(capability);long started=Environment.TickCount64;
        bool compressed=fast&&encoding==Tab5OtaCompression.StreamEncoding;
        var delivery=StartOtaStream(image,id);
        using var transferStop=CancellationTokenSource.CreateLinkedTokenSource(token,_lifetime.Token,delivery.Stop.Token);
        token=transferStop.Token;
        try {
            token.ThrowIfCancellationRequested();
            byte[] payload=compressed?Tab5OtaCompression.Stream(image):image;
            await Tab5OtaFlow.WriteAsync(stream,payload,fast,token,sent=>
                _otaTransferDiagnostic=$"{(compressed?"Wi-Fi 分块压缩":fast?"TCP流控":"旧版兼容")}；镜像：{image.Length}；实际传输：{sent}/{payload.Length}；耗时毫秒：{Environment.TickCount64-started}；等待设备校验",compressed,
                end=>BeforeOtaStreamWrite(delivery,end,payload.Length));
        }catch { if(!delivery.StopRequested)_otaTransferDiagnostic=$"传输中断；耗时毫秒：{Environment.TickCount64-started}";throw; }
        finally {OtaTransferActive(false);}
    }
    internal void OtaTransferActive(bool active) {
        lock(_lifecycle){if(active){if(_stopping)throw new OperationCanceledException("TAB5 服务已停止。");Interlocked.Increment(ref _otaTransfers);}else Interlocked.Decrement(ref _otaTransfers);}
    }
    internal string OtaSummary=>HasOta&&Environment.TickCount64<Interlocked.Read(ref _rpcOtaUntil)?Volatile.Read(ref _ota)?.Version+" · 更新处理中，等待设备校验":_firmware.Summary(_store.Current?.DeviceId,Volatile.Read(ref _ota)?.Version,Volatile.Read(ref _otaTransfers)>0);
    internal string OtaTransferSummary=>_otaTransferDiagnostic;
    internal string OtaNotes=>Volatile.Read(ref _ota)?.Notes??"";
    internal bool HasOta=>Volatile.Read(ref _ota) is not null;
    internal void OfferOta(string path)=>OfferOta(Tab5OtaPackage.Load(path));
    internal void OfferOta(Tab5OtaPackage image) {lock(_lifecycle){
        if(_stopping||Busy||OtaStopPending)throw new InvalidOperationException(OtaStopPending?"正在等待设备结束升级，确认后才能重新选择固件。":"设备忙，请稍后提供固件。");
        if(_otaDelivery is {StopRequested:true} previous&&image.OfferId==previous.Image.OfferId)image=image with {OfferId=Guid.NewGuid().ToString("N")};
        _otaDelivery?.Stop.Dispose();_otaDelivery=new(image);_otaTransferDiagnostic="尚无升级传输";
        Volatile.Write(ref _ota,image);_remoteOtaStatus="";
    }}
    internal void CancelOta(){lock(_lifecycle){if(Busy||RemoteOtaPending)throw new InvalidOperationException("设备正在处理操作，暂时不能停止提供固件。");Volatile.Write(ref _ota,null);}}
    private ITab5VoiceEndpoint? _voice;
    private readonly Dictionary<string,long> _voiceNonces=[];
    internal void AttachVoice(ITab5VoiceEndpoint voice)=>_voice=voice;
    internal bool AllowUnregisteredInstall {get;set;}
    internal string WindowTitle {get;set;}="TAB5";
    internal Form? VoiceSettingsWindow=>(_voice as Tab5VoiceHost)?.SettingsWindowForm;
    internal void ShowVoiceSettings(IWin32Window owner){if(_voice is Tab5VoiceHost host)host.ShowNamedSettings(owner,WindowTitle+" · 语音设置");else _voice?.ShowSettings(owner);}
    // The installed Doubao keyboard hook ignores SendInput. Ask the paired
    // TAB5 to send the shortcut through its composite USB keyboard interface.
    internal bool TryVoiceHidToggle(string shortcut)=>TryVoiceHidToggle(shortcut,()=>true);
    internal bool TryVoiceHidToggle(string shortcut,Func<bool> current)
    {
        if(Environment.GetEnvironmentVariable("AIBOT_TAB5_USB_PAUSED")=="1")return false;
        _hidDiagnostic="开始键盘切换";
        if(shortcut is not ("LeftAltSpace" or "RightAltSpace" or "CtrlAltSpace"))return false;
        var pairing=_store.Current;
        var name=Volatile.Read(ref _reservedPort);
        if(pairing is null||string.IsNullOrEmpty(name)){_hidDiagnostic="USB 设备不可用";return false;}
        if(!_usbGate.Wait(500)){_hidDiagnostic="USB 正忙，未发送快捷键";return false;}
        string stage="identity";
        try {
            {
                var port=GetOrOpenUsbPort(name);
                port.ReadTimeout=400;
                port.DiscardInBuffer();
                if(ReadIdentityAsync(port,CancellationToken.None).GetAwaiter().GetResult()!=pairing.DeviceId){_hidDiagnostic="USB 设备身份不匹配，未发送快捷键";return false;}
                ClaimUsbHostAsync(port,pairing,CancellationToken.None).GetAwaiter().GetResult();
                if(!current()||!ReferenceEquals(_store.Current,pairing))return false;
                stage="toggle";
                Send(port,new {version=1,type="tab5_hid_toggle",shortcut});
                if(!VoiceHidReply(port,"tab5_hid_probe_start",pairing.DeviceId)){_hidDiagnostic="快捷键已请求，启动确认未返回";return false;}
                stage="confirm";
                // CDC and HID stay enumerated together. Keep DTR and the port
                // stable while the device finishes its keyboard report.
                long until=Environment.TickCount64+10000;
                while(Environment.TickCount64<until) {
                    Send(port,new {version=1,type="tab5_hid_status"});
                    if(VoiceHidStatus(port,pairing.DeviceId)) {
                        _hidDiagnostic="键盘已确认";
                        return true;
                    }
                    Thread.Sleep(100);
                }
            }
            _hidDiagnostic="键盘确认超时";
            return false;
        } catch(Exception ex) when(ex is IOException or InvalidOperationException or UnauthorizedAccessException or TimeoutException or System.ComponentModel.Win32Exception) {
            _hidDiagnostic=$"{stage}: {ex.GetType().Name} / 0x{ex.HResult:X8}";
            RecordUsbFailure("voice_hid_"+stage,ex);
            CloseUsbPort();
            return false;
        } finally { _usbGate.Release(); }
    }
    private static bool VoiceHidReply(SerialPort port,string type,string deviceId)
    {
        long deadline=Environment.TickCount64+1200;
        while(Environment.TickCount64<deadline) {
            string line;
            try{line=port.ReadLine();}catch(TimeoutException){continue;}
            if(!line.StartsWith(Tab5Protocol.Prefix,StringComparison.Ordinal))continue;
            try {
                using var doc=JsonDocument.Parse(line[Tab5Protocol.Prefix.Length..]);
                var root=doc.RootElement;
                if(root.TryGetProperty("type",out var t)&&t.GetString()==type&&
                    root.TryGetProperty("deviceId",out var id)&&id.GetString()==deviceId)return true;
            }catch(JsonException){ }
        }
        return false;
    }
    private static bool VoiceHidStatus(SerialPort port,string deviceId)
    {
        long until=Environment.TickCount64+500;
        while(Environment.TickCount64<until) {
            string line;
            try{line=port.ReadLine();}catch(TimeoutException){continue;}
            if(!line.StartsWith(Tab5Protocol.Prefix,StringComparison.Ordinal)){
                // Raw CDC output may contain unrelated data. Never persist it.
                continue;
            }
            try {
                using var doc=JsonDocument.Parse(line[Tab5Protocol.Prefix.Length..]);
                var root=doc.RootElement;
                if(root.TryGetProperty("type",out var type)&&type.GetString()=="hid_status"&&
                    root.TryGetProperty("deviceId",out var id)&&id.GetString()==deviceId&&
                    root.TryGetProperty("valid",out var valid)&&valid.ValueKind==JsonValueKind.True&&
                    root.TryGetProperty("stage",out var stage)&&stage.TryGetInt32(out int step)&&step==9&&
                    root.TryGetProperty("error",out var error)&&error.TryGetInt32(out int code)&&code==0)return true;
            }catch(JsonException){ }
        }
        return false;
    }
    private readonly HashSet<string> _actionNonces=[];
    private readonly Queue<string> _actionNonceOrder=new();
    private readonly object _actionLock=new();
    private long _lastActionTick,_lastReadTick,_lastDraftTick;
    private long _usbResourceChunks;
    private string? _host;
    private int _port;
    private volatile string _statusFrameDiagnostic="尚未生成";
    private bool _statusFrameDegraded;
    private long _statusFallbacks,_statusRecoveries;
    private volatile string _usbStatus="未配对";
    private volatile string _usbConnectionDiagnostic="尚无连接采样";
    private volatile string _usbConnectionAttempt="";
    private long _usbConnectionStageAt;
    private string UsbConnectionDiagnostic=>_usbConnectionDiagnostic+(_usbConnectionAttempt.Length==0?"":$"; current={_usbConnectionAttempt}; stageAgeMs={Environment.TickCount64-Interlocked.Read(ref _usbConnectionStageAt)}");
    private volatile string _bleStatus="未配对";
    private volatile string _bleDiagnostic="尚无传输";
    private volatile string _bleRpcDiagnostic="尚无请求";
    private volatile string _bleVoiceDiagnostic="尚无请求";
    private volatile string _readBatchDiagnostic="尚无批次";
    private volatile string _bleLastFailure="无";
    private volatile string _usbRpcLastFailure="无";
    private volatile string _usbRpcFirstFailure="无";
    private readonly Tab5CrashDiagnostics _crashes=new();
    private long _wifiRequestAt,_wifiReportAt,_usbAckAt,_bleAckAt;
    // Dashboard/upgrade diagnostics retain the last observed version. Update
    // comparison uses only a report from a currently confirmed transport.
    private sealed record UpdateFirmwareReport(Tab5Pairing Pair,string? Version,long At,int Page=-1,bool GalleryIdle=false,bool OwnerConfirmed=false);
    private volatile UpdateFirmwareReport? _usbUpdateReport,_wifiUpdateReport,_bleUpdateReport;
    private string? CurrentUpdateFirmware(long now,bool usb,bool wifi,bool ble) {
        var pair=_store.Current;
        var reports=new[]{usb&&!_usbAuthenticationRejected?_usbUpdateReport:null,wifi?_wifiUpdateReport:null,ble?_bleUpdateReport:null};
        // Wi-Fi has already passed its 8-second gate; USB/BLE use their existing 15-second gate.
        return reports.Where(r=>r is not null&&r.Pair==pair&&now-r.At is >=0 and <15000)
            .OrderByDescending(r=>r!.At).FirstOrDefault()?.Version;
    }
    private volatile string _usbDataActive="";
    internal long LastCommunicationAt=>Math.Max(Interlocked.Read(ref _wifiRequestAt),Math.Max(Interlocked.Read(ref _usbAckAt),Interlocked.Read(ref _bleAckAt)));
    private int _installBusy;
    private bool BusyExceptOtaLease=>Volatile.Read(ref _benchmarkRunning)>0||Volatile.Read(ref _rpcRequests)>0||Volatile.Read(ref _voiceRequests)>0||Volatile.Read(ref _otaTransfers)>0||Volatile.Read(ref _installBusy)>0||(_voice as Tab5VoiceHost)?.Busy==true;
    internal bool Busy=>BusyExceptOtaLease||Environment.TickCount64<Interlocked.Read(ref _rpcOtaUntil);
    internal string? PairedId=>_store.Current?.DeviceId;
    internal bool WeatherOnline {
        get {
            var pair=_store.Current;
            if(pair is null) return false;
            var usb=_usbUpdateReport;
            return DeviceDataDemand.TabWeather(Environment.TickCount64,
                usb?.Pair==pair ? Interlocked.Read(ref _usbAckAt) : 0,
                _wifiUpdateReport?.Pair==pair ? Interlocked.Read(ref _wifiRequestAt) : 0,
                _bleUpdateReport?.Pair==pair ? Interlocked.Read(ref _bleAckAt) : 0,
                !_usbAuthenticationRejected && (!_usbHostBinding || (_usbHostClaimed && usb?.OwnerConfirmed==true)));
        }
    }
    internal DeviceView DeviceView { get {long now=Environment.TickCount64;bool Recent(long at)=>at>0&&now-at<15000;bool usb=Recent(Interlocked.Read(ref _usbAckAt)),wifi=WifiBridgeReady(now,Interlocked.Read(ref _wifiRequestAt)),ble=Recent(Interlocked.Read(ref _bleAckAt));string wifiStatus=WifiConnectionStatus;return new(usb||wifi||ble,Busy?"正在处理":usb||wifi||ble?"在线":"离线",$"USB：{(usb?"已连接":"未连接")}  Wi-Fi：{wifiStatus}  蓝牙：{(ble?"已连接":"未连接")}\n当前通道：{(usb?"USB":wifi?"Wi-Fi":ble?"蓝牙":"无")}",_firmware.LastVersion(PairedId),usb?"已连接":"未连接",wifiStatus,ble?"已连接":"未连接",usb?"USB":wifi?"Wi-Fi":ble?"蓝牙":"无",CurrentUpdateFirmware(now,usb,wifi,ble));}}
    private volatile bool _wifiReportedConnected;
    private static bool WifiBridgeReady(long now,long request)=>request>0&&now>=request&&now-request<8000;
    internal static string DescribeWifi(long now,long request,long report,bool connected)=>WifiBridgeReady(now,request)?"已联网 · 桥接正常":
        report>0&&now>=report&&now-report<8000?connected?"已联网 · 桥接未通":"未联网":"等待设备回报";
    private string WifiConnectionStatus=>DescribeWifi(Environment.TickCount64,Interlocked.Read(ref _wifiRequestAt),Interlocked.Read(ref _wifiReportAt),_wifiReportedConnected);
    private volatile string _voiceAuthStatus="尚无语音请求";
    private volatile string _unlockHistory="解锁记录：等待设备回传";
    internal string DiagnosticSummary => ProfileDiagnostic+"\n"+_unlockHistory+"\nWi-Fi 解锁："+(_wifiUnlock?.Diagnostic??"尚无请求")+GalleryDiagnostic+TcpUploadDiagnostic+GalleryHostDiagnostic+"\n"+ConnectionSummary+"\n"+Summary+"\n"+DeviceHealthDiagnostic+"\n语音鉴权："+_voiceAuthStatus+"；键盘诊断："+_hidDiagnostic+"\n语音会话："+(_voice as Tab5VoiceHost)?.Diagnostic+"\nCodex 直达："+Tab5QuickConsole.NavigationDiagnostic+"\nCodex 草稿："+Tab5CodexComposer.Diagnostic+"\nCodex 快捷发送："+Tab5CodexComposer.SubmitDiagnostic+"\nCodex 清空："+Tab5CodexComposer.ClearDiagnostic+"\nCodex 发送："+_codexTasks.SubmitDiagnostic+"\n蓝牙传输："+_bleDiagnostic+"\n历史读取："+_codexTasks.ReadDiagnostic+"; "+_readBatchDiagnostic+"\nHTTP 回复读取："+_httpReadDiagnostic+"\n蓝牙语音："+_bleVoiceDiagnostic+"\n蓝牙 RPC："+_bleRpcDiagnostic+"\n蓝牙最近中断："+_bleLastFailure+"\nUSB RPC："+_usbRpcTiming+"\nUSB 连接阶段："+UsbConnectionDiagnostic+"\nUSB 调度：otaActive="+BackgroundTransferPaused+"; rpcGateWaitMs="+Interlocked.Read(ref _usbRpcGateWaitMs)+"; rpcGateWaitPeakMs="+Interlocked.Read(ref _usbRpcGateWaitPeakMs)+"; metricsDeferred="+Interlocked.Read(ref _usbMetricsDeferred)+"\nUSB 主机认证恢复："+_usbHostRecovery+"\nUSB 状态恢复：attempts="+Interlocked.Read(ref _usbStatusRecoveryAttempts)+"; confirmed="+Interlocked.Read(ref _usbStatusRecoverySucceeded)+"\nUSB RPC 首次中断："+_usbRpcFirstFailure+"\nUSB RPC 最近中断："+_usbRpcLastFailure+"\nUSB 控制最近中断："+_usbControlFailure+"\n图片上传："+_imageUploadDiagnostic+"\n固件传输："+_otaTransferDiagnostic+"\n电脑升级："+RemoteOtaStatus+"\n启动核验："+_upgradeDiagnostic+"\nWi-Fi 临时功耗状态："+_wifiPowerDiagnostic+"\n蓝牙升级预检："+_bleOtaProbeDiagnostic+"\n蓝牙预检射频："+_bleRadioDiagnostic+"\n蓝牙临时 Wi-Fi 隔离："+_wifiIsolationDiagnostic+"\n蓝牙预检分段："+_bleProbeTrace.Json+"\n蓝牙参数对照："+_bleQueueComparison.Json+"\n传输测速："+_benchmarkDiagnostic+"\n封面传输："+_assets.Diagnostic;
    private string? _reservedPort;
    internal string CrashDiagnostic=>_crashes.Snapshot;
    // All callers hold _usbGate. Keeping DTR and the CDC handle stable avoids
    // a device open/close cycle every two seconds during audio capture.
    private SerialPort GetOrOpenUsbPort(string name) {
        if(_usbPort is { IsOpen:true } existing && string.Equals(existing.PortName,name,StringComparison.OrdinalIgnoreCase))return existing;
        CloseUsbPort();
        return _usbPort=Open(name);
    }
    private void CloseUsbPort() {
        _usbHostBinding=_usbHostClaimed=false;_usbHostNonce=_usbHostEndpoint="";
        _usbHostFullStatusAt=_usbHostClaimAt=_usbHostRecoveryAt=0;
        Interlocked.Increment(ref _usbGeneration);
        _usbUpdateReport=null;ObserveReviewedMailbox("USB",null);
        Interlocked.Exchange(ref _usbAckAt,0);
        _usbOnComputerControlPage=false;
        _usbDataActive="";
        _usbState.Reset();_usbDelta=false;
        _usbStatusMaximum=Tab5Protocol.MaximumFrame;
        _usbMetricsDiagnosticPrevious=null;
        _usbPacked=false;_usbRpcVersion=_usbTelemetryVersion=_usbRpcWait=0;_usbRpcBinary=_usbRxBatch=false;_usbRpcChunk=2048;var port=_usbPort;_usbPort=null;
        if(port is not null)_usbStatus="USB 已断开，等待重新连接";
        if(!DisposeUsbPort(port))_usbStatus="USB 已断开，等待重新连接";
    }
    internal static bool DisposeUsbPort(IDisposable? port) {
        try {port?.Dispose();return true;}
        // Windows may report ERROR_NO_SUCH_DEVICE while disposing a CDC
        // handle after unplug/reboot. The handle has already been detached;
        // this cleanup failure must not terminate the reconnect worker.
        catch(IOException) {return false;}
        catch(InvalidOperationException) when(port is System.IO.Ports.SerialPort) {return false;}
        catch(System.ComponentModel.Win32Exception ex) when(ex.NativeErrorCode is 6 or 21 or 31 or 121 or 995 or 1167) {return false;}
    }
    internal string? ReservedPort => Volatile.Read(ref _reservedPort);
    internal bool HasPairedDevice => _store.Current is not null;
    internal string Summary => $"设备：{_store.Current?.DeviceId ?? "未配对"}\nUSB：{_usbStatus}\n蓝牙：{_bleStatus}\nWi-Fi 服务：{_host ?? "等待可用局域网"}:{_port}\n状态帧：{_statusFrameDiagnostic}";
    internal string ConnectionSummary {
        get {
            return $"USB：{_usbStatus}\nWi-Fi：{WifiConnectionStatus}\n蓝牙：{_bleStatus}\n{HostBindingSummary}\n电脑服务地址：{_host??"等待可用局域网"}{(_port>0?":"+_port:"")}";
        }
    }
    private readonly Tab5UsbDiagnostic? _nativeAcceptance;
    internal Action<string,string,string,string,int>? DraftObservation { get; init; }
    internal Tab5Service(Tab5PairingStore? store=null,Tab5CodexTasks? codexTasks=null,Tab5Gallery? gallery=null,Tab5UsbDiagnostic? acceptance=null,bool presentationOnly=false) {
        ClaudeReplies=new(()=>ActivitySourceEnabled);
        _nativeAcceptance=acceptance;
        ClaudeWorkspace=acceptance?.CreateWorkspace(()=>ActivitySourceEnabled)??new(()=>ActivitySourceEnabled);if(!presentationOnly)ClaudeWorkspace.Start();
        _store=store??new();
        _codexTasks=codexTasks??new();
        _gallery=gallery??new();
        if(!presentationOnly&&_store.Current is { } pair) _reservedPort=FlashDeviceDiscovery.Read().FirstOrDefault(d=>d.Identity==pair.UsbIdentity)?.Port;
    }
    private object ConnectionHealthFor(StatusSnapshot snapshot,Tab5OtaPackage? image) => new { otaReceiptPreserveDraft=1,uiAutomationCommand=UIAutomation.CommandForFrame(snapshot.CapturedAt.ToUnixTimeMilliseconds(),owner:UiAutomationOwner), screenPreviewCommand=ScreenPreview.CommandForFrame(snapshot.CapturedAt.ToUnixTimeMilliseconds()), hostBindingVersion=1,hostId=_store.Current is {} hostPair?Tab5HostBinding.Id(hostPair):"",hostName=Tab5HostBinding.Name(Environment.MachineName),voiceEnabled=(_voice as Tab5VoiceHost)?.SettingsEnabled,displayCommand=DisplayCommand,otaCommand=RemoteOtaCommandForFrame(snapshot.CapturedAt.ToUnixTimeMilliseconds(),image),bootVerifyCommand=BootVerifyCommandForFrame(snapshot.CapturedAt.ToUnixTimeMilliseconds()),runtimeDiagnosticCommand=RuntimeDiagnosticCommand,galleryPacks=GalleryPack.ContentRevisions(),gallerySyncVersion=1,galleryStream=1,computerControlVersion=1,unlockCredentialVersion=2,wifiUnlockVersion=WifiKeyboardSettings.Configured&&_pinStore.IsEnabled(_store.Current)?1:0,
        bleStandby=Tab5BleClient.ReportStandby(Environment.TickCount64,Interlocked.Read(ref _usbAckAt),Interlocked.Read(ref _bleAckAt),_usbDataActive,_bleStatus) };
    private long _musicPublishedAt, _snapshotAt;
    private int _publicationRequested;
    private static readonly int[] StatusTaskLimits = [80,64,56,48,40,32,24,16,8,2];
    private System.Buffers.ArrayBufferWriter<byte>? _statusScratch;
    internal void Publish(StatusSnapshot snapshot) => Publish(snapshot,false);
    private void Publish(StatusSnapshot snapshot,bool reuseSample)
    {
        long sampledAt=PublicationClock();
        lock(_publishLock) {
        if(!reuseSample)_snapshotAt=sampledAt;
        _lastSnapshot=snapshot;
        var pairing=_store.Current; if(pairing is null) return;
        bool activityEnabled=ActivitySourceEnabled;
        var google=CaptureAntigravityShare(pairing);
        long quotaGeneration=QuotaGeneration();
        snapshot=QuotaProjection?.Invoke(snapshot)??snapshot;
        if(!ActivitySourceEnabled)snapshot=snapshot with { Gemini=null };
        if(quotaGeneration!=QuotaGeneration()){Republish();return;}
        var resource=BackgroundAssetTransferPaused?null:_assets.Next(snapshot);var sequence=Interlocked.Increment(ref _sequence);
        var advertisedImage=Volatile.Read(ref _ota);
        var health=ConnectionHealthFor(snapshot,advertisedImage);
        var bound=ActivitySourceEnabled?ClaudeWorkspace.Selection(SessionActivityReader.Signals.ClaudeIdentity.Select(snapshot.CapturedAt),snapshot.CapturedAt):null;
        var observed=_claudeSessions.Capture(ActivitySourceEnabled,snapshot.CapturedAt,bound?.SessionId);
        bool safeTitle=(snapshot.Claude.State is "idle" or "offline")&&!snapshot.Claude.NeedsInput&&
            (snapshot.DomesticActivity is null||(snapshot.DomesticActivity.State is "idle" or "offline")&&!snapshot.DomesticActivity.NeedsInput);
        Dictionary<string,object?>? claudeSession=bound is not null?new(){{"lastActivity",bound.Activity.ToUnixTimeSeconds()},{"title",observed?.Title}}:observed is null?null:new(){{"lastActivity",observed.LastActivity.ToUnixTimeSeconds()},{"title",safeTitle?observed.Title:null}};
        var readBinding=ClaudeReplies.Advertise(bound?.SessionId??(safeTitle?observed?.Id:null),observed?.Title,snapshot.CapturedAt);
        if(claudeSession is not null){claudeSession["readBinding"]=readBinding;claudeSession["repliesEnabled"]=ClaudeReplies.IsEnabled;if((bound?.SessionId??(safeTitle?observed?.Id:null)) is {} selected)claudeSession["taskId"]=ClaudeWorkspace.Alias(selected);}
        if(bound is not null)snapshot=snapshot with {Claude=bound.Tool with {TokensToday=snapshot.Claude.TokensToday,AgeSeconds=Math.Max(0,(long)(snapshot.CapturedAt-bound.Activity).TotalSeconds)},DomesticActivity=null};
        int maximum=Volatile.Read(ref _statusMaximum),budget=Tab5StatusCapacity.Budget(maximum);
        var codexProjection=_codexTasks.CaptureProjection(StatusTaskLimits[0]);
        object? ClaudeProjection(int limit)=>ClaudeWorkspace.Snapshot(limit,claudeSession?.GetValueOrDefault("taskId") as string,pairing.DeviceId);
        var status=Tab5Protocol.CaptureStatus(snapshot,pairing.DeviceId,_session,sequence,_assets.Ids,advertisedImage?.Offer,health,claudeSession,DiagnosticInputClock,_codexTasks.CloudSnapshot(activityEnabled),google.Summary,GeminiCatalogRevision(pairing),activityEnabled?GeminiFocus(pairing,snapshot.Gemini):null);
        int level=0;
        var codex=codexProjection(StatusTaskLimits[level]);
        var claude=ClaudeProjection(64);
        // Scratch belongs to the serialized publisher. Only accepted frames escape to transport readers.
        var scratch = _statusScratch ??= new(16 * 1024);
        using var writer = new Utf8JsonWriter(scratch, new JsonWriterOptions { Encoder = Tab5Protocol.StatusJson.Encoder });
        void EncodeCandidate() {
            scratch.ResetWrittenCount();
            writer.Reset(scratch);
            JsonSerializer.Serialize(writer, status(resource, codex, claude), Tab5Protocol.StatusJson);
            writer.Flush();
            if (scratch.Capacity > 2 * Tab5Protocol.MaximumStatusFrame) _statusScratch = null;
        }
        EncodeCandidate();
        int initialBytes=scratch.WrittenCount;
        byte[] Fit(int cap,byte[]? prior,out bool degraded,out string[] deferredFields) {
            int target=Tab5StatusCapacity.Budget(cap);
            if(scratch.WrittenCount>target && resource is not null) {
                resource=null;
                EncodeCandidate();
            }
            // A candidate that exceeded the larger capacity also exceeds the smaller one.
            while(scratch.WrittenCount>target && level+1<StatusTaskLimits.Length) {
                int limit=StatusTaskLimits[++level];
                codex=codexProjection(limit);
                if(limit<64)claude=ClaudeProjection(limit);
                EncodeCandidate();
            }
            degraded=scratch.WrittenCount>target;
            deferredFields=[];
            return degraded?Tab5StatusRecovery.Build(scratch.WrittenSpan,prior,out deferredFields,cap):scratch.WrittenSpan.ToArray();
        }
        var previous=Volatile.Read(ref _publishedStatus);
        if(previous?.QuotaGeneration!=quotaGeneration)previous=null; // Never recover deselected quotas from an older full frame.
        var frame=Fit(maximum,previous?.Frame,out bool degraded,out var skipped);
        int taskLimit=StatusTaskLimits[level];
        var plain=resource is null?frame:WithoutResource(frame);
        var legacy=frame.Length>Tab5StatusCapacity.Budget(Tab5Protocol.MaximumFrame)
            ?Fit(Tab5Protocol.MaximumFrame,previous?.LegacyFrame,out _,out _):frame;
        string deferred="";
        if(degraded) {
            if(!_statusFrameDegraded)_statusFallbacks++;
            _statusFrameDegraded=true;deferred="; deferred="+string.Join(",",skipped);
        } else if(_statusFrameDegraded) {
            _statusFrameDegraded=false;_statusRecoveries++;
        }
        _statusFrameDiagnostic=$"bytes={frame.Length}; initialBytes={initialBytes}; maximum={maximum-28}; target={budget}; legacyBytes={legacy.Length}; taskLimit={taskLimit}; degraded={_statusFrameDegraded}; fallbacks={_statusFallbacks}; recoveries={_statusRecoveries}"+deferred;
        long tick=PublicationClock();
        var plainLegacy=ReferenceEquals(frame,legacy)?plain:resource is null?legacy:WithoutResource(legacy);
        if(quotaGeneration!=QuotaGeneration()){Republish();return;}
        Volatile.Write(ref _publishedStatus,new(frame,legacy,plain,plainLegacy,_snapshotAt,activityEnabled,
            snapshot.Music is {Title.Length:>0,TimelineAvailable:true},google.Generation,quotaGeneration));
        Interlocked.Exchange(ref _musicPublishedAt,tick);
        }
    }
    // Transport readers only take immutable, complete publications. Work is
    // coalesced into the manager-owned publisher, including command refreshes.
    private void Republish() => Interlocked.Exchange(ref _publicationRequested,1);
    internal Func<MusicSnapshot?>? MusicCapture {get;set;}
    internal Func<long> PublicationClock {get;set;}=()=>Environment.TickCount64;
    private StatusPublication? FreshPublication() {
        var status=Volatile.Read(ref _publishedStatus);
        if(status is null)return null;
        if(!PublicationCurrent(status)){Republish();return null;}
        return status.ActivityEnabled==ActivitySourceEnabled && PublicationClock()-status.PublishedAt is >=0 and <6000 ? status : null;
    }
    private static byte[] WithoutResource(byte[] frame) {
        var root=JsonNode.Parse(frame)!;
        if(root["data"]?["resource"] is null)return frame;
        root["data"]!["resource"]=null;
        return JsonSerializer.SerializeToUtf8Bytes(root,Tab5Protocol.StatusJson);
    }
    internal void RefreshPublication() {
        lock(_publishLock) {
            if(Interlocked.Exchange(ref _publicationRequested,0)!=0 && _lastSnapshot is {} snapshot)
                Publish(snapshot,true);
            var previous=FreshPublication();
            if(previous is null || PublicationClock()-_musicPublishedAt<500 || MusicCapture is not {} capture)return;
            var music=capture();
            // Recheck after sampling: a blocked source cannot renew expired state.
            if(FreshPublication()!=previous)return;
            var now=DateTimeOffset.Now;
            long sequence=Interlocked.Increment(ref _sequence);
            byte[] Refresh(byte[] frame,int maximum) {
                var root=JsonNode.Parse(frame)!;var data=root["data"]!;
                root["sequence"]=sequence;
                data["music"]=JsonSerializer.SerializeToNode(music,Tab5Protocol.StatusJson);
                data["time"]=now.ToString("HH:mm:ss");data["epochUtc"]=now.ToUnixTimeSeconds();
                data["epochMilliseconds"]=now.ToUnixTimeMilliseconds();data["capturedAt"]=JsonSerializer.SerializeToNode(now,Tab5Protocol.StatusJson);
                data["pcInput"]=JsonSerializer.SerializeToNode(new {session=_session,sequence,lastInputTickMs=DiagnosticInputClock is null?SystemIdleTime.LastInputTickMilliseconds():DiagnosticInputClock()},Tab5Protocol.StatusJson);
                var bytes=JsonSerializer.SerializeToUtf8Bytes(root,Tab5Protocol.StatusJson);
                return bytes.Length<=maximum-28?bytes:frame;
            }
            var frame=Refresh(previous.PlainFrame,Volatile.Read(ref _statusMaximum));
            var legacy=ReferenceEquals(previous.PlainFrame,previous.PlainLegacyFrame)&&frame.Length<=Tab5Protocol.MaximumFrame-28
                ?frame:Refresh(previous.PlainLegacyFrame,Tab5Protocol.MaximumFrame);
            Volatile.Write(ref _publishedStatus,new(frame,legacy,frame,legacy,previous.PublishedAt,previous.ActivityEnabled,
                music is {Title.Length:>0,TimelineAvailable:true},previous.AntigravityGeneration,previous.QuotaGeneration));
            Interlocked.Exchange(ref _musicPublishedAt,PublicationClock());
        }
    }
    internal byte[]? CurrentFrame => CurrentFrameForMaximum(Volatile.Read(ref _statusMaximum));
    internal byte[]? CurrentFrameForMaximum(int maximum) => FreshPublication()?.ForMaximum(maximum,BackgroundAssetTransferPaused);
    internal byte[]? Discover(byte[] packet,System.Net.IPAddress peer) {
        var pair=_store.Current;var host=_host;var port=_port;
        if(pair is null||host is null||port<=0||
           !System.Net.IPAddress.TryParse(host,out var address)||
           !address.Equals(LanPairingFactory.FindPrivateAddress(peer.ToString(),requireSubnet:true)))return null;
        return Tab5DiscoveryProtocol.Respond(packet,pair.DeviceId,Convert.FromBase64String(pair.Key),host,port);
    }
    internal void SetBinding(LanPairing? binding) {
        var host=binding?.Address.ToString();int port=binding?.Port??0;
        lock(_reviewedLanGate) {
            if(_host!=host||_port!=port)ReviewedLanBindingChangedLocked();
            _host=host;_port=port;
        }
    }
    internal string? UiAutomationOwner=>_store.Current is {} pair?Tab5HostBinding.Id(pair):null;
    internal bool WifiUiAutomationAvailable=>UiAutomationOwner is {} owner&&UIAutomation.WifiAvailable(owner);
    internal bool UsbUiAutomationActive=>_usbDataActive=="USB";
    internal byte[]? Respond(string id,string nonce,string proof,string? assets=null,string? assetsProof=null,string? firmware=null,string? firmwareProof=null,
        string? uiAutomation=null,string? uiAutomationProof=null)
    {
        long reviewedLan=ReviewedLanGeneration();
        var pairing=_store.Current;
        if(pairing is null || pairing.DeviceId!=id || !Tab5Protocol.ValidNonce(nonce)) return null;
        var key=Convert.FromBase64String(pairing.Key);
        if(!Tab5Protocol.Verify(key,"GET|"+id+"|"+nonce,proof)) return null;
        if(uiAutomation is {Length:>0 and <96}&&
            Tab5Protocol.Verify(key,"UI-AUTOMATION|"+nonce+"|"+uiAutomation,uiAutomationProof))
            UIAutomation.ObserveWifi(Tab5HostBinding.Id(pairing),uiAutomation);
        int maximum=Tab5Protocol.MaximumFrame;
        bool verifiedFirmware=firmware is not null&&firmware.Length<=31&&Tab5Protocol.Verify(key,"FIRMWARE|"+nonce+"|"+firmware,firmwareProof);
        if(verifiedFirmware) {
            maximum=Tab5StatusCapacity.ForFirmware(firmware!);
            ObserveFirmware(id,firmware!,republishOnCapacityChange:false);
        }
        // An HTTP status poll must not wait for the next catalog or music capture.
        var status=FreshPublication();
        if(status is null)return null;
        var frame=status.ForMaximum(maximum,BackgroundAssetTransferPaused);
        if(frame.Length>maximum-28)return null;
        if(verifiedFirmware&&Version.TryParse(firmware!.Split('-')[0],out var version)&&version>=new Version(0,2,40)) {
            frame=SelectTelemetryFrame(frame,1,true,version>=new Version(0,2,42),false,false,maximum)!;
        }
        long updateAt=Environment.TickCount64;
        _wifiUpdateReport=new(pairing,verifiedFirmware?firmware:null,updateAt);
        Interlocked.Exchange(ref _wifiRequestAt,updateAt);
        if(Tab5Assets.ValidIds(assets)&&Tab5Protocol.Verify(key,"ASSETS|"+nonce+"|"+assets,assetsProof))_assets.Acknowledge(assets);
        // Revocation or a pairing change can race compressed frame selection.
        // Do not return bytes from the superseded ACP consent generation.
        if(!ReferenceEquals(_store.Current,pairing)||!PublicationCurrent(status)){ResetTelemetryChannel(1);return null;}
        var encrypted=Tab5Protocol.Encrypt(key,nonce,frame,maximum);
        if(!ReferenceEquals(_store.Current,pairing)||!PublicationCurrent(status)){ResetTelemetryChannel(1);return null;}
        ObserveReviewedWifi(pairing,reviewedLan);
        return encrypted;
    }
    internal byte[]? OtaImage(string id,string nonce,string proof,string sha) {
        var pairing=_store.Current;var image=Volatile.Read(ref _ota);
        if(pairing is null||pairing.DeviceId!=id||image is null||image.Sha256!=sha||!Tab5Protocol.ValidNonce(nonce))return null;
        var key=Convert.FromBase64String(pairing.Key);
        return Tab5Protocol.Verify(key,$"GET|/tab5/v1/ota/{sha}|{id}|{nonce}",proof)?image.Image:null;
    }
    internal async Task<(int Status, object Body)> SubmitCodexAsync(string id,string nonce,string proof,byte[] packet,CancellationToken token,bool readOnly=false,bool imageOnly=false,bool rpcEnvelope=false)
    {
        var pairing=_store.Current;
        if(pairing is null || pairing.DeviceId!=id || !Tab5Protocol.ValidNonce(nonce) || packet.Length<28 || packet.Length>(imageOnly?Tab5CodexImages.MaxPacket:8192))
            return (401,new {error="unauthorized"});
        var key=Convert.FromBase64String(pairing.Key);
        var digest=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(packet)).ToLowerInvariant();
        if(!Tab5Protocol.Verify(key,$"POST|{id}|{nonce}|{digest}",proof))return (401,new {error="unauthorized"});
        byte[] clear;
        try {clear=Tab5Protocol.Decrypt(key,nonce,packet,imageOnly?Tab5CodexImages.MaxPacket:Tab5Protocol.MaximumFrame);} catch(System.Security.Cryptography.CryptographicException) {return (401,new {error="invalid_packet"});}
        JsonDocument doc;
        int imageOffset=0;
        try {
            if(imageOnly&&clear.AsSpan().StartsWith("T5I1"u8)){int metadata=Tab5ImageBinary.MetadataLength(clear);imageOffset=8+metadata;doc=JsonDocument.Parse(clear.AsMemory(8,metadata));}
            else doc=JsonDocument.Parse(clear);
        } catch(Exception ex) when(ex is JsonException or ArgumentException) {return (400,new {error="invalid_request"});}
        using(doc) {
        var root=doc.RootElement;
        if(root.ValueKind==JsonValueKind.Object&&root.TryGetProperty("op",out var opKind)&&opKind.ValueKind!=JsonValueKind.String)return (400,new {error="invalid_operation"});
        string operation=root.ValueKind==JsonValueKind.Object&&root.TryGetProperty("op",out var op)&&op.ValueKind==JsonValueKind.String?op.GetString()!:"send";
        if(operation is not ("send" or "read" or "read-ack" or "draft-save" or "draft-load" or "receipt" or "receipt-confirm" or "steer" or "interrupt" or "image-upload")||imageOnly!=(operation=="image-upload"))return (400,new {error="invalid_operation"});
        bool readOperation=operation is "read" or "read-ack" or "draft-load" or "receipt";
        if(readOnly!=readOperation)return (400,new {error="invalid_operation"});
        if(root.ValueKind!=JsonValueKind.Object || !root.TryGetProperty("session",out var session) || session.ValueKind!=JsonValueKind.String || session.GetString()!=_session ||
           !root.TryGetProperty("taskId",out var taskId) || !root.TryGetProperty("message",out var message) ||
           taskId.ValueKind!=JsonValueKind.String || message.ValueKind!=JsonValueKind.String ||
           !root.TryGetProperty("issuedAt",out var issuedAt) || issuedAt.ValueKind!=JsonValueKind.Number || !issuedAt.TryGetInt64(out var issued) ||
           issued < DateTimeOffset.UtcNow.AddSeconds(-90).ToUnixTimeMilliseconds() || issued > DateTimeOffset.UtcNow.AddSeconds(10).ToUnixTimeMilliseconds())
            return (400,new {error="invalid_request"});
        lock(_actionLock) {
            if(_actionNonces.Contains(nonce))return (409,new {error="already_submitted"});
            var tick=Environment.TickCount64;
            bool draftOperation=operation is "draft-save" or "draft-load";
            long lastTick=draftOperation?_lastDraftTick:readOnly?_lastReadTick:_lastActionTick;
            if(lastTick!=0 && tick-lastTick<(operation=="read"?100:1000))return (429,new {error="rate_limited"});
            if(draftOperation)_lastDraftTick=tick;else if(readOnly)_lastReadTick=tick;else _lastActionTick=tick;
            _actionNonces.Add(nonce);
            _actionNonceOrder.Enqueue(nonce);
            if(_actionNonceOrder.Count>1024)_actionNonces.Remove(_actionNonceOrder.Dequeue());
        }
        string readTurn=root.TryGetProperty("turnId",out var rt)&&rt.ValueKind==JsonValueKind.String?rt.GetString()!:"";
        int turnOffset=0;
        if(root.TryGetProperty("turnOffset",out var to)&&(to.ValueKind!=JsonValueKind.Number||!to.TryGetInt32(out turnOffset)||turnOffset is < -1 or > 1))return (400,new {error="invalid_turn"});
        int page=-1;
        if(readOnly&&root.TryGetProperty("page",out var pageValue)&&(pageValue.ValueKind!=JsonValueKind.Number||!pageValue.TryGetInt32(out page)||page < -1))return (400,new {error="invalid_page"});
        string requestId=root.TryGetProperty("requestId",out var request)&&request.ValueKind==JsonValueKind.String?request.GetString()!:"";
        string expectedTurn=root.TryGetProperty("expectedTurn",out var expected)&&expected.ValueKind==JsonValueKind.String?expected.GetString()!:"";
        string client=Text(root,"client");
        if(client.Length>0&&client is not ("codex" or "claude"))return(400,new{error="invalid_client"});
        if(_nativeAcceptance is not null&&!_nativeAcceptance.Allows(id,client,operation,root))return(409,new{error="outside_acceptance_case"});
        (int Status,object Body) ObserveDraft((int Status,object Body) result){
            // Diagnose a stalled device-side save without recording content,
            // session identities, or changing the draft/receipt state.
            if(operation=="draft-save")Tab5LocalDiagnostics.Write($"TAB5_DRAFT_SAVE client={(client=="claude"?"claude":"codex")} status={result.Status}");
            if(operation is "draft-save" or "draft-load" or "receipt" && Guid.TryParse(taskId.GetString(),out var task) && Guid.TryParse(requestId,out var request))
                DraftObservation?.Invoke(client=="claude"?"claude":"codex",operation,task.ToString(),request.ToString(),result.Status);
            return result;
        }
        if(client=="claude") {
            if(!ActivitySourceEnabled)return(403,new{error="claude_disabled"});
            if(imageOnly)return ClaudeWorkspace.Upload(id,taskId.GetString()!,requestId,imageOffset>0?clear[imageOffset..]:Convert.FromBase64String(Text(root,"image")));
            var claudeResult=await ClaudeWorkspace.HandleAsync(root,id,token,()=>ActivitySourceEnabled&&ReferenceEquals(_store.Current,pairing)&&_session==session.GetString(),_claudeReviewBindings.GetOrCreateValue(pairing));
            _nativeAcceptance?.Observe(operation,root,claudeResult);
            if(operation=="read"&&claudeResult.Status==200&&!rpcEnvelope)
                return(200,new{status="loaded",encrypted=Convert.ToBase64String(Tab5Protocol.Encrypt(key,nonce,JsonSerializer.SerializeToUtf8Bytes(claudeResult.Body,JsonDefaults.Options)))});
            return ObserveDraft(claudeResult);
        }
        if(imageOnly&&imageOffset>0)return _codexTasks.UploadImageBytes(id,taskId.GetString()!,requestId,clear[imageOffset..]);
        if(imageOnly)return root.TryGetProperty("image",out var image)&&image.ValueKind==JsonValueKind.String
            ?_codexTasks.UploadImage(id,taskId.GetString()!,requestId,image.GetString()!):(400,new{error="invalid_image"});
        string[] images=[];
        if(root.TryGetProperty("images",out var imageIds)) {
            if(imageIds.ValueKind!=JsonValueKind.Array||imageIds.GetArrayLength()>Tab5CodexImages.MaxCount||imageIds.EnumerateArray().Any(x=>x.ValueKind!=JsonValueKind.String))return(400,new{error="invalid_images"});
            images=imageIds.EnumerateArray().Select(x=>x.GetString()!).ToArray();
        }
        bool preserveDraft=root.TryGetProperty("preserveDraft",out var preserve)&&preserve.ValueKind==JsonValueKind.True;
        if(operation=="draft-save")return ObserveDraft(_codexTasks.Draft(taskId.GetString()!,requestId,message.GetString()!,images,id,preserveDraft));
        if(operation=="draft-load")return ObserveDraft(_codexTasks.Draft(taskId.GetString()!,requestId));
        if(operation=="receipt-confirm")return _codexTasks.ConfirmDelivery(taskId.GetString()!,requestId,id,message.GetString()!,expectedTurn,images);
        if(operation=="receipt")return ObserveDraft(await _codexTasks.ReceiptAsync(taskId.GetString()!,requestId,token,id,preserveDraft));
        if(operation=="read-ack")return await _codexTasks.ConfirmReadAsync(id,taskId.GetString()!,readTurn,requestId,token);
        if(operation=="read") {
            bool inlineReply=root.TryGetProperty("inlineReply",out var inline)&&inline.ValueKind==JsonValueKind.True;
            var result=await _codexTasks.ReadPageAsync(taskId.GetString()!,page,token,readTurn,turnOffset,inlineReply,id);
            // Public text must never be returned as cleartext over LAN. Bind the
            // encrypted response to this authenticated request's nonce.
            if(inlineReply&&result.Status==200) {
                byte[] data=BoundReadBatch(result.Body);
                using(var batch=JsonDocument.Parse(data))_readBatchDiagnostic=$"bytes={data.Length}; retained={batch.RootElement.GetProperty("neighbors").GetArrayLength()}";
                // RPC already seals the whole response with this request's nonce.
                // New readers avoid a second encrypted/base64 copy of every page.
                // HTTP and legacy RPC retain their existing encrypted envelope.
                if(rpcEnvelope&&root.TryGetProperty("rpcReplyVersion",out var format)&&format.TryGetInt32(out int v)&&v==1) {
                    var body=System.Text.Json.Nodes.JsonNode.Parse(data)!.AsObject();body["rpcReplyVersion"]=1;
                    if(root.TryGetProperty("packedReply",out var pack)&&pack.ValueKind==JsonValueKind.True) {
                        byte[] pageBytes=JsonSerializer.SerializeToUtf8Bytes(body,JsonDefaults.Options);
                        using var compressed=new MemoryStream();
                        using(var zipper=new System.IO.Compression.ZLibStream(compressed,System.IO.Compression.CompressionLevel.SmallestSize,true))zipper.Write(pageBytes);
                        var packed=new {packedReply=true,size=pageBytes.Length,payload=Convert.ToBase64String(compressed.ToArray())};
                        if(pageBytes.Length<=24576&&JsonSerializer.SerializeToUtf8Bytes(packed,JsonDefaults.Options).Length<pageBytes.Length)return(200,packed);
                    }
                    return(200,body);
                }
                return(200,new {status="loaded",encrypted=Convert.ToBase64String(Tab5Protocol.Encrypt(key,nonce,data))});
            }
            return result;
        }
        return await _codexTasks.SubmitAsync(taskId.GetString()!,message.GetString()!,token,requestId.Length>0?requestId:null,operation,expectedTurn,images,id,
            ()=>_store.Current==pairing&&_session==session.GetString());
        }
    }
    internal static byte[] BoundReadBatch(object body) {
        byte[] data=JsonSerializer.SerializeToUtf8Bytes(body,JsonDefaults.Options);
        if(data.Length<=16000)return data;
        var compact=System.Text.Json.Nodes.JsonNode.Parse(data)!.AsObject();
        var neighbors=compact["neighbors"]?.AsArray();
        while(data.Length>16000&&neighbors is {Count:>0}) {
            neighbors.RemoveAt(neighbors.Count-1);data=JsonSerializer.SerializeToUtf8Bytes(compact,JsonDefaults.Options);
        }
        return data;
    }
    // Serialize installer/probe access with every TAB5 heartbeat and pairing command.
    internal async Task WithInstallUsbAsync(FlashUsbDevice device, Func<Task> action, CancellationToken token)
    {
        if(!AllowUnregisteredInstall&&_store.Current is {} bound&&bound.UsbIdentity!=device.Identity)throw new InvalidOperationException("安装目标与已配对 TAB5 不一致，未开始刷写。");
        await _usbGate.WaitAsync(token);
        Interlocked.Increment(ref _installBusy);
        string? previous = _reservedPort;
        try {
            Volatile.Write(ref _reservedPort, device.Port);
            CloseUsbPort();
            FlashDeviceSelection.RequireSame(device, FlashDeviceDiscovery.Read());
            await action();
        } finally { CloseUsbPort(); Volatile.Write(ref _reservedPort, previous); Interlocked.Decrement(ref _installBusy);_usbGate.Release(); }
    }
    internal async Task CheckInstalledUsbAsync(FlashUsbDevice device, string mac, string version, string elfSha, CancellationToken token)
    {
        await WithInstallUsbAsync(device, async () => {
            using var port = Open(device.Port);
            long previous = -1;
            for (int i = 0; i < 3; i++) {
                port.DiscardInBuffer(); Send(port, new { version = 1, type = "tab5_ping" });
                using var hello = await ReadReplyAsync(port, "tab5_hello", token);
                previous = Tab5InstallBootCheck.Hello(hello.RootElement, mac, version, previous);
                if (i < 2) await Task.Delay(1200, token);
            }
            Send(port, new { version = 1, type = "tab5_ota_status" });
            using var diagnostic = await ReadReplyAsync(port, "tab5_ota_diagnostic", token);
            Tab5InstallBootCheck.Diagnostic(diagnostic.RootElement, version, elfSha);
        }, token);
    }
    internal async Task PairUsbAsync(FlashUsbDevice device,CancellationToken token,string? replacementId=null)
    {
        Volatile.Write(ref _reservedPort,device.Port);
        await _usbGate.WaitAsync(token);
        try {
            FlashDeviceSelection.RequireSame(device,FlashDeviceDiscovery.Read());
            var port=GetOrOpenUsbPort(device.Port);
            var id=await ReadIdentityAsync(port,token);
            if(_store.Current is { } existing&&existing.DeviceId!=id&&replacementId!=id)throw new Tab5IdentityConflictException(id);
            _reviewedAntigravity.RevokeAll();var pairing=_store.Pair(id,device.Identity);
            Send(port,new {version=1,type="tab5_pair",deviceId=id,key=pairing.Key,hostId=Tab5HostBinding.Id(pairing),name=Tab5HostBinding.Name(Environment.MachineName),host=_host,port=_port});
            await RequireAckAsync(port,"tab5_paired",token);
            _usbAuthenticationRejected=false;CloseUsbPort();
            _usbStatus="配对完成，等待状态数据";
        } finally { _usbGate.Release(); }
    }
    internal async Task ConfigureWifiAsync(string ssid,string password,CancellationToken token,string? label=null)
    {
        var pairing=_store.Current??throw new InvalidOperationException("请先通过 USB 配对。");
        if(Encoding.UTF8.GetByteCount(ssid) is <1 or >32 || Encoding.UTF8.GetByteCount(password)>63) throw new ArgumentException("Wi-Fi 名称或密码长度无效。");
        if(label is not null)ValidateWifiLabel(ssid,label);
        await _usbGate.WaitAsync(token);
        try {
            var device=FlashDeviceDiscovery.Read().FirstOrDefault(d=>d.Identity==pairing.UsbIdentity)??throw new IOException("请连接已配对 TAB5 的 USB 数据线。");
            var port=GetOrOpenUsbPort(device.Port);
            if(await ReadIdentityAsync(port,token)!=pairing.DeviceId) throw new IOException("USB 设备身份不匹配。");
            await ClaimUsbHostAsync(port,pairing,token);
            Send(port,new {version=1,type="tab5_wifi",deviceId=pairing.DeviceId,ssid,password,label});
            await RequireAckAsync(port,"tab5_wifi_saved",token);
        } finally { _usbGate.Release(); }
    }
    internal static void ValidateWifiLabel(string ssid,string label) {
        if(Encoding.UTF8.GetByteCount(ssid) is <1 or >32||Encoding.UTF8.GetByteCount(label)>48||label.Any(char.IsControl))
            throw new ArgumentException("请填写原 Wi-Fi 名称；备注最多 16 个汉字或 48 个英文字母，不能包含换行。");
    }
    internal async Task ConfigureWifiLabelAsync(string ssid,string label,CancellationToken token) {
        ValidateWifiLabel(ssid,label);
        var pairing=_store.Current??throw new InvalidOperationException("请先通过 USB 配对。");
        await _usbGate.WaitAsync(token);
        try {
            var device=FlashDeviceDiscovery.Read().FirstOrDefault(d=>d.Identity==pairing.UsbIdentity)??throw new IOException("请连接已配对 TAB5 的 USB 数据线。");
            var port=GetOrOpenUsbPort(device.Port);
            if(await ReadIdentityAsync(port,token)!=pairing.DeviceId)throw new IOException("USB 设备身份不匹配。");
            await ClaimUsbHostAsync(port,pairing,token);
            Send(port,new {version=1,type="tab5_wifi_label",deviceId=pairing.DeviceId,ssid,label});
            await RequireAckAsync(port,"tab5_wifi_label_saved",token);
        }finally{_usbGate.Release();}
    }
    internal sealed record SavedWifiNetwork(string Ssid,string Label,bool Connected,bool Selected);
    internal static SavedWifiNetwork[] ParseWifiList(JsonElement root,string deviceId) {
        if(!root.TryGetProperty("deviceId",out var id)||id.GetString()!=deviceId||
           !root.TryGetProperty("version",out var version)||!version.TryGetInt32(out var v)||v!=1||
           !root.TryGetProperty("networks",out var networks)||networks.ValueKind!=JsonValueKind.Array||networks.GetArrayLength()>10)
            throw new IOException("Wi-Fi 列表响应无效。");
        var result=new List<SavedWifiNetwork>();
        foreach(var entry in networks.EnumerateArray()) {
            string ssid=entry.GetProperty("ssid").GetString()??"",label=entry.GetProperty("label").GetString()??"";
            ValidateWifiLabel(ssid,label);
            if(result.Any(n=>n.Ssid==ssid))throw new IOException("Wi-Fi 列表包含重复网络。");
            result.Add(new(ssid,label,entry.GetProperty("connected").GetBoolean(),entry.GetProperty("selected").GetBoolean()));
        }
        return result.ToArray();
    }
    internal async Task<SavedWifiNetwork[]> ReadWifiNetworksAsync(CancellationToken token) {
        var pairing=_store.Current??throw new InvalidOperationException("请先通过 USB 配对。");
        await _usbGate.WaitAsync(token);
        try {
            var device=FlashDeviceDiscovery.Read().FirstOrDefault(d=>d.Identity==pairing.UsbIdentity)??throw new IOException("请连接 TAB5 USB。");
            var port=GetOrOpenUsbPort(device.Port);
            if(await ReadIdentityAsync(port,token)!=pairing.DeviceId)throw new IOException("USB 设备身份不匹配。");
            Send(port,new {version=1,type="tab5_wifi_list",deviceId=pairing.DeviceId});
            using var response=await ReadReplyAsync(port,"tab5_wifi_list",token);
            return ParseWifiList(response.RootElement,pairing.DeviceId);
        } catch(TimeoutException) {throw new TimeoutException("读取失败，请确认固件为 0.2.22 或更高版本。");}
        finally{_usbGate.Release();}
    }
    internal async Task ForgetWifiAsync(string ssid,CancellationToken token) {
        ValidateWifiLabel(ssid,"");
        var pairing=_store.Current??throw new InvalidOperationException("请先通过 USB 配对。");
        await _usbGate.WaitAsync(token);
        try {
            var device=FlashDeviceDiscovery.Read().FirstOrDefault(d=>d.Identity==pairing.UsbIdentity)??throw new IOException("请连接 TAB5 USB。");
            var port=GetOrOpenUsbPort(device.Port);
            if(await ReadIdentityAsync(port,token)!=pairing.DeviceId)throw new IOException("USB 设备身份不匹配。");
            await ClaimUsbHostAsync(port,pairing,token);
            Send(port,new {version=1,type="tab5_wifi_forget",deviceId=pairing.DeviceId,ssid});
            using var response=await ReadReplyAsync(port,"tab5_wifi_forgotten",token);
            if(response.RootElement.GetProperty("deviceId").GetString()!=pairing.DeviceId)throw new IOException("USB 设备身份不匹配。");
        }finally{_usbGate.Release();}
    }


    internal Task RunUsbAsync(CancellationToken token) {
        var status=RunUsbStatusAsync(token);
        _=status.ContinueWith(failed=>{
            var error=failed.Exception!.GetBaseException();_usbStatus="连接服务异常（"+error.GetType().Name+"）";RecordUsbFailure("status-worker",error);
            _usbConnectionDiagnostic="状态服务失败；"+error.GetType().Name+"；"+new System.Diagnostics.StackTrace(error).GetFrame(0)?.GetMethod()?.DeclaringType?.FullName;
        },CancellationToken.None,TaskContinuationOptions.OnlyOnFaulted|TaskContinuationOptions.ExecuteSynchronously,TaskScheduler.Default);
        return Task.WhenAll(status,RunUsbRpcAsync(token),RunUsbMetricsAsync(token));
    }
    internal async Task RunUsbStatusAsync(CancellationToken token)
    {
        while(!token.IsCancellationRequested) {
            bool pendingResources=false;
            // Local hardware verification can reserve the serial port for a
            // standalone HID checker while Wi-Fi/BLE keep the display current.
            if(Environment.GetEnvironmentVariable("AIBOT_TAB5_USB_PAUSED")=="1") {
                _usbStatus="诊断采集中（临时暂停）";
                await _usbGate.WaitAsync(token);
                try{CloseUsbPort();}finally{_usbGate.Release();}
                await Task.Delay(2000,token);
                continue;
            }
            var pairing=_store.Current;
            if(pairing is not null) {
                bool gateHeld=false;string stage="enumerate";
                bool connecting=_usbPort is null||!_usbPort.IsOpen;long began=Environment.TickCount64,stageAt=began;
                var timings=new List<string>();
                void Stage(string next) {
                    long now=Environment.TickCount64;timings.Add($"{stage}={now-stageAt}ms");
                    stage=next;stageAt=now;Interlocked.Exchange(ref _usbConnectionStageAt,now);_usbConnectionAttempt=next;
                }
                Interlocked.Exchange(ref _usbConnectionStageAt,began);_usbConnectionAttempt=stage;
                try {
                    // SetupAPI enumeration must not monopolize the serial gate
                    // while firmware fragments or interactive RPCs are flowing.
                    var candidates=await Task.Run(UsbDevices,token);
                    Stage("gate");
                    await _usbGate.WaitAsync(token);gateHeld=true;
                    Stage("discover_identity");
                    var device=await Tab5UsbRecovery.FindAsync(pairing,candidates,async(candidate,ct)=>{
                        try{return await ReadIdentityAsync(GetOrOpenUsbPort(candidate.Port),ct);}finally{CloseUsbPort();}
                    },token);
                    if(device is null) { _usbStatus="未连接"; Volatile.Write(ref _reservedPort,null); CloseUsbPort(); }
                    else {
                        Volatile.Write(ref _reservedPort,device.Port);
                        Stage("open");
                        var port=GetOrOpenUsbPort(device.Port);
                        Stage("identity");
                        if(connecting||_usbRpcVersion==0) {
                            if(await ReadIdentityAsync(port,token,hello=>{
                                ReadHostBinding(hello);
                                _usbPacked=Tab5UsbStatus.SupportsPacked(hello,pairing.DeviceId);
                                _usbStatusMaximum=Tab5StatusCapacity.FromUsbHello(hello,pairing.DeviceId);
                                _usbDelta=Tab5UsbState.SupportsDelta(hello,pairing.DeviceId);
                            })!=pairing.DeviceId)throw new IOException("USB 设备身份不匹配");
                        }
                        if(!device.Identity.Equals(pairing.UsbIdentity,StringComparison.OrdinalIgnoreCase)){_reviewedAntigravity.RevokeAll();_store.Pair(pairing.DeviceId,device.Identity);}
                        Stage("host");
                        // Accepted status renews USB ownership. If the device has
                        // already expired it, recover from its explicit reply.
                        await ClaimUsbHostAsync(port,pairing,token);
                        if(!_usbHostBinding&&_host is not null) Send(port,new {version=1,type="tab5_host",host=_host,port=_port});
                        // Poll the immutable publication under the serial gate.
                        // A slow catalog or music refresh must leave USB RPC free.
                        var status=FreshPublication();
                        if(status is not null) {
                            byte[] frame=status.ForMaximum(_usbStatusMaximum,BackgroundAssetTransferPaused);
                            bool refreshHost=Tab5HostBinding.NeedsFullStatus(_usbHostBinding,Environment.TickCount64,_usbHostFullStatusAt);
                            byte[] wire=_usbState.Wire(frame,_usbPacked,_usbDelta&&!refreshHost,_usbStatusMaximum);
                            using var sent=JsonDocument.Parse(frame);
                            long statusSequence=sent.RootElement.GetProperty("sequence").GetInt64();
                            long statusStarted=Environment.TickCount64;
                            var stopProbe=CaptureOtaStopProbe(statusSequence.ToString(System.Globalization.CultureInfo.InvariantCulture),statusStarted,statusSequence);
                            var result=await Tab5UsbStatus.SendAsync(frame,wire,
                                bytes=>{
                                    if(!PublicationCurrent(status)){_usbState.Reset();throw new IOException("TAB5 status consent changed before USB write");}
                                    Tab5UsbShortPacket.Line(port,Tab5Protocol.Prefix+Encoding.UTF8.GetString(bytes));
                                },
                                ()=>ReadReplyAsync(port,"tab5_ack",token),next=>{
                                    if(next=="status_recovery_write")Interlocked.Increment(ref _usbStatusRecoveryAttempts);
                                    Stage(next);
                                });
                            using var ack=result.Ack;
                            if(ack.RootElement.GetProperty("deviceId").GetString()!=pairing.DeviceId ||
                                ack.RootElement.GetProperty("sequence").GetInt64()!=sent.RootElement.GetProperty("sequence").GetInt64()) throw new IOException("TAB5 数据确认不匹配。");
                            ObserveOtaRebootUsb(ack.RootElement,statusSequence,statusStarted,Environment.TickCount64);
                            if(PublicationCurrent(status))_usbState.Confirm(frame,result.Retried?frame:wire);else _usbState.Reset();
                            if(refreshHost||result.Retried)_usbHostFullStatusAt=statusStarted;
                            if(result.Retried)Interlocked.Increment(ref _usbStatusRecoverySucceeded);
                            _usbPacked=ack.RootElement.TryGetProperty("usbPacked",out var packed)&&packed.TryGetInt32(out int pv)&&pv==1;
                            _usbRpcVersion=ack.RootElement.TryGetProperty("rpcVersion",out var rpcVersion)&&rpcVersion.TryGetInt32(out var rv)?rv:0;
                            _usbRpcBinary=ack.RootElement.TryGetProperty("rpcUsbBinary",out var binary)&&binary.TryGetInt32(out int bv)&&bv==1;
                            _usbRpcChunk=Tab5UsbBinary.Chunk(ack.RootElement,_usbRpcBinary);
                            _usbRxBatch=_usbRpcBinary&&Tab5UsbShortPacket.SupportsBatch(ack.RootElement);
                            _usbRpcWait=_usbRpcBinary?Tab5UsbShortPacket.ReadyWait(ack.RootElement):0;
                            _usbTelemetryVersion=ack.RootElement.TryGetProperty("telemetryVersion",out var telemetryVersion)&&telemetryVersion.TryGetInt32(out var tv)?tv:0;
                            _usbOnComputerControlPage=ack.RootElement.TryGetProperty("uiPage",out var page)&&
                                page.ValueKind==JsonValueKind.Number&&page.TryGetInt32(out int pageId)&&pageId==UsbComputerControlPage;
                            long updateAt=Environment.TickCount64;
                            string? updateVersion=ack.RootElement.TryGetProperty("firmware",out var updateField)&&updateField.ValueKind==JsonValueKind.String?updateField.GetString():null;
                            bool galleryIdle=ack.RootElement.TryGetProperty("galleryDiag",out var galleryDiag)&&
                                galleryDiag.ValueKind==JsonValueKind.String&&galleryDiag.GetString()!.Split(',',3) is [_, "0", _];
                            _usbUpdateReport=new(pairing,updateVersion,updateAt,
                                page.ValueKind==JsonValueKind.Number&&page.TryGetInt32(out int reportedPage)?reportedPage:-1,galleryIdle,
                                ack.RootElement.TryGetProperty("usbHostAuthenticated",out var auth)&&auth.ValueKind==JsonValueKind.True&&
                                ack.RootElement.TryGetProperty("currentHostId",out var currentHost)&&currentHost.ValueKind==JsonValueKind.String&&
                                currentHost.GetString()==Tab5HostBinding.Id(pairing));
                            ObserveReviewedMailbox("USB",_usbUpdateReport.OwnerConfirmed&&_usbHostClaimed?pairing:null);
                            _usbStatus="已连接 · "+device.Port;Interlocked.Exchange(ref _usbAckAt,updateAt);
                            _usbDataActive=ack.RootElement.TryGetProperty("active",out var activeLink)&&activeLink.ValueKind==JsonValueKind.String?activeLink.GetString()??"":"";
                            Stage("connected");
                            if(connecting||_usbConnectionDiagnostic=="尚无连接采样"||Environment.TickCount64-began>=1000)
                                _usbConnectionDiagnostic=$"{DateTimeOffset.Now:HH:mm:ss.fff} total={Environment.TickCount64-began}ms; "+string.Join("; ",timings);
                            if(ack.RootElement.TryGetProperty("firmware",out var installedVersion)&&installedVersion.ValueKind==JsonValueKind.String) {
                                _usbStatusMaximum=Tab5StatusCapacity.ForFirmware(installedVersion.GetString());
                                ObserveFirmware(pairing.DeviceId,installedVersion.GetString()!,republishOnCapacityChange:false);
                            }
                            string? reportedAssets=ack.RootElement.TryGetProperty("assetIds",out var idsValue)&&idsValue.ValueKind==JsonValueKind.String?idsValue.GetString():null;
                            _assets.Acknowledge(reportedAssets);
                            if(ack.RootElement.TryGetProperty("uptimeMs",out var uptimeValue)&&uptimeValue.TryGetInt64(out long uptime)&&
                               ack.RootElement.TryGetProperty("resetReason",out var resetValue)&&resetValue.TryGetInt32(out int reset)&&_crashes.Observe(uptime,reset)) {
                                Stage("crash_trace");
                                Send(port,new{version=1,type="tab5_crash_status"});
                                using var crash=await ReadReplyAsync(port,"tab5_crash_diagnostic",token);
                                _crashes.Record(ack.RootElement.TryGetProperty("firmware",out var crashVersion)?crashVersion.GetString()??"":"",crash.RootElement);
                            }
                            bool hasResource=sent.RootElement.GetProperty("data").GetProperty("resource").ValueKind==JsonValueKind.Object;
                            _wifiReportedConnected=ack.RootElement.TryGetProperty("wifiConnected",out var wifiValue)&&wifiValue.ValueKind==JsonValueKind.True;
                            Interlocked.Exchange(ref _wifiReportAt,Environment.TickCount64);
                            UIAutomation.Observe(ack.RootElement,Tab5HostBinding.Id(pairing));
                            RecordRuntimeHealth(ack.RootElement,"USB",frame.Length,hasResource);
                            ObserveOtaStopped(ack.RootElement,stopProbe,usb:true);
                            if(ack.RootElement.TryGetProperty("wifiIsolation",out _))_wifiIsolationDiagnostic=NumericProbeDiagnostic(ack.RootElement,"wifiIsolation",7);
                            // Bound each USB burst to preserve regular status heartbeats.
                            if(!_usbOnComputerControlPage&&!BackgroundAssetTransferPaused&&ack.RootElement.TryGetProperty("assetsReady",out var readyValue)&&readyValue.TryGetInt32(out var ready)) {
                                // USB, HTTP and BLE consume the same randomized resource budget.
                                foreach(var resource in _assets.NextBatch(1)) {
                                    if(!BackgroundAssetTransferPaused) {
                                        Stage("resource");
                                        Send(port,new {version=1,type="tab5_resource",deviceId=pairing.DeviceId,resource});
                                        using var resourceAck=await ReadReplyAsync(port,"tab5_resource_ack",token);
                                        if(resourceAck.RootElement.GetProperty("deviceId").GetString()!=pairing.DeviceId)throw new IOException("TAB5 资源确认不匹配");
                                        if(resourceAck.RootElement.TryGetProperty("assetIds",out var received)&&received.ValueKind==JsonValueKind.String)_assets.Acknowledge(received.GetString());
                                        _usbResourceChunks++;
                                    }
                                }
                                pendingResources=!BackgroundAssetTransferPaused&&_assets.HasPending;
                            }
                        }
                    }
                } catch(Exception ex) when(Tab5UsbRecovery.IsDisconnect(ex,token)) {
                     if(gateHeld&&await TryRecoverUsbHostAsync(ex,pairing,token))continue;
                    _usbConnectionDiagnostic=$"{DateTimeOffset.Now:HH:mm:ss.fff} failed={stage}; {ex.GetType().Name}; total={Environment.TickCount64-began}ms; stageMs={Environment.TickCount64-stageAt}; "+string.Join("; ",timings);
                    RecordUsbFailure(stage,ex);if(gateHeld)CloseUsbPort();_usbStatus="等待连接（"+ex.GetType().Name+"）";
                }
                finally { _usbConnectionAttempt="";if(gateHeld)_usbGate.Release(); }
            }
            await Task.Delay(pendingResources?40:FreshPublication()?.MusicActive==true?500:2000,token);
        }
    }
    internal Task RunBleAsync(CancellationToken token) => new Tab5BleClient(_store,maximum=>Volatile.Read(ref _otaTransfers)>0?null:CurrentFrameForMaximum(maximum),s=>{_bleStatus=s;if(s is "已连接 · 数据已确认" or "已连接 · USB 优先待命")Interlocked.Exchange(ref _bleAckAt,Environment.TickCount64);else{_bleUpdateReport=null;ObserveReviewedMailbox("BLE",null);Interlocked.Exchange(ref _bleAckAt,0);}},_assets.Acknowledge,s=>{_bleDiagnostic=s;if(s.StartsWith("FAILED "))_bleLastFailure=DateTimeOffset.Now.ToString("HH:mm:ss")+" "+s;},
        (nonce,proof,packet,ct)=>VoiceAsync(_store.Current?.DeviceId??"",nonce,proof,packet,ct,compact:true,transport:"BLE"),
        (nonce,proof,packet,ct)=>RpcAsync(_store.Current?.DeviceId??"",nonce,proof,packet,ct,transport:"BLE",reviewedDelivery:Tab5BleVoice.BindDelivery),
        (capability,interactive,maximum)=>Volatile.Read(ref _otaTransfers)>0?null:TelemetryFrame(2,capability>0,capability>=2,interactive,capability>=3,maximum),
        s=>_bleRpcDiagnostic=DateTimeOffset.Now.ToString("HH:mm:ss")+" "+s,()=>ResetTelemetryChannel(2),()=>ImageUploadActive||BleGalleryTransferActive,s=>_bleVoiceDiagnostic=DateTimeOffset.Now.ToString("HH:mm:ss")+" "+s,seq=>AcknowledgeTelemetry(2,seq),version=>ObserveFirmware(_store.Current?.DeviceId??"",version),probeTrace:_bleProbeTrace,nativeLimit:()=>_bleQueueComparison.NativeLimit,bulkWriteLimit:()=>_bleQueueComparison.WriteWindow,bulkWriteSupported:n=>Volatile.Write(ref _bleWriteWindowSupported,n),standby:()=>Tab5BleClient.UsbOwnsActiveState(Environment.TickCount64,Interlocked.Read(ref _usbAckAt),_usbDataActive),queueComparisonActive:()=>_bleQueueComparison.Active,updateFirmwareObserved:(pair,version)=>{_bleUpdateReport=new(pair,version,Environment.TickCount64);ObserveReviewedMailbox("BLE",pair);},statusConsentGeneration:StatusConsentGeneration).RunAsync(token);
    private static SerialPort Open(string name) {
        var port=new SerialPort(name,460800) {NewLine="\n",ReadTimeout=500,WriteTimeout=2500,DtrEnable=true,RtsEnable=false,Encoding=Encoding.UTF8};
        // Separate short transfer drains any old bulk DMA completion after
        // DTR close before discovery; this is an ignored empty legacy line.
        try {port.Open();port.Write("\n");return port;} catch {DisposeUsbPort(port);throw;}
    }
    private static void Send(SerialPort port,object frame)=>Tab5UsbShortPacket.Line(port,Tab5Protocol.Prefix+JsonSerializer.Serialize(frame,JsonDefaults.Options));
    private async Task<string> ReadIdentityAsync(SerialPort port,CancellationToken token,Action<JsonElement>? observe=null) {
        port.DiscardInBuffer(); Send(port,new {version=1,type="tab5_ping"});
        // HID callers may synchronously hold the STA and the USB gate.
        using var reply=await ReadReplyAsync(port,"tab5_hello",token).ConfigureAwait(false);
        var root=reply.RootElement;
        var id=root.TryGetProperty("deviceId",out var d)&&d.ValueKind==JsonValueKind.String?d.GetString():null;
        if(!Tab5Protocol.ValidId(id) || !root.TryGetProperty("version",out var v)||!v.TryGetInt32(out var version)||version!=1) throw new IOException("不兼容的 TAB5 固件。");
        ReadHostBinding(root);observe?.Invoke(root);
        return id!;
    }
    private static async Task RequireAckAsync(SerialPort port,string type,CancellationToken token) { using var reply=await ReadReplyAsync(port,type,token); }
    private static Task<JsonDocument> ReadReplyAsync(SerialPort port,string type,CancellationToken token)=>Tab5UsbText.ReadAsync(port,type,token);
    internal async Task<(int Status,byte[]? Packet)> VoiceAsync(string id,string nonce,string proof,byte[] packet,CancellationToken token,bool compact=false,string transport="Wi-Fi")
    {
        lock(_lifecycle){if(_stopping)return(503,null);Interlocked.Increment(ref _voiceRequests);}
        try {
        long started=System.Diagnostics.Stopwatch.GetTimestamp();
        var pair=_store.Current;
        if(pair is null||pair.DeviceId!=id){_voiceAuthStatus="设备配对不匹配";return(401,null);}
        if(!Tab5Protocol.ValidNonce(nonce)||packet.Length is <28 or >16384){_voiceAuthStatus="请求格式无效";return(401,null);}
        var key=Convert.FromBase64String(pair.Key);
        var digest=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(packet)).ToLowerInvariant();
        if(!Tab5Protocol.Verify(key,$"POST|/tab5/v1/voice|{id}|{nonce}|{digest}",proof)){_voiceAuthStatus="签名不匹配";return(401,null);}
        byte[] clear;
        try{clear=Tab5Protocol.Decrypt(key,nonce,packet);}catch(System.Security.Cryptography.CryptographicException){_voiceAuthStatus="解密失败";return(401,null);}
        _voiceAuthStatus="已通过";
        object result;
        try {
            using var doc=JsonDocument.Parse(clear);var root=doc.RootElement;
            if(root.ValueKind!=JsonValueKind.Object||!root.TryGetProperty("session",out var session)||session.ValueKind!=JsonValueKind.String||session.GetString()!=_session||
                !root.TryGetProperty("issuedAt",out var at)||!at.TryGetInt64(out var issued)||Math.Abs((double)issued-DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())>15000)
                throw new ArgumentException("电脑状态已变化，请等待重新连接");
            lock(_voiceNonces) {
                long now=Environment.TickCount64;
                foreach(var expired in _voiceNonces.Where(p=>now-p.Value>35000).Select(p=>p.Key).ToArray())_voiceNonces.Remove(expired);
                if(_voiceNonces.ContainsKey(nonce))throw new ArgumentException("重复语音请求已拒绝");
                if(_voiceNonces.Count>=1024)throw new ArgumentException("语音请求过快");
                _voiceNonces[nonce]=now;
            }
            string voiceDevice=Tab5CodexDeliveryReceipt.Digest(id+":"+pair.Key);
            long bindingStarted=Environment.TickCount64;
            string? voiceTarget=Text(root,"client")!="claude"&&Text(root,"op")=="start"&&_voice is Tab5VoiceHost {Busy:false}?QuickConsole.PrepareVoice(Text(root,"taskId")):null;
            if(Text(root,"op")=="start")Tab5VoiceTiming.Log("request-target-binding",bindingStarted);
            bool wait=transport is "USB" or "BLE";
            var voicePort=transport=="USB"&&Text(root,"op")=="start"?_usbPort:null;
            bool UsbToggle(Func<bool> current)=>Bound()&&TryVoiceHidToggle("LeftAltSpace",()=>Bound()&&current());
            bool Bound()=>!Volatile.Read(ref _stopping)&&ReferenceEquals(_store.Current,pair)&&
                (voicePort==null||ReferenceEquals(voicePort,_usbPort)&&voicePort.IsOpen);
            // Only a fresh signed USB start for this Claude conversation can request help.
            Func<string,nint,Action,Tab5VoiceUsbFocus?>? claudeFocus=null;
            if(voicePort!=null&&Text(root,"client")=="claude"&&Text(root,"usbFocus")=="f24-v1"&&
                Text(root,"source")!="tab5"&&ActivitySourceEnabled){
                string task=Text(root,"taskId");
                var registration=_claudeReviewBindings.GetOrCreateValue(pair);
                claudeFocus=(port,window,notice)=>Bound()&&ActivitySourceEnabled&&ClaudeWorkspace.VoiceSession(task) is {} target
                    ?ClaudeSendReview.OpenVoice(ClaudeWorkspace,registration,id,target,port,window,notice,
                        ()=>Bound()&&ActivitySourceEnabled&&ClaudeWorkspace.VoiceSession(task)==target)
                    :Tab5VoiceUsbFocus.Open(port);
            }
            result=_voice is Tab5VoiceHost host
                ?await host.HandleBoundAsync(root,token,wait,pair,Bound,transport,
                    Text(root,"usbFocus")=="f24-v1"?voicePort?.PortName:null,voicePort==null?null:UsbToggle,claudeFocus)
                :_voice is null?throw new InvalidOperationException("电脑语音服务未就绪"):await _voice.HandleAsync(root,token,wait);
            if(result is Tab5VoiceReply observed) {
                _voiceTransportPriority.Observe(Text(root,"op"),observed,transport,nonce);
                if(Text(root,"client")!="claude")QuickConsole.ObserveVoice(voiceDevice,observed,voiceTarget);
                // This authenticated start already succeeded. Prepare only the
                // read-only transport off-thread; never delay audio or reuse evidence.
                if(Text(root,"op")=="start"&&observed.State=="recording"&&Guid.TryParse(observed.TaskId,out _))
                    _codexTasks.PrepareReceiptTransport();
            }
            {
                string op=root.TryGetProperty("op",out var opValue)&&opValue.ValueKind==JsonValueKind.String?opValue.GetString()??"?":"?";
                int seq=root.TryGetProperty("seq",out var seqValue)&&seqValue.TryGetInt32(out var number)?number:-1;
                double elapsed=System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                if(op!="audio"||seq%10==0||elapsed>180) {
                    var voiceReply=result as Tab5VoiceReply;
                    string safeOp=op is "start" or "stop" or "cancel" or "status" or "audio" or "poll"?op:"other";
                    Tab5LocalDiagnostics.Write($"HOST op={safeOp} seq={seq} ms={elapsed:F0} state={voiceReply?.State} textBytes={Encoding.UTF8.GetByteCount(voiceReply?.Text??"")}");
                }
            }
        }catch(Exception ex) when(ex is ArgumentException or JsonException or InvalidOperationException or NAudio.MmException or System.Runtime.InteropServices.COMException) {
            result=new {state="error",message=ex is JsonException?"语音请求格式错误":ex is ArgumentException or InvalidOperationException?ex.Message:"音频设备不可用，请检查电脑",text=""};
        }
        // BLE audio acknowledgements must not resend an ever-growing transcript
        // five times/second. Full draft remains available once recognition starts.
        if(compact&&result is Tab5VoiceReply {State:"recording" or "draining"} current)result=current with {Text=""};
        return(200,Tab5Protocol.Encrypt(key,nonce,JsonSerializer.SerializeToUtf8Bytes(result,JsonDefaults.Options)));
        }finally{Interlocked.Decrement(ref _voiceRequests);}
    }
    public void Dispose() {
        lock(_lifecycle){_stopping=true;RevokeReviewedAndRequests();_lifetime.Cancel();}
        ClaudeReplies.Invalidate();
        ClaudeWorkspace.Dispose();
        UIAutomation.Cancel();ScreenPreview.Stop();_voice?.Dispose();_codexTasks.Dispose();_wifiUnlock?.Dispose();
        if(_usbGate.Wait(1500))try{CloseUsbPort();}finally{_usbGate.Release();}
    }
}

internal sealed class Tab5IdentityConflictException(string candidateId) : InvalidOperationException("此设备与保留的 TAB5 配对资料不同，尚未替换配对。") {internal string CandidateId {get;}=candidateId;}
