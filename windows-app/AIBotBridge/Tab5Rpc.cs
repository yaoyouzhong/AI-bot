using System.Security.Cryptography;
using System.Text.Json;

namespace AIBotBridge;

internal sealed partial class Tab5Service
{
    private readonly object _rpcLock=new();
    private readonly Tab5Gallery _gallery;
    private volatile string _galleryDiagnostic="尚无图片请求";
    private long _galleryRequests;
    private long _bleGalleryUntil;
    internal bool BleGalleryTransferActive=>Environment.TickCount64<Interlocked.Read(ref _bleGalleryUntil);
    private string GalleryDiagnostic=>"\n艺术图片同步："+_galleryDiagnostic;
    internal Tab5QuickConsole QuickConsole {get;set;}=new();
    private readonly Tab5PinStore _pinStore=new();
    private Tab5PinBroker? _pinBroker;
    private Tab5WifiUnlock? _wifiUnlock;
    internal Tab5WifiUnlock WifiUnlock {get {lock(_rpcLock)return _wifiUnlock??=new(_pinStore);}set{lock(_rpcLock)_wifiUnlock=value;}}
    private ComputerControlService? _computerControl;
    internal ComputerControlService ComputerControl {get{lock(_rpcLock)return _computerControl??=new(new WindowsComputerControlBackend(()=>Volatile.Read(ref _lastSnapshot)?.Music),savedPinAvailable:()=>_pinStore.IsEnabled(_store.Current));}set{lock(_rpcLock)_computerControl=value;}}
    private readonly Dictionary<string,long> _rpcNonces=[];
    private int _rpcRequests;
    private long _rpcOtaUntil;
    private Tab5RpcImage? _rpcImage;
    private volatile string _imageUploadDiagnostic="尚无图片上传";
    private bool ImageTransferPending {get {lock(_rpcLock)return Environment.TickCount64<Interlocked.Read(ref _rpcOtaUntil)||_rpcImage is {} image&&image.Received<image.Bytes.Length&&Environment.TickCount64-image.Touched<90000;}}
    internal bool ImageUploadActive=>Volatile.Read(ref _benchmarkRunning)>0||ImageTransferPending;
    private volatile string _rpcAuthDiagnostic="尚无请求";
    private (int Status,byte[]? Packet) RejectRpc(string reason) {_rpcAuthDiagnostic=reason;return(401,null);}
    internal string ProfileDiagnostic {
        get {
            try {
                var path=AppPaths.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                var disk=new Tab5PairingStore().Current;
                return $"profile={path}; test={AppPaths.IsPublicSelfTest}; pairMatchesDisk={_store.Current==disk}; modeOnDisk={BridgeSettings.Load().Get("display_mode")}; pairFileTime={File.GetLastWriteTimeUtc(Path.Combine(path,"AI-bot","tab5-pairing.dat")):O}";
            }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or CryptographicException){return "profile-check="+ex.GetType().Name;}
        }
    }
    internal void ObserveFirmware(string id,string version,bool republishOnCapacityChange=true) {
        if(_store.Current?.DeviceId!=id)return;
        _firmware.Observe(id,version);
        _assets.ObserveFirmware(version);
        int maximum=Tab5StatusCapacity.ForFirmware(version);
        if(Interlocked.Exchange(ref _statusMaximum,maximum)!=maximum&&republishOnCapacityChange)Republish();
        if(Volatile.Read(ref _ota)?.Version==version&&
            !(_otaDelivery is {Started:true} delivery&&delivery.OriginalVersion==delivery.Image.Version)) {
            Interlocked.Exchange(ref _rpcOtaUntil,0);
            lock(_remoteOtaLock){_remoteOta?.Completion.TrySetResult(true);if(_remoteOtaStatus.Length>0)_remoteOtaStatus=
                _otaDelivery is {FinalReleased:true}?"设备已回报新版本，正在等待自动核验。":"设备已回报新版本。";}
        }
    }
    private sealed class Tab5RpcImage(string device,string task,string id,int size,string sha,string client)
    {
        internal readonly string Device=device,Task=task,Id=id,Sha=sha;
        internal readonly string Client=client;
        internal readonly byte[] Bytes=new byte[size];
        internal int Received;
        internal readonly long Started=Environment.TickCount64;
        internal long Touched=Environment.TickCount64;
    }
    internal async Task<(int Status,byte[]? Packet)> RpcAsync(string id,string nonce,string proof,byte[] packet,CancellationToken token,bool allowOta=true,string transport="USB",Action<Func<bool>>? reviewedDelivery=null)
    {
        var pair=_store.Current;
        if(pair is null||pair.DeviceId!=id)return RejectRpc("device identity rejected");
        if(!Tab5Protocol.ValidNonce(nonce))return RejectRpc("nonce format rejected");
        if(packet.Length is <28 or >Tab5RpcBinary.RequestMaximum)return RejectRpc("packet length rejected");
        var key=Convert.FromBase64String(pair.Key);
        var digest=Convert.ToHexString(SHA256.HashData(packet)).ToLowerInvariant();
        if(!Tab5Protocol.Verify(key,$"POST|/tab5/v1/rpc|{id}|{nonce}|{digest}",proof)){if(transport=="USB")_usbAuthenticationRejected=true;return RejectRpc("HMAC rejected");}
        byte[] clear;
        try{clear=Tab5Protocol.Decrypt(key,nonce,packet,Tab5RpcBinary.RequestMaximum);}catch(CryptographicException){if(transport=="USB")_usbAuthenticationRejected=true;return RejectRpc("AES-GCM rejected");}
        _rpcAuthDiagnostic="verified";
        if(transport=="USB")_usbAuthenticationRejected=false;
        lock(_lifecycle){if(_stopping)return(503,null);_rpcRequests++;}
        try {
            (int Status,object Body) result;bool binaryReply=false,bulkReply=false,galleryReply=false,streamReply=false;
            try {
                var opened=Tab5RpcBinary.Open(clear);using var doc=opened.Metadata;var root=doc.RootElement;
                binaryReply=root.TryGetProperty("binaryReply",out var binary)&&binary.ValueKind==JsonValueKind.True;
                bulkReply=binaryReply&&root.TryGetProperty("bulkReply",out var bulk)&&bulk.ValueKind==JsonValueKind.True;
                bool valid=root.ValueKind==JsonValueKind.Object&&Text(root,"session")==_session&&
                    root.TryGetProperty("issuedAt",out var at)&&at.TryGetInt64(out long issued)&&
                    issued>=DateTimeOffset.UtcNow.AddSeconds(-90).ToUnixTimeMilliseconds()&&issued<=DateTimeOffset.UtcNow.AddSeconds(10).ToUnixTimeMilliseconds();
                bool replay=false;
                if(valid)lock(_rpcLock) {
                    long now=Environment.TickCount64;
                    foreach(string old in _rpcNonces.Where(x=>now-x.Value>100000).Select(x=>x.Key).ToArray())_rpcNonces.Remove(old);
                    // Never evict a nonce while its timestamp could still pass.
                    replay=_rpcNonces.Count>=8192||!_rpcNonces.TryAdd(nonce,now);
                }
                if(!valid)result=(400,new{error="invalid_session_or_time"});
                else if(replay)result=(409,new{error="already_submitted"});
                else if(!opened.Data.IsEmpty&&Text(root,"kind") is not ("image-chunk" or "benchmark" or "screen-preview")&&
                    !(Text(root,"kind")=="gallery"&&(Text(root,"op") is "guideSummary" or "workSummary")))result=(400,new{error="unexpected_binary_data"});
                else if(Text(root,"kind") is "antigravity-read" or "gemini-reply")
                    return ReadReviewedAntigravity(root,pair,key,nonce,transport,reviewedDelivery,token);
                else if(Text(root,"kind") is "ota" or "ota_probe")result=allowOta?RpcOta(root,transport,binaryReply,bulkReply):(409,new{error="firmware_requires_ota_transport"});
                else if(Text(root,"kind")=="screen-preview")result=ScreenPreview.Receive(root,opened.Data.ToArray(),ScreenPreviewContext,id,transport);
                else if(Text(root,"kind")=="image-chunk") {
                    result=RpcImage(root,id,opened.Data);
                    lock(_rpcLock) {
                        var image=_rpcImage;
                        _imageUploadDiagnostic=$"{DateTimeOffset.Now:HH:mm:ss} transport={transport}; status={result.Status}; received={image?.Received??0}/{image?.Bytes.Length??0}; elapsed={ (image is null?0:Environment.TickCount64-image.Started)}ms";
                    }
                }
                else if(Text(root,"kind")=="gallery") {
                    galleryReply=true;
                    streamReply=transport=="Wi-Fi"&&bulkReply&&(Text(root,"op") is "read" or "guideBatchRead")&&root.TryGetProperty("streamReply",out var stream)&&stream.ValueKind==JsonValueKind.True;
                    // The gallery test owns the benchmark gate but needs this actual
                    // image path. Keep OTA, photo uploads and other probes exclusive.
                    result=BackgroundTransferPaused||Volatile.Read(ref _benchmarkRunning)==1||ImageTransferPending||(_voice is Tab5VoiceHost galleryVoice&&galleryVoice.Busy)
                        ?(409,new{error="gallery_busy"}):_gallery.Handle(root,binaryReply,bulkReply,streamReply,opened.Data);
                    // A manifest is small, but starts a sequence of image ranges.
                    // Keep the existing BLE throughput lease across that sequence;
                    // USB/Wi-Fi requests and rejected/replayed packets never renew it.
                    if(result.Status==200&&transport=="BLE")Interlocked.Exchange(ref _bleGalleryUntil,Environment.TickCount64+3000);
                    _galleryDiagnostic=$"{DateTimeOffset.Now:HH:mm:ss} request={Interlocked.Increment(ref _galleryRequests)}; transport={transport}; category={Text(root,"category")}; op={Text(root,"op")}; orientation={Text(root,"orientation")}; status={result.Status}; body="+
                        JsonSerializer.Serialize(result.Body is Tab5RpcDataBody data?data.Metadata:result.Body,JsonDefaults.Options);
                }
                else if(Text(root,"kind")=="runtime-diagnostics")result=ReceiveRuntimeDiagnostics(root,id,transport);
                else if(Text(root,"kind")=="boot-verify")result=ReceiveBootProbe(root,id,transport);
                else if(Text(root,"kind")=="ota-control")result=ReceiveRemoteOta(root);
                else if(Text(root,"kind")=="display-settings")result=ReceiveDisplaySettings(root);
                else if(Text(root,"kind")=="agenda")result=AgendaStore.Shared.Rpc(root);
                else if(Text(root,"kind")=="wifi-unlock")result=await WifiUnlock.HandleAsync(root,pair,transport,_session,token);
                // Optional Mac host-side USB/BLE intent protocol. Windows keeps
                // its existing PIN/HID path and never interprets this as a PIN grant.
                else if(Text(root,"kind")=="host-unlock")result=(409,new{error="host_unlock_unsupported",unlocked=false});
                else if(Text(root,"kind")=="unlock-pin") {
                    Tab5PinBroker broker;lock(_rpcLock)broker=_pinBroker??=new(_pinStore);
                    result=broker.Handle(root,pair,transport);
                }
                else if(Text(root,"kind")=="computer-control") {
                    result=await ComputerControl.HandleAsync(root,token);
                    if(result.Status==200&&Text(root,"op")=="status"&&Tab5UnlockDiagnostic.TryReadHistory(root,out string history))
                        _unlockHistory=$"解锁记录（设备本次启动，最近 8 次；{DateTimeOffset.Now:HH:mm:ss} 收到）：\n"+history;
                }
                else if(Text(root,"kind")=="desktop")result=_voice is Tab5VoiceHost host&&host.Busy
                    ?(409,new{error="voice_busy"}):await QuickConsole.HandleAsync(root,token,Tab5CodexDeliveryReceipt.Digest(id+":"+pair.Key));
                else if(Text(root,"kind")=="benchmark")result=Tab5TransportBenchmark.Handle(root,opened.Data,binaryReply,bulkReply);
                else if(Text(root,"kind")=="voice") {
                    // Reuse the same voice session, replay checks and explicit
                    // review/send behavior. USB only changes its transport.
                    var voice=await VoiceAsync(id,nonce,Tab5Protocol.Proof(key,$"POST|/tab5/v1/voice|{id}|{nonce}|{digest}"),packet,token,compact:true,transport:transport);
                    if(voice.Status!=200||voice.Packet is null)result=(voice.Status,new{error="voice_rejected"});
                    else {using var decoded=JsonDocument.Parse(Tab5Protocol.Decrypt(key,nonce,voice.Packet));result=(200,decoded.RootElement.Clone());}
                }
                else if(Text(root,"kind")=="claude")result=await Task.Run(()=>ClaudeReplies.Handle(root),token);
                else if(Text(root,"kind")=="codex") {
                    string op=Text(root,"op");
                    // Same authenticated payload and journal as LAN, no duplicate
                    // sending implementation and no cross-link automatic retry.
                    string legacyProof=Tab5Protocol.Proof(key,$"POST|{id}|{nonce}|{digest}");
                    result=await SubmitCodexAsync(id,nonce,legacyProof,packet,token,op is "read" or "read-ack" or "draft-load" or "receipt",rpcEnvelope:true);
                } else result=(400,new{error="invalid_operation"});
            }catch(Exception ex) when(ex is JsonException or FormatException or InvalidOperationException or ArgumentException) {
                result=(400,new{error="invalid_request"});
            }
            if(streamReply&&result.Status==200&&result.Body is Tab5RpcDataBody streamData)
                return(200,Tab5GalleryStream.Encode(streamData,key,nonce));
            byte[] response=result.Body is Tab5RpcDataBody raw?
                Tab5RpcBinary.Pack(JsonSerializer.SerializeToUtf8Bytes(new{status=result.Status,body=raw.Metadata},JsonDefaults.Options),raw.Data.Span,bulk:bulkReply):
                JsonSerializer.SerializeToUtf8Bytes(new{status=result.Status,body=result.Body},galleryReply?Tab5ArtGuides.WireOptions:JsonDefaults.Options);
            int maximum=bulkReply?Tab5RpcBinary.MailboxMaximum:Tab5Protocol.MaximumFrame;
            if(response.Length>maximum-28)response=JsonSerializer.SerializeToUtf8Bytes(new{status=413,body=new{error="response_too_large"}});
            if(binaryReply&&result.Body is not Tab5RpcDataBody)response=Tab5RpcBinary.Encode(response);
            return(200,Tab5Protocol.Encrypt(key,nonce,response,maximum));
        }finally{lock(_lifecycle)_rpcRequests--;}
    }
    private static string Text(JsonElement root,string key)=>root.TryGetProperty(key,out var v)&&v.ValueKind==JsonValueKind.String?v.GetString()!:"";
    private (int Status,object Body) RpcOta(JsonElement root,string transport,bool binaryReply,bool bulkReply)
    {
        lock(_lifecycle) {
        var offer=Volatile.Read(ref _ota);
        if(offer is null||Text(root,"sha256")!=offer.Sha256||Text(root,"offerId")!=offer.OfferId)return(404,new{error="offer_changed"});
        if(!root.TryGetProperty("offset",out var o)||!o.TryGetInt32(out int offset)||!root.TryGetProperty("count",out var c)||!c.TryGetInt32(out int count)||
            offset<0||count<1||count>(bulkReply?Tab5RpcBinary.BulkData:transport=="USB"?16384:8192)||offset>offer.Image.Length-count)return(400,new{error="invalid_range"});
        // Keep removal/restart disabled between chunks. A lost device releases
        // the lease after 90 seconds; each authenticated chunk renews it.
        bool probe=Text(root,"kind")=="ota_probe";
        if(probe&&transport!="BLE")return(400,new{error="probe_requires_ble"});
        long now=Environment.TickCount64;
        if(!probe) {
            if(_otaDelivery is not {} delivery||delivery.StopRequested||!ReferenceEquals(offer,delivery.Image))return(404,new{error="offer_changed"});
            BeginOtaDelivery(delivery);delivery.Committed=delivery.DataStarted=true;
            if(offset+count==offer.Image.Length)ReleaseOtaFinal(delivery,now);
            if(now>=Interlocked.Read(ref _rpcOtaUntil)){
                Interlocked.Exchange(ref _usbRpcGateWaitMs,0);Interlocked.Exchange(ref _usbRpcGateWaitPeakMs,0);
            }
            Interlocked.Exchange(ref _rpcOtaUntil,now+90000);
            _otaTransferDiagnostic=$"{transport}；已提供：{offset+count}/{offer.Image.Length}；等待设备校验";
        }
        return(200,binaryReply?Tab5OtaCompression.Range(offer.Image.AsMemory(offset,count),offset,
            bulkReply&&Text(root,"acceptEncoding")=="zlib"):new{offset,data=Convert.ToBase64String(offer.Image,offset,count)});
        }
    }
    private (int Status,object Body) RpcImage(JsonElement root,string device,ReadOnlyMemory<byte> raw)
    {
        string task=Text(root,"taskId"),id=Text(root,"requestId"),sha=Text(root,"sha256");
        string client=Text(root,"client");if(client.Length==0)client="codex";
        if(client is not ("codex" or "claude"))return(400,new{error="invalid_client"});
        if(!Guid.TryParse(task,out _)||!Guid.TryParse(id,out _)||sha.Length!=64||sha.Any(c=>!char.IsAsciiHexDigit(c))||
            !root.TryGetProperty("size",out var s)||!s.TryGetInt32(out int size)||size is <1 or >2097152||
            !root.TryGetProperty("offset",out var o)||!o.TryGetInt32(out int offset))return(400,new{error="invalid_image"});
        ReadOnlySpan<byte> chunk=raw.IsEmpty?Convert.FromBase64String(Text(root,"data")):raw.Span;
        if(chunk.Length<1||chunk.Length>(raw.IsEmpty?8192:Tab5RpcBinary.BulkData)||offset<0||offset>size-chunk.Length)return(400,new{error="invalid_range"});
        lock(_rpcLock) {
            if(_rpcImage is {} stale&&Environment.TickCount64-stale.Touched>90000)_rpcImage=null;
            var image=_rpcImage;
            if(offset==0&&(image is null||image.Device!=device||image.Task!=task||image.Id!=id||image.Client!=client))
                image=_rpcImage=new(device,task,id,size,sha,client);
            if(image is null||image.Device!=device||image.Task!=task||image.Id!=id||image.Client!=client||image.Bytes.Length!=size||image.Sha!=sha)
                return(409,new{error="image_transfer_changed"});
            if(offset==image.Received){chunk.CopyTo(image.Bytes.AsSpan(offset));image.Received+=chunk.Length;}
            else if(offset+chunk.Length>image.Received||!image.Bytes.AsSpan(offset,chunk.Length).SequenceEqual(chunk))return(409,new{error="image_offset"});
            image.Touched=Environment.TickCount64;
            if(offset+chunk.Length<size)return(200,new{offset=offset+chunk.Length});
            if(!Convert.ToHexString(SHA256.HashData(image.Bytes)).Equals(sha,StringComparison.OrdinalIgnoreCase)){_rpcImage=null;return(400,new{error="image_hash"});}
            // Existing decoder, pixel limits, device/task ownership and encrypted
            // on-disk storage remain authoritative. Repeated final chunks use its
            // existing image ID/content check and cannot duplicate an attachment.
            return client=="claude"?ClaudeWorkspace.Upload(device,task,id,image.Bytes):_codexTasks.UploadImage(device,task,id,Convert.ToBase64String(image.Bytes));
        }
    }
}
