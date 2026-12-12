using System.IO.Ports;
using System.Security.Cryptography;
using System.Text.Json;

namespace AIBotBridge;

internal sealed class SerialPublisher : IUsbFallbackDevice
{
    private const string Prefix = "@AIBOT ";
    private readonly object _portSync = new();
    private volatile string? _portName;
    private volatile string? _deviceHost;
    private volatile string? _usbFirmwareVersion;
    private volatile string? _lanFirmwareVersion;
    internal string? UsbFirmwareVersion => _usbFirmwareVersion;
    internal string? LanFirmwareVersion => _lanFirmwareVersion;
    internal void ObserveLanFirmware(string? value) => _lanFirmwareVersion = EspFirmwareVersion.Read(value);
    private volatile string? _configuredLanHost;
    private volatile int _configuredLanPort;
    private SerialPort? _activePort;
    private EspFlashUsbHandshake? _flashHandshake;
    // Read-only receipt for the local flasher. Publication below follows a
    // successful normal USB pong and registration/identity validation, never
    // a COM scan, an outgoing heartbeat, or a lease acknowledgement.
    internal EspFlashUsbHandshake? ObserveFlashHandshake() =>
        _flashPaused ? null : Volatile.Read(ref _flashHandshake);
    private readonly Action<string>? _writeOverride;
    private readonly EspUsbResourceCache _resourceCache=new();
    private readonly EspUsbDiagnostics _diagnostics=new();
    internal object Diagnostics=>_diagnostics.Snapshot(UsbDataEnabled,UsbDataActive,_usbFirmwareVersion);
    private LanPairing? _pairing;
    private string? _preferredPort;
    internal string? ExpectedUsbIdentity {get;set;}
    internal string? ExpectedEspDeviceId {get;set;}
    internal Func<string?,FlashUsbDevice,string?,bool>? AcceptUsbIdentity {get;set;}
    internal string ConnectionStatus {get;private set;}="等待 USB 设备";
    internal string? LastConnectionError {get;private set;}
    internal void ReloadPort()=>_preferredPort=NormalizePort(BridgeSettings.Load().Get("serial_port"));
    private long _pauseUntil;
    private readonly SemaphoreSlim _connectionGate = new(1, 1);
    private volatile bool _flashPaused;
    private volatile bool _usbDataEnabled=true;
    private long _lastStatusWrittenAt;
    internal long LastDataWrittenAt=>Interlocked.Read(ref _lastStatusWrittenAt);
    internal bool UsbDataEnabled {
        get=>_usbDataEnabled;
        set {lock(_portSync){if(_usbDataEnabled!=value)_resourceCache.Clear();_usbDataEnabled=value;if(!value)Interlocked.Exchange(ref _lastStatusWrittenAt,0);}}
    }
    internal bool UsbDataActive=>UsbDataEnabled&&PortName is not null&&Interlocked.Read(ref _lastStatusWrittenAt)>0&&Environment.TickCount64-Interlocked.Read(ref _lastStatusWrittenAt)<8000;
    internal bool FlashBusy=>_flashPaused;
    internal Func<string?>? ReservedPort { get; set; }

    // The gate covers probing as well as an established connection. A ready
    // acknowledgement means the serial handle has actually been disposed.
    internal async Task PauseForFlashAsync(CancellationToken token)
    {
        _flashPaused = true;
        try { await _connectionGate.WaitAsync(token); }
        catch { _flashPaused = false; throw; }
    }

    internal void ResumeAfterFlash()
    {
        _flashPaused = false;
        _connectionGate.Release();
    }
    private Func<StatusSnapshot>? _captureStatus;
    private readonly DisplayCommandQueue _displayCommands;

    internal bool TransmissionPaused { get { lock (_portSync) return IsPaused; } }
    private bool IsPaused => _flashPaused || Environment.TickCount64 < _pauseUntil;

    public void PauseTransmission()
    {
        lock (_portSync)
        {
            if (_activePort?.IsOpen != true) throw new IOException("USB 未连接。");
            _pauseUntil = Environment.TickCount64 + 30_000;
            _resourceCache.Clear();
        }
    }

