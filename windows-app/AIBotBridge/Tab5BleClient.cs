using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text.Json;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Storage.Streams;

namespace AIBotBridge;

// Application encryption authenticates the USB-paired device without exposing its key over BLE.
internal sealed class Tab5BleClient(Tab5PairingStore store,Func<int,byte[]?> capture,Action<string> status,Action<string> assets,Action<string>? diagnostic=null,
    Func<string,string,byte[],CancellationToken,Task<(int Status,byte[]? Packet)>>? voiceHandler=null,
    Func<string,string,byte[],CancellationToken,Task<(int Status,byte[]? Packet)>>? rpcHandler=null,
    Func<int,bool,int,byte[]?>? telemetryCapture=null,Action<string>? rpcDiagnostic=null,Action? resetTelemetry=null,Func<bool>? imageUploadActive=null,Action<string>? voiceDiagnostic=null,Action<long>? telemetryAcknowledged=null,Action<string>? firmwareObserved=null,Tab5BleProbeTrace? probeTrace=null,Func<int>? nativeLimit=null,Func<int>? bulkWriteLimit=null,Action<int>? bulkWriteSupported=null,Func<bool>? standby=null,Func<bool>? queueComparisonActive=null,Action<Tab5Pairing,string?>? updateFirmwareObserved=null,Func<long>? statusConsentGeneration=null)
{
    // Read-only acceptance probe: no status write, pairing change or key event.
    internal static async Task<object> ProbePairedAsync() {
        var pairing=new Tab5PairingStore().Current??throw new IOException("TAB5 not paired with bridge");
        using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(12));
        var hints=await Tab5BleDiscovery.PairedCandidatesAsync(pairing.DeviceId,stop.Token);bool serviceFound=false;
        foreach(var hint in hints) {
            using var device=await BluetoothLEDevice.FromBluetoothAddressAsync(hint.Address,hint.Type).AsTask(stop.Token);
            if(device is null)continue;
            var services=await device.GetGattServicesForUuidAsync(Tab5Protocol.Service,BluetoothCacheMode.Uncached).AsTask(stop.Token);
            try {
                if(services.Status!=GattCommunicationStatus.Success)continue;
                foreach(var service in services.Services) {
                    serviceFound=true;
                    var infos=await service.GetCharacteristicsForUuidAsync(Tab5Protocol.Info,BluetoothCacheMode.Uncached).AsTask(stop.Token);
                    if(infos.Status!=GattCommunicationStatus.Success||infos.Characteristics.Count!=1)continue;
                    using var info=await ReadInfoAsync(infos.Characteristics[0],stop.Token);
                    if(Authenticate(info.RootElement,pairing,out _))return new{pairedCandidates=hints.Count,serviceFound=true,authenticated=true,inputSent=false};
                }
            }finally{foreach(var service in services.Services)service.Dispose();}
        }
        var inventory=await Windows.Devices.Enumeration.DeviceInformation.FindAllAsync(BluetoothLEDevice.GetDeviceSelectorFromPairingState(true)).AsTask(stop.Token);
        var names=inventory.Where(d=>d.Name.Contains("TAB5",StringComparison.OrdinalIgnoreCase)).Select(d=>new{name=d.Name,paired=d.Pairing.IsPaired,kind=d.Kind.ToString()}).ToArray();
        return new{pairedCandidates=hints.Count,serviceFound,authenticated=false,inputSent=false,inventoryCount=inventory.Count,matchingNames=names};
    }
    internal async Task RunAsync(CancellationToken token)
    {
        var discovery=new Tab5BleDiscovery();
        long ownerStandbyUntil=0;
        while(!token.IsCancellationRequested) {
            if(Environment.TickCount64<ownerStandbyUntil){await Task.Delay(1000,token);continue;}
            if(store.Current is not { } pairing) {await Task.Delay(2000,token);continue;}
            string stage="检查蓝牙适配器";
            try {
                var adapter=await BluetoothAdapter.GetDefaultAsync().AsTask(token);
                if(adapter is null) {status("电脑未检测到蓝牙适配器");await Task.Delay(5000,token);continue;}
                var radio=await adapter.GetRadioAsync().AsTask(token);
                if(radio.State!=Windows.Devices.Radios.RadioState.On) {status("请在 Windows 设置中打开蓝牙");await Task.Delay(5000,token);continue;}
                stage="扫描";
                status("正在寻找已配对 TAB5");
                var candidates=new ConcurrentDictionary<ulong,BluetoothAddressType>();
                using(var pairedTimeout=CancellationTokenSource.CreateLinkedTokenSource(token)) {
                    pairedTimeout.CancelAfter(TimeSpan.FromSeconds(3));
                    try {
                        foreach(var known in await Tab5BleDiscovery.PairedCandidatesAsync(pairing.DeviceId,pairedTimeout.Token))candidates.TryAdd(known.Address,known.Type);
                    }catch(OperationCanceledException) when(!token.IsCancellationRequested){diagnostic?.Invoke("OS paired-device lookup timed out; advertisement scan continues");}
                    catch(Exception ex) when(ex is COMException or InvalidOperationException or UnauthorizedAccessException or ArgumentException) {
                        diagnostic?.Invoke("OS paired-device lookup unavailable; "+ex.GetType().Name+"; advertisement scan continues");
                    }
                }
                var preferred=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var watcher=new BluetoothLEAdvertisementWatcher {ScanningMode=BluetoothLEScanningMode.Active};
                watcher.AdvertisementFilter.Advertisement.ServiceUuids.Add(Tab5Protocol.Service);
                watcher.Received+=(_,e)=>{
                    candidates.TryAdd(e.BluetoothAddress,e.BluetoothAddressType);
                    if(discovery.Matches(pairing.DeviceId,e.BluetoothAddress,(int)e.BluetoothAddressType))preferred.TrySetResult();
                };
                try {watcher.Start();await Tab5BleDiscovery.WaitAsync(preferred.Task,token);} finally {watcher.Stop();}
                if(candidates.IsEmpty) status("未发现已配对 TAB5，自动重试");
                foreach(var address in candidates.Keys.OrderByDescending(a=>discovery.Matches(pairing.DeviceId,a,(int)candidates[a]))) {
                    stage="连接设备";
                    using var device=await BluetoothLEDevice.FromBluetoothAddressAsync(address,candidates[address]).AsTask(token);
                    if(device is null) continue;
                    using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(TimeSpan.FromSeconds(12));
                    using var session=await GattSession.FromDeviceIdAsync(device.BluetoothDeviceId).AsTask(timeout.Token);
                    session.MaintainConnection=true;
                    stage="发现 TAB5 服务";
                    var services=await device.GetGattServicesForUuidAsync(Tab5Protocol.Service,BluetoothCacheMode.Uncached).AsTask(timeout.Token);
                    stage="读取设备服务";
                    if(services.Status!=GattCommunicationStatus.Success) continue;
                    try {
                        foreach(var service in services.Services.Where(s=>s.Uuid==Tab5Protocol.Service)) {
                            bool proveOwner=false;
                            stage="发现电脑归属特征";
                            var ownership=await service.GetCharacteristicsForUuidAsync(Tab5Protocol.HostBinding,BluetoothCacheMode.Uncached).AsTask(timeout.Token);
                            if(ownership.Status==GattCommunicationStatus.Success&&ownership.Characteristics.Count==1) {
                                stage="读取电脑归属";
                                using var owner=await ReadInfoAsync(ownership.Characteristics[0],timeout.Token);
                                proveOwner=owner.RootElement.TryGetProperty("bleProofRequired",out var proofRequired)&&proofRequired.TryGetInt32(out int proofVersion)&&proofVersion==1;
                                if(!owner.RootElement.TryGetProperty("hostId",out var ownerId)||ownerId.GetString()!=Tab5HostBinding.Id(pairing)) {
                                    status("待命 · 设备当前由其他电脑控制");ownerStandbyUntil=Environment.TickCount64+20000;session.MaintainConnection=false;continue;
                                }
                            }
                            stage="发现设备身份特征";
                            var infos=await service.GetCharacteristicsForUuidAsync(Tab5Protocol.Info,BluetoothCacheMode.Uncached).AsTask(timeout.Token);
                            stage="发现设备输入特征";
                            var inputs=await service.GetCharacteristicsForUuidAsync(Tab5Protocol.Input,BluetoothCacheMode.Uncached).AsTask(timeout.Token);
                            if(infos.Status!=GattCommunicationStatus.Success || inputs.Status!=GattCommunicationStatus.Success || infos.Characteristics.Count!=1 || inputs.Characteristics.Count!=1) continue;
                            var info=infos.Characteristics[0];var input=inputs.Characteristics[0];
                            stage="读取设备身份";
                            using var first=await ReadInfoAsync(info,timeout.Token);
                            stage="验证设备";
                            if(!Authenticate(first.RootElement,pairing,out var nonce)) {
                                if(first.RootElement.TryGetProperty("deviceId",out var rejectedId)&&rejectedId.GetString()==pairing.DeviceId) {
                                    diagnostic?.Invoke("FAILED 配对认证失败；设备身份匹配，请通过 USB 重新验证配对");
                                    status("配对认证失败，请通过 USB 重新验证配对");
                                }
                                continue;
                            }
                            _keyboardDiagnostic=_unlockFailureDiagnostic="";ReadKeyboardDiagnostics(first.RootElement);
                            int statusMaximum=ReadAssets(first.RootElement,pairing,nonce);
                            if(proveOwner) {
                                stage="确认蓝牙连接所属电脑";
                                await ConfirmOwnerAsync(input,info,pairing,nonce,capture(statusMaximum)??throw new IOException("BLE ownership status unavailable"),statusMaximum,(int)session.MaxPduSize,timeout.Token);
                            }
                            int telemetry=first.RootElement.TryGetProperty("telemetryVersion",out var tv)&&tv.TryGetInt32(out int version)&&version is >=1 and <=3?version:0;
                            int credits=first.RootElement.TryGetProperty("mailboxWindow",out var wc)&&wc.TryGetInt32(out int offered)?Math.Clamp(offered,1,8):4;
                            int rpcCredits=first.RootElement.TryGetProperty("rpcMailboxWindow",out var rw)&&rw.TryGetInt32(out int rpcOffered)?Math.Clamp(rpcOffered,1,8):credits; // Larger grants failed hardware acceptance; retain the proven eight-packet bound.
                            int rpcNotifyCredits=first.RootElement.TryGetProperty("rpcNotifyWindow",out var nw)&&nw.TryGetInt32(out int notifyOffered)?Math.Clamp(notifyOffered,1,32):rpcCredits;
                            int rpcWriteCredits=BulkWriteCredits(first.RootElement,rpcCredits);
                            bool responseReplay=ResponseReplaySupported(first.RootElement);
                            bulkWriteSupported?.Invoke(rpcWriteCredits);
                            using var transferGate=new SemaphoreSlim(1,1);
                            Tab5BleVoice? voice=null;
                            stage="发现语音特征";
                            var voices=await service.GetCharacteristicsForUuidAsync(new Guid("7af50004-7f23-4a91-bc65-667a19320101"),BluetoothCacheMode.Uncached).AsTask(timeout.Token);
                            using var voiceMailbox=voiceHandler is not null&&voices.Status==GattCommunicationStatus.Success&&voices.Characteristics.Count==1
                                ?await Tab5BleGattMailbox.CreateAsync(voices.Characteristics[0],(int)session.MaxPduSize,timeout.Token,transferGate,credits):null;
                            if(voiceMailbox is not null) {
                                var window=voiceMailbox.Window;
                                voice=new Tab5BleVoice(window.ReadAsync,window.WriteAsync,voiceHandler!,
                                    (int)session.MaxPduSize,responseChunk:window.ResponseChunk,transportMode:window.Mode,poll:window.PollAsync);
                            }
                            Tab5BleVoice? rpc=null;
                            stage="发现 RPC 特征";
                            var endpoints=await service.GetCharacteristicsForUuidAsync(new Guid("7af50005-7f23-4a91-bc65-667a19320101"),BluetoothCacheMode.Uncached).AsTask(timeout.Token);
                            using var rpcMailbox=rpcHandler is not null&&endpoints.Status==GattCommunicationStatus.Success&&endpoints.Characteristics.Count==1
                                ?await Tab5BleGattMailbox.CreateAsync(endpoints.Characteristics[0],(int)session.MaxPduSize,timeout.Token,transferGate,rpcCredits,rpcNotifyCredits,queueBulkResponses:true,bulkWriteCredits:rpcWriteCredits,nativeLimit:nativeLimit,bulkWriteLimit:bulkWriteLimit,queueComparisonActive:queueComparisonActive,responseReplay:responseReplay):null;
                            if(rpcMailbox is not null) {
                                var window=rpcMailbox.Window;
                                rpc=new Tab5BleVoice(window.ReadAsync,window.WriteAsync,rpcHandler!,
                                    (int)session.MaxPduSize,Tab5RpcBinary.MailboxMaximum,75,responseChunk:window.ResponseChunk,transportMode:window.Mode,maximumRequest:Tab5RpcBinary.MailboxMaximum,bulkPriority:imageUploadActive,poll:window.PollAsync);
                            }
                            timeout.CancelAfter(Timeout.InfiniteTimeSpan);
                            resetTelemetry?.Invoke();
                            status("设备已认证，等待数据确认");
                            stage="发送数据";
                            using var voiceStop=CancellationTokenSource.CreateLinkedTokenSource(token);
                            string preferenceStatus="默认连接参数";
                            using var connectionPreference=Tab5BleConnectionPreference.ForDevice(device,s=>preferenceStatus=s);
                            bool LinkConnected()=>device.ConnectionStatus==BluetoothConnectionStatus.Connected&&session.SessionStatus==GattSessionStatus.Active;
                            var rpcTask=rpc is null?Task.CompletedTask:PumpVoiceAsync(rpc,"RPC",voiceStop.Token,rpcDiagnostic,()=>rpcMailbox!.QueuedMilliseconds,
                                ()=>rpcMailbox!.ReceiveDiagnostic+(voiceMailbox is null?"":"; "+voiceMailbox.ReadDiagnostic),probeTrace:probeTrace,writeTiming:()=>rpcMailbox!.WriteTiming,
                                linkDiagnostic:()=>"preference="+preferenceStatus+"; "+Tab5BleConnectionPreference.ReadLink(device),idleStandby:standby,linkConnected:LinkConnected);
                            var voiceTask=voice is null?Task.CompletedTask:PumpVoiceAsync(voice,"voice",voiceStop.Token,voiceDiagnostic,()=>voiceMailbox!.QueuedMilliseconds,bulkActive:()=>rpc?.BulkPriorityActive(Environment.TickCount64)==true||imageUploadActive?.Invoke()==true,probeTrace:probeTrace,idleStandby:standby,linkConnected:LinkConnected);
                            long telemetryAt=Environment.TickCount64;
                            var statusRecovery=new Tab5BleStatusRecovery();
                            try {
                            while(!token.IsCancellationRequested && store.Current?.DeviceId==pairing.DeviceId) {
                                // A USB benchmark/upgrade must not change a merely
                                // connected BLE radio. Require actual BLE RPC work.
                                connectionPreference.Update(rpc?.BulkPriorityActive(Environment.TickCount64)==true||imageUploadActive?.Invoke()==true&&
                                    rpc is not null&&rpc.LastActive>0&&Environment.TickCount64-rpc.LastActive<3000);
                                if(voiceTask.IsFaulted)await voiceTask;
                                if(rpcTask.IsFaulted)await rpcTask;
                                // A short control/credential or bulk RPC already proves a live paired link. Avoid
                                // competing ATT status reads/writes through handling and response.
                                // Keep voice polling independent so a recording can still start.
                                // USB ownership takes precedence even during a long gallery/USB
                                // benchmark. Its six-second telemetry deferral is not a reason
                                // to start competing BLE status frames on a standby connection.
                                if(standby?.Invoke()==true) {
                                    // Identity and nonce were authenticated when this GATT session opened.
                                    // An extra uncached ATT read each second can time out behind bulk
                                    // traffic and tear down a healthy standby connection. Keep the
                                    // same live session; normal fallback still requires its signed ACK.
                                    stage="检查 USB 优先时的蓝牙待命连接";
                                    bool verified=KeepAuthenticatedStandby(standby,
                                        ()=>device.ConnectionStatus==BluetoothConnectionStatus.Connected&&session.SessionStatus==GattSessionStatus.Active,()=> {
                                        diagnostic?.Invoke($"standby; USB active; authenticated session; link active; MTU {session.MaxPduSize}; idle mailboxes paused; USB voice/RPC active");
                                        status("已连接 · USB 优先待命");
                                        discovery.Remember(pairing.DeviceId,address,(int)candidates[address]);
                                    });
                                    if(verified){await Task.Delay(1000,token);continue;}
                                }
                                if(statusRecovery.Waiting(Environment.TickCount64)){await Task.Delay(100,token);continue;}
                                if(DeferTelemetry(Environment.TickCount64,telemetryAt,rpc?.InteractivePriorityActive(Environment.TickCount64)==true,imageUploadActive?.Invoke()==true)){await Task.Delay(50,token);continue;}
                                bool bulkActive=imageUploadActive?.Invoke()==true||voice is not null&&voice.LastActive>0&&Environment.TickCount64-voice.LastActive<1500;
                                int cadence=telemetry>0?(bulkActive?1000:250):2000;
                                int pauseMs=cadence;
                                    long telemetryStarted=Environment.TickCount64,traceTicket=probeTrace?.Ticket(telemetryStarted)??0;
                                    bool sentTelemetry=await SendTelemetryAsync(transferGate,
                                    ()=>DeferTelemetry(Environment.TickCount64,telemetryAt,rpc?.InteractivePriorityActive(Environment.TickCount64)==true,imageUploadActive?.Invoke()==true,standby?.Invoke()==true),async ()=> {
                                    long? consent=statusConsentGeneration?.Invoke();
                                    if((telemetryCapture is null?capture(statusMaximum):telemetryCapture(telemetry,rpc is not null&&rpc.LastActive>0&&Environment.TickCount64-rpc.LastActive<3000,statusMaximum)) is not {} clear)return false;
                                    if(statusConsentGeneration?.Invoke()!=consent){resetTelemetry?.Invoke();return false;}
                                    telemetryAt=Environment.TickCount64;
                                    using var doc=JsonDocument.Parse(clear);var seq=doc.RootElement.GetProperty("sequence").GetInt64();
                                    string frameType=doc.RootElement.TryGetProperty("type",out var kind)?kind.GetString()??"unknown":"status";
                                    var bytes=Tab5Protocol.WithLength(Tab5Protocol.Encrypt(Convert.FromBase64String(pairing.Key),nonce,clear,statusMaximum));
                                    int size=Math.Clamp((int)session.MaxPduSize-3,20,488);
                                    var started=System.Diagnostics.Stopwatch.StartNew();
                                    int sent=0;
                                    JsonDocument? confirmed=null;
                                    try {
                                        await SendStatusFrameAsync(transferGate,bytes,size,
                                            async (part,ct)=> {
                                                if(statusConsentGeneration?.Invoke()!=consent){resetTelemetry?.Invoke();throw new IOException("TAB5 status consent changed before BLE fragment");}
                                                using var writer=new DataWriter();writer.WriteBytes(part.ToArray());
                                                stage=$"发送状态分片 {sent}/{bytes.Length} 字节，等待分片确认，已用 {started.ElapsedMilliseconds}ms";
                                                long operationStarted=Environment.TickCount64;
                                                GattCommunicationStatus? result=null;
                                                try {
                                                    result=await input.WriteValueAsync(writer.DetachBuffer(),GattWriteOption.WriteWithResponse).AsTask(ct);
                                                    if(result!=GattCommunicationStatus.Success)throw new IOException("BLE write failed");
                                                } catch(Exception ex) when(ex is COMException or IOException or OperationCanceledException) {
                                                    // Snapshot before disposing the session: a local timeout closes
                                                    // an otherwise connected link and can itself produce reason 0x13.
                                                    stage=$"GATT status write; frame={frameType}; offset={sent}/{bytes.Length}; chunk={part.Length}; operationMs={Environment.TickCount64-operationStarted}; frameMs={started.ElapsedMilliseconds}; result={result?.ToString()??"no-result"}; operationCancelled={ct.IsCancellationRequested}; shutdown={token.IsCancellationRequested}; "+FailureLink(device,session);
                                                    throw;
                                                }
                                                sent+=part.Length;
                                                stage=$"发送数据 {sent}/{bytes.Length} 字节，MTU {session.MaxPduSize}，{started.Elapsed.TotalSeconds:F1} 秒";
                                            },
                                            async ct=> {
                                                stage=$"等待整帧确认，{sent}/{bytes.Length} 字节，MTU {session.MaxPduSize}，已用 {started.Elapsed.TotalSeconds:F1} 秒";
                                                long operationStarted=Environment.TickCount64;
                                                JsonDocument candidate;
                                                try {candidate=await ReadInfoAsync(info,ct);}
                                                catch(Exception ex) when(ex is COMException or IOException or OperationCanceledException) {
                                                    stage=$"GATT frame ACK; frame={frameType}; bytes={bytes.Length}; operationMs={Environment.TickCount64-operationStarted}; frameMs={started.ElapsedMilliseconds}; operationCancelled={ct.IsCancellationRequested}; shutdown={token.IsCancellationRequested}; "+FailureLink(device,session);
                                                    throw;
                                                }
                                                if(!Authenticate(candidate.RootElement,pairing,out var nextNonce)||nextNonce!=nonce) {
                                                    candidate.Dispose();throw new IOException("BLE acknowledgement authentication failed");
                                                }
                                                // Retain both alternating diagnostic fields even when this
                                                // authenticated read precedes the current frame's ACK.
                                                ReadKeyboardDiagnostics(candidate.RootElement);
                                                long acknowledged=candidate.RootElement.GetProperty("ack").GetInt64();
                                                if(acknowledged!=seq){stage=$"整帧确认尚未匹配，frame={frameType}，期望 {seq}，收到 {acknowledged}，{sent}/{bytes.Length} 字节";candidate.Dispose();return false;}
                                                confirmed=candidate;return true;
                                            },token,statusMaximum);
                                        int nextMaximum=ReadAssets(confirmed!.RootElement,pairing,nonce,confirmed:true);
                                        if(nextMaximum!=statusMaximum)resetTelemetry?.Invoke();
                                        statusMaximum=nextMaximum;
                                        if(statusConsentGeneration?.Invoke()==consent)telemetryAcknowledged?.Invoke(seq);else resetTelemetry?.Invoke();
                                        statusRecovery.Confirmed();
                                        string link=confirmed.RootElement.TryGetProperty("link",out var ld)&&ld.ValueKind==JsonValueKind.Array&&ld.GetArrayLength()==10?"; link="+ld.GetRawText():"";
                                        if(confirmed.RootElement.TryGetProperty("mailboxStats",out var ms)&&ms.ValueKind==JsonValueKind.Array&&ms.GetArrayLength()==4)link+="; mailboxStats="+ms.GetRawText();
                                        if(confirmed.RootElement.TryGetProperty("rpcPacing",out var pacing)&&pacing.ValueKind==JsonValueKind.Array&&pacing.GetArrayLength()==3)link+="; rpcPacing="+pacing.GetRawText();
                                        link+=ReadKeyboardDiagnostics(confirmed.RootElement);
                                        diagnostic?.Invoke($"{bytes.Length} bytes, MTU {session.MaxPduSize}, acknowledged fragments, {started.Elapsed.TotalSeconds:F1}s, ACK verified{link}; statusRecoveries={statusRecovery.TotalRecoveries}; connectionPreference={preferenceStatus}");
                                        status("已连接 · 数据已确认");
                                        discovery.Remember(pairing.DeviceId,address,(int)candidates[address]);
                                        // A slow complete transfer has already paced this loop.
                                        // Avoid adding two more seconds to the 8-second freshness budget.
                                        pauseMs=Math.Clamp(cadence-(int)started.ElapsedMilliseconds,20,cadence);
                                    } catch(OperationCanceledException) when(!token.IsCancellationRequested&&
                                        statusRecovery.TryRecover(Environment.TickCount64,LinkConnected())) {
                                        // Discard the unconfirmed delta baseline. The other
                                        // characteristics can finish their in-flight requests.
                                        resetTelemetry?.Invoke();
                                        diagnostic?.Invoke($"状态发送超时，等待残留分片过期后发送完整状态；保留当前 RPC 和语音会话。statusRecoveries={statusRecovery.TotalRecoveries}; {stage}");
                                        return false;
                                    } finally {confirmed?.Dispose();}
                                    return true;
                                    },token);
                                if(sentTelemetry)probeTrace?.RecordActivity(traceTicket,"telemetry",telemetryStarted,Environment.TickCount64);
                                await Task.Delay(sentTelemetry?pauseMs:50,token);
                            }
                            } finally {voiceStop.Cancel();try{await Task.WhenAll(voiceTask,rpcTask);}catch(OperationCanceledException) when(voiceStop.IsCancellationRequested){}}
                            session.MaintainConnection=false;
                        }
                    } finally {foreach(var service in services.Services) service.Dispose();}
                }
            } catch(OperationCanceledException) when(token.IsCancellationRequested) {return;}
            catch(Exception ex) when(ex is COMException or IOException or InvalidOperationException or UnauthorizedAccessException or OperationCanceledException or JsonException or ArgumentException or KeyNotFoundException or NotSupportedException) {
                string source=ex.Message.StartsWith("RPC ")||ex.Message.StartsWith("voice ")?ex.Message:stage;
                diagnostic?.Invoke("FAILED "+source+"; "+ex.GetType().Name+" / 0x"+ex.HResult.ToString("X8"));
                status(ex is OperationCanceledException?"蓝牙通信超时，正在重连":"蓝牙连接中断，正在重连");
            }
            await Task.Delay(discovery.RetryDelay(store.Current?.DeviceId),token);
        }
    }
    private static async Task ConfirmOwnerAsync(GattCharacteristic input,GattCharacteristic info,Tab5Pairing pairing,string nonce,byte[] clear,int maximum,int mtu,CancellationToken token) {
        using var snapshot=JsonDocument.Parse(clear);long sequence=snapshot.RootElement.GetProperty("sequence").GetInt64();
        // A short proof also works at MTU 23 without publishing display data.
        clear=JsonSerializer.SerializeToUtf8Bytes(new{version=1,type="tab5_ble_owner",deviceId=pairing.DeviceId,hostId=Tab5HostBinding.Id(pairing),sequence});
        byte[] packet=Tab5Protocol.WithLength(Tab5Protocol.Encrypt(Convert.FromBase64String(pairing.Key),nonce,clear,maximum));
        int chunk=Math.Clamp(mtu-3,20,488),offset=0;
        bool fast=input.CharacteristicProperties.HasFlag(GattCharacteristicProperties.WriteWithoutResponse);
        await Tab5BleTransfer.SendAsync(packet,chunk,fast,async (part,ct)=> {
            bool response=Tab5BleTransfer.RequiresResponse(offset,part.Length,packet.Length,chunk,fast);
            var writer=new DataWriter();writer.WriteBytes(part.ToArray());
            var result=await input.WriteValueAsync(writer.DetachBuffer(),response?GattWriteOption.WriteWithResponse:GattWriteOption.WriteWithoutResponse).AsTask(ct);
            if(result!=GattCommunicationStatus.Success)throw new IOException("BLE ownership status rejected");
            offset+=part.Length;
        },async ct=> {
            using var reply=await ReadInfoAsync(info,ct);
            if(!Authenticate(reply.RootElement,pairing,out var next)||next!=nonce)throw new IOException("BLE ownership acknowledgement rejected");
            return reply.RootElement.GetProperty("ack").GetInt64()==sequence;
        },token,maximum:maximum);
    }
    private static string FailureLink(BluetoothLEDevice device,GattSession session) {
        try {return $"connection={device.ConnectionStatus}; session={session.SessionStatus}; mtu={session.MaxPduSize}; "+Tab5BleConnectionPreference.ReadLink(device);}
        catch(Exception ex) when(ex is COMException or InvalidOperationException or ObjectDisposedException) {
            return $"connection=unavailable/{ex.GetType().Name}/0x{ex.HResult:X8}";
        }
    }
    // Optional read-only device flags. These never authorize input or change
    // connection, pairing, cadence, freshness or retry behavior.
    internal static string KeyboardStateDiagnostic(JsonElement info)=>
        info.TryGetProperty("k",out var field)&&field.ValueKind==JsonValueKind.Number&&field.TryGetUInt32(out uint bits)?"; hidState="+bits.ToString("X8"):"";
    private string _keyboardDiagnostic="",_unlockFailureDiagnostic="",_diagnosticDevice="";
    private long _keyboardDiagnosticAt;
    private string ReadKeyboardDiagnostics(JsonElement info) {
        string id=info.TryGetProperty("deviceId",out var device)&&device.ValueKind==JsonValueKind.String?device.GetString()??"":"";
        if(id!=_diagnosticDevice){_keyboardDiagnostic=_unlockFailureDiagnostic="";_diagnosticDevice=id;}
        string keyboard=KeyboardStateDiagnostic(info),failure=Tab5UnlockDiagnostic.Read(info);
        if(keyboard.Length>0){_keyboardDiagnostic=keyboard;_keyboardDiagnosticAt=Environment.TickCount64;}
        if(failure.Length>0)_unlockFailureDiagnostic="; "+failure;
        return _keyboardDiagnostic+(_keyboardDiagnostic.Length>0?$"; hidSampleAgeMs={Environment.TickCount64-_keyboardDiagnosticAt}":"")+_unlockFailureDiagnostic;
    }
    internal static bool ResponseReplaySupported(JsonElement info)=>
        info.TryGetProperty("rpcReplay",out var value)&&value.ValueKind==JsonValueKind.Number&&value.TryGetInt32(out int version)&&version==1;
    internal static int BulkWriteCredits(JsonElement info,int fallback)=>
        info.TryGetProperty("rpcWriteWindow",out var value)&&value.ValueKind==JsonValueKind.Number&&value.TryGetInt32(out int offered)&&offered is >=8 and <=64
            ?offered:fallback;
    internal static bool DeferTelemetry(long now,long lastTelemetry,bool receiving,bool uploadActive,bool usbOwnsState=false)=>usbOwnsState||(receiving||uploadActive)&&now-lastTelemetry<6000;
    internal static bool UsbOwnsActiveState(long now,long acknowledgedAt,string active)=>
        active=="USB"&&acknowledgedAt>0&&now>=acknowledgedAt&&now-acknowledgedAt<6000;
    internal static bool ReportStandby(long now,long usbAt,long bleAt,string active,string status)=>
        status=="已连接 · USB 优先待命"&&UsbOwnsActiveState(now,usbAt,active)&&
        bleAt>0&&now>=bleAt&&now-bleAt<6000;
    internal static bool KeepAuthenticatedStandby(Func<bool> standby,Func<bool> linkActive,Action confirmed) {
        if(!standby())return false;
        if(!linkActive())throw new IOException("Authenticated BLE standby session disconnected");
        confirmed();return true;
    }
    internal static bool AuthenticateStandby(JsonElement info,Tab5Pairing pairing,string expectedNonce)=>
        Authenticate(info,pairing,out var nonce)&&nonce==expectedNonce;
    internal static async Task<bool> SendTelemetryAsync(SemaphoreSlim gate,Func<bool> defer,Func<Task<bool>> send,CancellationToken token)=>
        await Tab5BleTransfer.SerializeAsync(gate,()=>Task.FromResult(!defer()),token)&&await send();
    internal static Task SendStatusFrameAsync(SemaphoreSlim gate,byte[] packet,int chunkSize,
        Func<ReadOnlyMemory<byte>,CancellationToken,Task> write,Func<CancellationToken,Task<bool>> acknowledge,
        CancellationToken token,int maximum=Tab5Protocol.MaximumFrame)
    {
        // The status characteristic has no fragment cursor. Confirm each write
        // and let the other mailboxes use ATT between writes and ACK reads.
        return Tab5BleTransfer.SendAsync(packet,chunkSize,false,
            (part,ct)=>Tab5BleTransfer.SerializeAsync(gate,async ()=>{await write(part,ct);return true;},ct),
            ct=>Tab5BleTransfer.SerializeAsync(gate,()=>acknowledge(ct),ct),token,maximum:maximum);
    }
    internal static int VoicePollDelay(long now,long lastActive,bool bulkActive)=>now-lastActive<1000?15:bulkActive?500:250;
    internal static async Task PumpVoiceAsync(Tab5BleVoice voice,string name,CancellationToken token,Action<string>? diagnostic=null,Func<long>? queuedTime=null,Func<string>? receiveDiagnostic=null,Func<bool>? bulkActive=null,
        Tab5BleProbeTrace? probeTrace=null,Func<Tab5BleGattTiming>? writeTiming=null,Func<string>? linkDiagnostic=null,Func<bool>? idleStandby=null,Func<bool>? linkConnected=null) {
        // Idle voice + RPC mailboxes share the same radio with status frames.
        // Polling both every 30 ms starves the status write queue on Windows.
        long started=0,traceTicket=0;
        int pollTimeouts=0;
        try {
            while(!token.IsCancellationRequested) {
                // USB owns voice and RPC as well as status. An idle GATT read
                // still consumes ATT and can fail even with status writes paused.
                // Check only between complete requests: drain any in-flight
                // response, and resume polling as soon as USB ownership expires.
                if(idleStandby?.Invoke()==true){await Task.Delay(250,token);continue;}
                started=Environment.TickCount64;traceTicket=probeTrace?.Ticket(started)??0;
                uint before=voice.CompletedCount;
                long queued=queuedTime?.Invoke()??0;
                bool active;
                try {active=await voice.PumpAsync(token);}
                catch(Tab5BleMailboxPollTimeout) when(!token.IsCancellationRequested&&pollTimeouts<2&&linkConnected?.Invoke()==true) {
                    // An idle read has no pending cursor to discard. Preserve
                    // the other characteristic exchanges on this active link.
                    pollTimeouts++;
                    probeTrace?.RecordActivity(traceTicket,"poll-timeout",started,Environment.TickCount64);
                    await Task.Delay(250,token);
                    continue;
                }
                pollTimeouts=0;
                // Preserve the snapshot from the real completed request. A
                // repeated mailbox id is not another transfer or link sample.
                if(active&&voice.CompletedCount!=before) {
                    long waited=(queuedTime?.Invoke()??0)-queued;
                    string link=linkDiagnostic?.Invoke()??"";
                    diagnostic?.Invoke($"queue={waited}ms; {voice.Timing}"+(receiveDiagnostic is null?"":"; "+receiveDiagnostic())+(link.Length==0?"":"; "+link));
                    if(name=="RPC"&&voice.LastTiming is {} timing)probeTrace?.RecordRpc(traceTicket,new(timing,waited,writeTiming?.Invoke(),link));
                }
                if(name!="RPC"||voice.CompletedCount==before)probeTrace?.RecordActivity(traceTicket,name=="RPC"?"rpc-idle":"voice-poll",started,Environment.TickCount64);
                // GATT adapters own the gate for one read/grant/write window;
                // notification waits and desktop handlers leave other flows free.
                if(voice.CompletedCount!=before)continue;
                await Task.Delay(VoicePollDelay(Environment.TickCount64,voice.LastActive,bulkActive?.Invoke()==true),token);
            }
        }catch(Exception ex) when(ex is IOException or COMException or OperationCanceledException) {
            probeTrace?.RecordActivity(traceTicket,"failure",started,Environment.TickCount64);
            if(token.IsCancellationRequested)throw;
            throw new IOException(name+" "+voice.Progress+"; "+ex.GetType().Name+"/0x"+ex.HResult.ToString("X8")+(ex is IOException?"; "+ex.Message:""),ex);
        }
    }
    private int ReadAssets(JsonElement info,Tab5Pairing pairing,string nonce,bool confirmed=false) {
        string? reported=null;
        if(info.TryGetProperty("firmware",out var fw)&&fw.ValueKind==JsonValueKind.String&&
            info.TryGetProperty("firmwareProof",out var fp)&&fp.ValueKind==JsonValueKind.String&&
            Tab5Protocol.Verify(Convert.FromBase64String(pairing.Key),"FIRMWARE|"+nonce+"|"+fw.GetString(),fp.GetString())){reported=fw.GetString();firmwareObserved?.Invoke(reported!);}
        if(confirmed)updateFirmwareObserved?.Invoke(pairing,reported);
        if(info.TryGetProperty("assetIds",out var ids)&&ids.ValueKind==JsonValueKind.String&&
            info.TryGetProperty("assetProof",out var proof)&&proof.ValueKind==JsonValueKind.String&&Tab5Assets.ValidIds(ids.GetString())&&
            Tab5Protocol.Verify(Convert.FromBase64String(pairing.Key),"ASSETS|"+nonce+"|"+ids.GetString(),proof.GetString()))assets(ids.GetString()!);
        return Tab5StatusCapacity.FromSignedFirmware(info,pairing,nonce);
    }
    private static async Task<JsonDocument> ReadInfoAsync(GattCharacteristic info,CancellationToken token) {
        var result=await info.ReadValueAsync(BluetoothCacheMode.Uncached).AsTask(token);
        if(result.Status!=GattCommunicationStatus.Success || result.Value.Length>2048) throw new IOException("BLE identity read failed");
        using var reader=DataReader.FromBuffer(result.Value);var bytes=new byte[result.Value.Length];reader.ReadBytes(bytes);
        return JsonDocument.Parse(bytes);
    }
    private static bool Authenticate(JsonElement info,Tab5Pairing pairing,out string nonce) {
        nonce="";
        if(!info.TryGetProperty("deviceId",out var id)||id.GetString()!=pairing.DeviceId || !info.TryGetProperty("nonce",out var n)||!Tab5Protocol.ValidNonce(n.GetString()) ||
           !info.TryGetProperty("ack",out var a)||!a.TryGetInt64(out var ack)|| !info.TryGetProperty("proof",out var p)) return false;
        nonce=n.GetString()!;
        return Tab5Protocol.Verify(Convert.FromBase64String(pairing.Key),nonce+"|"+ack.ToString(System.Globalization.CultureInfo.InvariantCulture),p.GetString());
    }
}