    public void ResumeTransmission() { lock (_portSync) {_pauseUntil=0;_resourceCache.Clear();} }

    private DeviceLanguageObservation? _deviceLanguage,_lanLanguage;
    internal string? DisplayLanguage => (_portName is not null?Volatile.Read(ref _deviceLanguage):Volatile.Read(ref _lanLanguage))?.Language;
    internal void ObserveDisplayLanguage(UsbDeviceInfo? info) {
        var value=info is null?null:DeviceDisplayLanguage.Observe(info);
        if(_portName is not null)Volatile.Write(ref _deviceLanguage,value);else Volatile.Write(ref _lanLanguage,value);
    }
    internal void ObserveLanLanguage(string? id,string? language) {
        bool identity=ExpectedEspDeviceId is null||EspUsbRecovery.Matches(ExpectedEspDeviceId,id);
        Volatile.Write(ref _lanLanguage,identity&&EspUsbRecovery.ValidId(id)&&DeviceDisplayLanguage.Supported(language)?new(id!,language!):null);
    }
    public UsbDeviceInfo ReadDeviceInfo() {
        var info=UsbDeviceProtocol.ReadInfo(RequestDevice("device_info_request","device_info"));
        ObserveDisplayLanguage(info);return info;
    }
    private DeviceLanguageClient LanguageClient()=>new(this,BridgeSettings.Load().Get("device_host"),CurrentPairing?.Token);
    internal Task<UsbDeviceInfo> ReadDisplayInfoAsync()=>LanguageClient().ReadAsync();
    internal Task<UsbDeviceInfo> SetDisplayLanguageAsync(string value)=>LanguageClient().SetAsync(value);
    internal Task<UsbDeviceInfo> SetUsbDisplayLanguageAsync(string language) => Task.Run(()=> {
        // Serialize the complete transaction against port replacement and resource traffic.
        lock(_portSync) {
            return DeviceDisplayLanguage.ChangeAsync(language,()=>Task.FromResult(ReadDeviceInfo()),value=> {
                var reply=RequestDevice("display_language","display_language_ack",language:value);
                bool ok=reply.TryGetProperty("ok",out var accepted)&&accepted.ValueKind==JsonValueKind.True&&
                    reply.TryGetProperty("display_language",out var actual)&&actual.GetString()==value;
                return Task.FromResult(ok);
            },ObserveDisplayLanguage).GetAwaiter().GetResult();
        }
    });

    internal void ResetDeviceWiFi()
    {
        var reply = RequestDevice("reset_wifi", "reset_wifi_ack", confirm: true);
        if (!reply.GetProperty("ok").GetBoolean()) throw new IOException("设备拒绝重置。");
    }

    private JsonElement RequestDevice(string type, string replyType, bool confirm = false,string? language=null)
    {
        bool observe=type=="device_info_request",success=false,timedOut=false;long queued=Environment.TickCount64;
        if(observe)_diagnostics.InfoQueued();
        try {
        lock (_portSync)
        {
            if(observe)_diagnostics.InfoStarted(Environment.TickCount64-queued);
            if (_flashPaused || _activePort?.IsOpen != true || (IsPaused && type != "device_info_request"))
                throw new IOException("USB 未连接或正在回退测试。");
            uint requestId;
            do { requestId = BitConverter.ToUInt32(RandomNumberGenerator.GetBytes(4)); } while (requestId == 0);
            _activePort.WriteLine(Prefix + JsonSerializer.Serialize(new
                { version = 1, type, request_id = requestId, confirm, language }));
            var deadline = Environment.TickCount64 + 3000;
            while (Environment.TickCount64 < deadline)
            {
                var reply = UsbDeviceProtocol.ParseReply(ReadLine(_activePort), replyType, requestId,out var rejection);
                if(observe)_diagnostics.InfoReplyRejected(rejection);
                if (reply is not null) {success=true;_diagnostics.ReplyConfirmed();return reply.Value;}
            }
            throw new TimeoutException("设备未确认请求；请检查固件版本。重置请求不会自动重试。");
        }
        } catch(TimeoutException){timedOut=true;throw;}
        finally {if(observe)_diagnostics.InfoFinished(success,timedOut,Environment.TickCount64-queued);}
    }

    internal SerialPublisher(LanPairing? pairing, string? preferredPort = null, Action<string>? writeOverride = null)
    {
        _pairing = pairing;
        _preferredPort = NormalizePort(preferredPort);
        _writeOverride = writeOverride;
        _displayCommands = new DisplayCommandQueue(_portSync, mode =>
        {
            if (TrySend(new { version = 1, type = "display", mode })) DisplayModeWritten?.Invoke(mode);
        });
    }

    internal string? PortName => _portName;
    internal string? DeviceHost => _deviceHost;
    internal string? ConfiguredLanHost => _configuredLanHost;
    internal int ConfiguredLanPort => _configuredLanPort;
    internal LanPairing? CurrentPairing => Volatile.Read(ref _pairing);
    internal void SetPairing(LanPairing? pairing) {
        Volatile.Write(ref _pairing, pairing);
        if(pairing is null)_lanFirmwareVersion=null;
    }

    internal async Task RunMetricsAsync(Func<SystemMetricsSnapshot?> capture, CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(250));
        DateTimeOffset? sentAt = null;
        while (await timer.WaitForNextTickAsync(cancellationToken))
        {
            lock (_portSync)
            {
                // A resource transfer may hold the port for seconds. Sample after
                // acquiring it so this frame cannot replace newer heartbeat data.
                if ((_activePort?.IsOpen != true && _writeOverride is null) || IsPaused || !UsbDataEnabled) continue;
                var metrics = capture();
                if (metrics is null || metrics.UpdatedAt == sentAt) continue;
                if (TrySend(new { version = 1, type = "metrics", data = metrics })) sentAt = metrics.UpdatedAt;
            }
        }
    }

    internal bool SendDisplayMode(string mode)
    {
        if (!DisplayModes.IsValid(mode) || _portName is null || IsPaused) return false;
        _displayCommands.Enqueue(mode);
        return true; // Accepted for delivery; policy heartbeats also carry the selection.
    }

    internal bool SendBrightness(int level) {
        level=Math.Clamp(level,0,100);
        bool sent=TrySend(new {version=1,type="brightness",level});
        // User requests have no device ACK in protocol v1. Keep their delivery,
        // and count duplicates instead of assuming a write was applied.
        _diagnostics.Brightness(level,sent);return sent;
    }

    internal string? LastResourceFailure { get; private set; }
    internal event Action<string>? DisplayModeWritten;

    internal bool SendResource(BinaryResourceKind kind, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if(data.Length is <1 or >1024*1024)throw new ArgumentOutOfRangeException(nameof(data));
        lock (_portSync)
        {
            LastResourceFailure = null;
            if (_activePort?.IsOpen != true || IsPaused || !UsbDataEnabled) { LastResourceFailure = "port closed, paused or Wi-Fi selected"; return false; }
            string fingerprint=EspUsbResourceCache.Fingerprint(data);
            if(_resourceCache.Contains(kind,fingerprint)){_diagnostics.ResourceSkipped();return true;}
            var transferId=BitConverter.ToUInt32(RandomNumberGenerator.GetBytes(sizeof(uint)));
            var chunks=BinaryResourceProtocol.CreateChunks(kind,data,transferId);
            long started=Environment.TickCount64;bool success=false;
            // A lost final ACK can leave the new file installed. After any new
            // attempt the former content is no longer positively confirmed.
            _resourceCache.Forget(kind);
            _diagnostics.ResourceStarted(kind,data.Length);
            try {
            var nextHeartbeat = Environment.TickCount64;
            foreach (var chunk in chunks)
            {
                if (_flashPaused) return false;
                _displayCommands.Drain();
                // APET and Chinese resources can span several seconds. Preserve
                // status freshness between acknowledged binary chunks.
                if (_captureStatus is not null && Environment.TickCount64 >= nextHeartbeat)
                {
                    _activePort.WriteLine(Prefix + DeviceStatusFrame.Create(_captureStatus()).ToJsonString(JsonDefaults.Options));
                    Interlocked.Exchange(ref _lastStatusWrittenAt,Environment.TickCount64);
                    _diagnostics.StatusWritten();
                    nextHeartbeat = Environment.TickCount64 + 2000;
                }
                var acknowledged = false;
                for (var attempt = 0; attempt < 3 && !acknowledged; attempt++)
                {
                    if (_flashPaused) return false;
                    _displayCommands.Drain();
                    _activePort.Write(chunk.WireBytes, 0, chunk.WireBytes.Length);
                    _diagnostics.ChunkWritten(chunk.WireBytes.Length,attempt>0);
                    acknowledged = WaitForResourceAck(_activePort, chunk.TransferId, chunk.Sequence);
                    _displayCommands.Drain();
                }
                if (!acknowledged) { LastResourceFailure = $"kind={kind} sequence={chunk.Sequence} bytes={data.Length}: no positive ACK after 3 attempts"; return false; }
            }
            _resourceCache.Confirm(kind,fingerprint);success=true;return true;
            } finally {_diagnostics.ResourceFinished(kind,data.Length,success,Environment.TickCount64-started);}
        }
    }

    internal void NotifyHostGoingAway()
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            TrySend(new { version = 1, type = "host_going_away" });
            if (attempt < 2) Thread.Sleep(25);
        }
    }

    internal async Task RunAsync(Func<StatusSnapshot> snapshot,
        Func<IReadOnlyList<ResourcePayload>> resources, CancellationToken cancellationToken)
    {
        _captureStatus = snapshot;
        while (!cancellationToken.IsCancellationRequested)
        {
            IReadOnlyList<FlashUsbDevice> usbDevices;
            try{usbDevices=FlashDeviceDiscovery.Read();}
            catch(Exception ex) when(ex is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException){ConnectionStatus="USB 检测失败："+ex.GetType().Name;await Task.Delay(3000,cancellationToken);continue;}
            var tabPorts=usbDevices.Where(d=>d.Identity.Contains("VID_303A",StringComparison.OrdinalIgnoreCase)).Select(d=>d.Port).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var candidates=BoundPorts(ExpectedUsbIdentity,usbDevices,CandidatePorts);
            IReadOnlyList<FlashUsbDevice> recovery=AcceptUsbIdentity is not null?EspUsbRecovery.Candidates(ExpectedUsbIdentity,ExpectedEspDeviceId,usbDevices,ReservedPort?.Invoke()):[];
            if(recovery.Count>0)candidates=candidates.Concat(recovery.Select(d=>d.Port)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if(candidates.Count==0)ConnectionStatus="未找到已绑定的 USB 设备";
            foreach (var candidate in candidates)
            {
                var recoveryDevice=recovery.SingleOrDefault(d=>d.Port==candidate);bool recovering=recoveryDevice is not null;
                if(!recovering&&ExpectedUsbIdentity is {} expected&&!usbDevices.Any(d=>d.Port.Equals(candidate,StringComparison.OrdinalIgnoreCase)&&d.Identity==expected))continue;
                if (tabPorts.Contains(candidate)||string.Equals(candidate, ReservedPort?.Invoke(), StringComparison.OrdinalIgnoreCase)) continue;
                if (cancellationToken.IsCancellationRequested)
                    break;

                if (_flashPaused) break;
                await _connectionGate.WaitAsync(cancellationToken);
                using var port = CreatePort(candidate);
                try
                {
                    if (_flashPaused) continue;
                    if (tabPorts.Contains(candidate)||string.Equals(candidate, ReservedPort?.Invoke(), StringComparison.OrdinalIgnoreCase)) continue;
                    ConnectionStatus="正在连接 "+candidate;_diagnostics.Attempt();port.Open();
                    await Task.Delay(1200, cancellationToken);
                    if (_flashPaused) continue;
                    port.DiscardInBuffer();
                    port.WriteLine(Prefix + "{\"version\":1,\"type\":\"ping\"}");

                    if (!WaitForPong(port, out var deviceHost, out var firmware, out var deviceId,out var language))
                        {ConnectionStatus=candidate+" 未回复心跳";continue;}

                    if(ExpectedEspDeviceId is not null&&!EspUsbRecovery.Matches(ExpectedEspDeviceId,deviceId)) {
                        ConnectionStatus=candidate+" · 设备身份不匹配";continue;
                    }
                    if(recovering&&!EspUsbRecovery.Matches(ExpectedEspDeviceId,deviceId))continue;
                    var connectedDevice=usbDevices.SingleOrDefault(d=>d.Port==candidate);
                    if(connectedDevice is not null&&AcceptUsbIdentity is not null&&
                        (recovering||ExpectedUsbIdentity is null||ExpectedEspDeviceId is null&&deviceId is not null)) {
                        FlashDeviceSelection.RequireSame(connectedDevice,FlashDeviceDiscovery.Read());
                        if(!AcceptUsbIdentity(ExpectedUsbIdentity,connectedDevice,deviceId)){ConnectionStatus=candidate+" · 绑定未更新";continue;}
                        ExpectedUsbIdentity=connectedDevice.Identity;ExpectedEspDeviceId=deviceId;
                    }

                    _portName = candidate;
                    ConnectionStatus="已连接 · "+candidate;
                    _deviceHost = deviceHost;
                    _usbFirmwareVersion = firmware;
                    lock (_portSync) {
                        _resourceCache.Clear();_activePort=port;Volatile.Write(ref _deviceLanguage,language);
                        Volatile.Write(ref _flashHandshake,connectedDevice is null ? null : new EspFlashUsbHandshake(connectedDevice.Identity,Environment.TickCount64));
                    }
                    _diagnostics.Connected();
                    LanPairing? sentPairing = null;
                    var nextDeviceProbeAt = DateTime.UtcNow.AddSeconds(deviceHost is null ? 5 : 30);
                    while (!cancellationToken.IsCancellationRequested && !_flashPaused && port.IsOpen)
                    {
                        if (TransmissionPaused) {
                            await Task.Delay(100, cancellationToken);
                            continue;
                        }
                        if (DateTime.UtcNow >= nextDeviceProbeAt)
                        {
                            RefreshDeviceHost(port);
                            nextDeviceProbeAt = DateTime.UtcNow.AddSeconds(_deviceHost is null ? 5 : 30);
                        }
                        var pairing = Volatile.Read(ref _pairing);
                        if (pairing is null) { sentPairing = null; _configuredLanHost = null; _configuredLanPort = 0; }
                        else if (pairing != sentPairing && TrySend(new
                        {
                            version = 1,
                            type = "lan_config",
                            data = new { host = pairing.Address.ToString(), port = pairing.Port, token = pairing.Token }
                        })) { sentPairing = pairing; _configuredLanHost = pairing.Address.ToString(); _configuredLanPort = pairing.Port; }
                        // Pairing and diagnostics remain available over USB in Wi-Fi mode,
                        // but no status, metrics or resources may refresh the USB data path.
                        foreach (var resource in UsbDataEnabled?resources():Array.Empty<ResourcePayload>())
                        {
                            if(DeviceDisplayLanguage.IncludeResource((int)resource.Kind,DisplayLanguage))SendResource(resource.Kind,resource.Data);
                        }
                        lock (_portSync)
                        {
                            // Capture after acquiring the port: an older heartbeat
                            // must not undo a mode selected while it was waiting.
                            Write(port, DeviceStatusFrame.Create(snapshot()));LastConnectionError=null;
                            _displayCommands.Drain();
                            if (port.IsOpen && port.BytesToRead > 0) _diagnostics.Received(port.ReadExisting(),drained:true);
                        }
                        await Task.Delay(2000, cancellationToken);
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex) when (
                    ex is IOException or UnauthorizedAccessException or InvalidOperationException or TimeoutException or System.ComponentModel.Win32Exception)
                {
                    // A port may disappear, be busy, or belong to a different device.
                    LastConnectionError=ex.GetType().Name+" · "+ex.Message;
                    _diagnostics.Error(ex);
                    ConnectionStatus=candidate+" · "+(ex is UnauthorizedAccessException?"端口被占用":ex is TimeoutException?"设备回复超时":ex is IOException?"连接中断":"数据发送失败");
                }
                finally
                {
                    lock (_portSync)
                        if (ReferenceEquals(_activePort, port)) {_activePort=null;_resourceCache.Clear();Volatile.Write(ref _deviceLanguage,null);Volatile.Write(ref _flashHandshake,null);}
                    _diagnostics.Disconnected();
                    _portName = null;
                    _deviceHost = null;
                    _usbFirmwareVersion = null;
                    _configuredLanHost = null;
                    _configuredLanPort = 0;
                    try { port.Dispose(); } finally { _connectionGate.Release(); }
                }
            }

            await Task.Delay(3000, cancellationToken);
        }
    }

    private bool TrySend(object frame)
    {
        lock (_portSync)
        {
            if ((_activePort?.IsOpen != true && _writeOverride is null) || IsPaused) return false;
            try
            {
                string line = Prefix + JsonSerializer.Serialize(frame, JsonDefaults.Options);
                if (_writeOverride is {} write) write(line); else _activePort!.WriteLine(line);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or TimeoutException or System.ComponentModel.Win32Exception)
            {
                return false;
            }
        }
    }

    private void Write(SerialPort port, object frame)
    {
        lock (_portSync)
            if (port.IsOpen && !IsPaused && UsbDataEnabled) {
                port.WriteLine(Prefix + JsonSerializer.Serialize(frame, JsonDefaults.Options));
                Interlocked.Exchange(ref _lastStatusWrittenAt,Environment.TickCount64);
                _diagnostics.StatusWritten();
            }
    }

    private static SerialPort CreatePort(string name) => new(name, 460800)
    {
        NewLine = "\n",
        ReadTimeout = 2400,
        WriteTimeout = 2000,
        DtrEnable = false,
        RtsEnable = false
    };

    private string ReadLine(SerialPort port)
    {
        try {
            string line=port.ReadLine().Trim();_diagnostics.Received(line);return line;
        } catch(TimeoutException) {
            int pending=-1;
            try {pending=port.BytesToRead;}catch(Exception ex) when(ex is IOException or InvalidOperationException){}
            _diagnostics.ReadTimedOut(pending);throw;
        }
    }

    private bool WaitForPong(SerialPort port, out string? deviceHost, out string? firmware)
        =>WaitForPong(port,out deviceHost,out firmware,out _);

    private bool WaitForPong(SerialPort port,out string? deviceHost,out string? firmware,out string? deviceId)
        =>WaitForPong(port,out deviceHost,out firmware,out deviceId,out _);
    private bool WaitForPong(SerialPort port, out string? deviceHost, out string? firmware,out string? deviceId,out DeviceLanguageObservation? language)
    {
        language=null;
        deviceHost = null;
        firmware = null;
        deviceId = null;
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                var line = ReadLine(port);
                if (TryParsePong(line, out deviceHost, out firmware,out deviceId))
                    {language=DeviceDisplayLanguage.FromPong(line,deviceId);_diagnostics.PingFinished(true);return true;}
            }
            catch (TimeoutException)
            {
                _diagnostics.PingFinished(false);return false;
            }
        }
        _diagnostics.PingFinished(false);return false;
    }

    private void RefreshDeviceHost(SerialPort port)
    {
        lock (_portSync)
        {
            if (!ReferenceEquals(_activePort, port) || !port.IsOpen || IsPaused) return;
            try
            {
                port.WriteLine(Prefix + "{\"version\":1,\"type\":\"ping\"}");
                if (WaitForPong(port,out var deviceHost,out var firmware,out var id,out var language)) {
                    _deviceHost = deviceHost; _usbFirmwareVersion = firmware;
                    if(ExpectedEspDeviceId is null||EspUsbRecovery.Matches(ExpectedEspDeviceId,id))Volatile.Write(ref _deviceLanguage,language);
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException)
            {
            }
        }
    }

    internal static bool TryParsePong(string line, out string? deviceHost)
        => TryParsePong(line, out deviceHost, out _);

    internal static bool TryParsePong(string line, out string? deviceHost, out string? firmware)
        =>TryParsePong(line,out deviceHost,out firmware,out _);

    internal static bool TryParsePong(string line, out string? deviceHost, out string? firmware,out string? deviceId)
    {
        deviceHost = null;
        firmware = null;
        deviceId = null;
        if (!line.StartsWith(Prefix, StringComparison.Ordinal)) return false;
        try
        {
            using var document = JsonDocument.Parse(line[Prefix.Length..]);
            var root = document.RootElement;
            if (!root.TryGetProperty("version", out var version) || version.GetInt32() != 1 ||
                !root.TryGetProperty("type", out var type) || type.GetString() != "pong" ||
                !root.TryGetProperty("device", out var device) || device.GetString() != "esp8266")
                return false;
            if (root.TryGetProperty("ip", out var ip) && ip.ValueKind == JsonValueKind.String)
            {
                var candidate = ip.GetString();
                if (candidate is not null && IsPrivateIPv4(candidate)) deviceHost = candidate;
            }
            firmware = EspFirmwareVersion.Read(root.TryGetProperty("firmware", out var field)
                ? field.ValueKind == JsonValueKind.String ? field.GetString() ?? "" : "" : null);
            if(root.TryGetProperty("device_id",out var id)&&id.ValueKind==JsonValueKind.String&&EspUsbRecovery.ValidId(id.GetString()))deviceId=id.GetString();
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    internal static bool IsPrivateIPv4(string value)
    {
        var parts = value.Split('.', StringSplitOptions.None);
        if (parts.Length != 4) return false;
        Span<byte> octets = stackalloc byte[4];
        for (var index = 0; index < parts.Length; index++)
        {
            if (!byte.TryParse(parts[index], out octets[index]) ||
                parts[index] != octets[index].ToString()) return false;
        }
        return octets[0] == 10 ||
               octets[0] == 192 && octets[1] == 168 ||
               octets[0] == 172 && octets[1] is >= 16 and <= 31;
    }

    private bool WaitForResourceAck(SerialPort port, uint transferId, ushort sequence)
    {
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                var line = ReadLine(port);
                if (!line.StartsWith(Prefix, StringComparison.Ordinal)) continue;
                using var document = JsonDocument.Parse(line[Prefix.Length..]);
                var root = document.RootElement;
                if (root.GetProperty("type").GetString() == "resource_ack" &&
                    root.GetProperty("transferId").GetUInt32() == transferId &&
                    root.GetProperty("sequence").GetUInt16() == sequence)
                    {_diagnostics.ReplyConfirmed();return root.GetProperty("ok").GetBoolean();}
            }
            catch (TimeoutException)
            {
                return false;
            }
            catch (JsonException)
            {
            }
        }
        return false;
    }

    internal static IReadOnlyList<string> BoundPorts(string? identity,IReadOnlyList<FlashUsbDevice> devices,Func<IReadOnlyList<string>> unboundPorts)=>
        identity is null?unboundPorts():devices.Where(d=>d.Identity==identity).Select(d=>d.Port).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    private IReadOnlyList<string> CandidatePorts()
    {
        var configured = NormalizePort(Environment.GetEnvironmentVariable("AIBOT_PORT")) ?? _preferredPort;
        if (configured is not null)
            return [configured];

        return SerialPort.GetPortNames()
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static string? NormalizePort(string? value)
    {
        var port = value?.Trim().ToUpperInvariant();
        return port is { Length: > 3 } && port.StartsWith("COM", StringComparison.Ordinal) &&
               port[3..].All(char.IsDigit) ? port : null;
    }
}
