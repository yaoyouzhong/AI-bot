using System.Text.Json;

namespace AIBotBridge;

internal sealed partial class Tab5Service
{
    private readonly AntigravityTab5ReviewedShare _reviewedAntigravity = new();

    private readonly object _reviewedLanGate = new();
    private long _reviewedLanGeneration;
    private Tab5Pairing? _reviewedWifiPair;
    private long _reviewedWifiAt;
    // Only authenticated device intent. No source discovery or provider call.
    private sealed record ReadRequest(Tab5Pairing Pair,string Registration,long LanGeneration,long Revocation,long Created,int Page)
    {
        internal string Transport="Wi-Fi";
        internal long LinkEpoch;
        internal long LastRead=Created;
        internal bool Lazy,Grouped;
        internal GeminiHeading[] Headings=[];
        internal AntigravitySessionChoice[] FocusMenu=[];
        internal string? FocusShare;
        internal AntigravitySessionChoice? Target;
        internal string ReplyState="readonly";
        internal AntigravityTab5ReviewedShare.Selection? Selection;
        internal readonly SemaphoreSlim Selected=new(0,1);
    }
    private long _reviewedRequestRevocation;
    private ReadRequest? _readRequest;
    private bool _readRequestTaken,_readRequestGranted;
    private ReadRequest? _reviewedGrantRequest;
    private long _lastReadRequest=-1;
    private Tab5Pairing? _lastReadPair;
    private const long RequestQueueMilliseconds=120000,RequestThrottleMilliseconds=10000;
    internal Func<long> ReviewedRequestClock {get;set;}=()=>Environment.TickCount64;
    internal Func<long> ReviewedWifiClock {get;set;}=()=>Environment.TickCount64;
    internal Func<long> ReviewedWallClock { get; set; } = () => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    private sealed record ReviewedBinding(Tab5Pairing Pair, string Registration, long StatusGeneration, long LanGeneration)
    {
        internal string Key => $"{Registration.Length}:{Registration}|{StatusGeneration}|{LanGeneration}";
    }
    private sealed record ReviewedRecipient(object Owner, ReviewedBinding Binding);

    // This independent LAN epoch changes only when the actual binding changes;
    // never perturb the general status/telemetry generation or other clients.
    private long ReviewedLanGeneration() { lock (_reviewedLanGate) return _reviewedLanGeneration; }
    private void ReviewedLanBindingChangedLocked()
    {
        _reviewedLanGeneration++;
        _reviewedWifiPair = null; _reviewedWifiAt = 0;
        _reviewedAntigravity.RevokeAll();ClearReadRequestLocked();
    }
    private void ObserveReviewedWifi(Tab5Pairing pair, long generation)
    {
        lock (_reviewedLanGate)
            if (_reviewedLanGeneration == generation && _host is not null && _port > 0 && ReferenceEquals(_store.Current, pair))
            {
                long now=ReviewedWifiClock();
                if(!ReferenceEquals(_reviewedWifiPair,pair)||!WifiBridgeReady(now,_reviewedWifiAt)){
                    // Even when nobody observed the intervening disconnect,
                    // the returning status heartbeat cannot revive a grant
                    // or a previously opened recipient confirmation.
                    if(_readRequest is not {Transport:"USB" or "BLE"}){
                        if(_reviewedWifiPair is not null)_reviewedLanGeneration++;
                        _reviewedAntigravity.RevokeAll();ClearReadRequestLocked();
                    }
                }
                _reviewedWifiPair = pair;
                _reviewedWifiAt = now;
            }
    }

    // A mailbox heartbeat is recorded only after the current paired host has
    // confirmed status. Do not grant USB or BLE on the strength of a LAN poll.
    private sealed record MailboxProof(Tab5Pairing Pair,long At,long Epoch);
    private volatile MailboxProof? _reviewedUsb,_reviewedBle;
    private long _mailboxEpoch;
    internal void ObserveReviewedMailbox(string link,Tab5Pairing? pair)
    {
        long now=ReviewedWifiClock();
        var prior=link=="USB"?_reviewedUsb:_reviewedBle;
        MailboxProof? proof=pair is null?null:new(pair,now,
            prior is not null&&ReferenceEquals(prior.Pair,pair)&&WifiBridgeReady(now,prior.At)
                ?prior.Epoch:Interlocked.Increment(ref _mailboxEpoch));
        if(link=="USB")_reviewedUsb=proof;
        else if(link=="BLE")_reviewedBle=proof;
    }

    private long LinkEpochLocked(Tab5Pairing pair,string transport)
    {
        if(transport=="Wi-Fi")return _host is not null&&_port>0&&ReferenceEquals(_reviewedWifiPair,pair)&&
            WifiBridgeReady(ReviewedWifiClock(),_reviewedWifiAt)?_reviewedLanGeneration:-1;
        var proof=transport switch {"USB" when !_usbAuthenticationRejected=>_reviewedUsb,"BLE"=>_reviewedBle,_=>null};
        return proof is not null&&ReferenceEquals(proof.Pair,pair)&&WifiBridgeReady(ReviewedWifiClock(),proof.At)?proof.Epoch:-1;
    }

    private string? ReadRegistrationLocked(Tab5Pairing? pair,string transport,long epoch)
    {
        if(pair is null||!ReferenceEquals(_store.Current,pair)||epoch<0||LinkEpochLocked(pair,transport)!=epoch)return null;
        var registration=AntigravityRegistration(pair);
        return string.IsNullOrEmpty(registration)?null:registration;
    }
    private void ClearReadRequestLocked(){_readRequest=null;_readRequestTaken=_readRequestGranted=false;_reviewedGrantRequest=null;}
    private bool RequestCurrentLocked(ReadRequest request,bool requireTaken)
    {
        long now=ReviewedRequestClock();
        return ReferenceEquals(_readRequest,request)&&(!requireTaken||_readRequestTaken)&&
            request.LanGeneration==_reviewedLanGeneration&&request.Revocation==Interlocked.Read(ref _reviewedRequestRevocation)&&ReadRegistrationLocked(request.Pair,request.Transport,request.LinkEpoch)==request.Registration&&
            request.Revocation==Interlocked.Read(ref _reviewedRequestRevocation)&&now>=request.Created&&(_readRequestGranted||now-request.Created<RequestQueueMilliseconds);
    }
    private bool QueueReadRequest(Tab5Pairing pair,string transport,bool grouped)
    {
        lock(_reviewedLanGate){
            long revocation=Interlocked.Read(ref _reviewedRequestRevocation);
            long epoch=LinkEpochLocked(pair,transport);
            var registration=ReadRegistrationLocked(pair,transport,epoch);if(registration is null)return false;
            bool switched=_readRequest is {} old&&(old.Transport!=transport||old.LinkEpoch!=epoch);
            if(switched){_reviewedAntigravity.RevokeAll();ClearReadRequestLocked();}
            if(_readRequest is {} previous){
                if(RequestCurrentLocked(previous,false)&&!_readRequestGranted)return previous.Grouped==grouped; // one in-flight read
                if(!RequestCurrentLocked(previous,false)){_reviewedAntigravity.RevokeAll();ClearReadRequestLocked();}
            }
            long now=ReviewedRequestClock();
            // Completed pages can advance immediately. Coalesce pending reads above.
            bool advance=_readRequest?.Lazy==true&&_readRequestGranted;
            if(now<0||(!switched&&!advance&&ReferenceEquals(_lastReadPair,pair)&&_lastReadRequest>=0&&
                (now<_lastReadRequest||now-_lastReadRequest<RequestThrottleMilliseconds)))return false;
            int page=!grouped&&_readRequestGranted&&_readRequest is {Grouped:false} prior?prior.Page+1:0;
            _reviewedAntigravity.RevokeAll();ClearReadRequestLocked();
            _readRequest=new(pair,registration,_reviewedLanGeneration,revocation,now,page){Transport=transport,LinkEpoch=epoch,Grouped=grouped};_readRequestTaken=false;
            _lastReadPair=pair;_lastReadRequest=now;
            if(_geminiRequested.CurrentCount==0)_geminiRequested.Release();
            return true;
        }
    }
    internal object? TakeAntigravityReadRequest()
    {
        lock(_reviewedLanGate){
            if(_readRequest is not {} request)return null;
            if(!RequestCurrentLocked(request,false)){ClearReadRequestLocked();return null;}
            if(_readRequestTaken)return null;
            _readRequestTaken=true;return request;
        }
    }
    internal bool AntigravityReadRequestCurrent(object ticket)
    {
        lock(_reviewedLanGate)return ticket is ReadRequest request&&RequestCurrentLocked(request,true);
    }
    internal void EndAntigravityReadRequest(object ticket)
    {
        lock(_reviewedLanGate)if(ReferenceEquals(_readRequest,ticket)){ClearReadRequestLocked();_reviewedAntigravity.RevokeAll();}
    }
    internal bool ShareAntigravityRequestedStatus(object owner,AntigravitySessionState state,bool begin,object ticket)
    {
        long previous=_antigravityShare.Generation;
        bool success=false;
        lock(_reviewedLanGate){
            if(ticket is ReadRequest request&&RequestCurrentLocked(request,true)){
                long now=PublicationClock();
                success=begin?_antigravityShare.Begin(owner,request.Pair,request.Registration,state,now):
                    _antigravityShare.Observe(owner,request.Pair,request.Registration,state,now);
                if(!RequestCurrentLocked(request,true)){_antigravityShare.Clear(owner);success=false;}
            }else _antigravityShare.Clear(owner);
        }
        if(_antigravityShare.Generation!=previous)Republish();
        return success;
    }
    private void RevokeReviewedAndRequests()
    {
        // Registry change notifications may already hold the registry lock.
        // Never acquire the LAN gate from that callback: invalidate by epoch
        // first, then revoke the independent immutable-history lease.
        Interlocked.Increment(ref _reviewedRequestRevocation);
        _geminiIndex=null;
        _reviewedAntigravity.RevokeAll();
    }

    // Called with the independent LAN lock to capture/verify the exact recipient.
    private ReviewedBinding? ReviewedBindingLocked(Tab5Pairing? pair, object? owner = null)
    {
        var request=owner is null?_reviewedGrantRequest:owner as ReadRequest;
        var registration=ReadRegistrationLocked(pair,request?.Transport??"Wi-Fi",request?.LinkEpoch??_reviewedLanGeneration);
        if(registration is null||pair is null)return null;
        var tick = PublicationClock();
        var status = _antigravityShare.Capture(pair, registration, tick);
        if (registration is null || status.Summary?.State != "connected" ||
            owner is not null && _antigravityShare.ConnectedGeneration(owner, pair, registration, tick) != status.Generation) return null;
        return new(pair, registration, status.Generation, _reviewedLanGeneration);
    }

    internal object? CaptureAntigravityPreviewRecipient(object owner)
    {
        lock (_reviewedLanGate)
            return ReviewedBindingLocked(_store.Current, owner) is { } binding ? new ReviewedRecipient(owner, binding) : null;
    }

    internal bool ShareAntigravityPreview(object owner, AntigravityApprovedPreview preview, object recipient) =>
        ShareAntigravityHistory(owner, new[] { preview }, recipient);

    internal bool ShareAntigravityHistory(object owner, IReadOnlyList<AntigravityApprovedPreview> snapshots, object recipient,string? projectTitle=null,object? readRequest=null)
    {
        lock (_reviewedLanGate)
        {
            if((projectTitle is null)!=(readRequest is null) ||
                readRequest is not null && (readRequest is not ReadRequest request || !RequestCurrentLocked(request,true)))return false;
            var binding = ReviewedBindingLocked(_store.Current, owner);
            // This token was captured BEFORE the local confirmation modal. A
            // changed pair/status owner/registration/LAN connection cannot
            // inherit approval intended for a different recipient.
            if (recipient is not ReviewedRecipient selected || !ReferenceEquals(selected.Owner, owner) ||
                binding is null || !ReferenceEquals(binding.Pair, selected.Binding.Pair) || binding.Key != selected.Binding.Key)
                return false;
            long wall = ReviewedWallClock();
            if (wall < 0 || wall > long.MaxValue - 1000) return false;
            // Device issuedAt may have only second-level precision: reject any
            // request timestamp from the same or an earlier second as approval.
            long notBefore = (wall / 1000 + 1) * 1000;
            if (!_reviewedAntigravity.Begin(owner, binding.Pair, binding.Key, connected: true,
                    snapshots, PublicationClock(), notBefore,projectTitle)) return false;
            var confirmed = ReviewedBindingLocked(_store.Current, owner);
            if (confirmed is null || !ReferenceEquals(confirmed.Pair, binding.Pair) || confirmed.Key != binding.Key ||
                readRequest is ReadRequest selectedRequest&&!RequestCurrentLocked(selectedRequest,true))
            { _reviewedAntigravity.Revoke(owner); return false; }
            _reviewedGrantRequest=readRequest as ReadRequest;
            if(_reviewedGrantRequest is not null)_readRequestGranted=true;
            return true;
        }
    }

    internal bool ObserveAntigravityPreview(object owner, bool connected)
    {
        lock (_reviewedLanGate)
        {
            if(_reviewedGrantRequest is {} request&&!RequestCurrentLocked(request,true)){
                _reviewedAntigravity.RevokeAll();ClearReadRequestLocked();return false;
            }
            var binding = ReviewedBindingLocked(_store.Current, owner);
            return _reviewedAntigravity.Observe(owner, binding?.Pair, binding?.Key, connected, PublicationClock());
        }
    }

    internal void StopAntigravityPreview(object owner) => _reviewedAntigravity.Revoke(owner);

    private bool ReviewedDeliveryCurrent(Tab5Pairing pair, string share,long revision)
    {
        lock (_reviewedLanGate)
        {
            if(_reviewedGrantRequest is {} request&&!RequestCurrentLocked(request,true)){
                _reviewedAntigravity.RevokeAll();ClearReadRequestLocked();return false;
            }
            var binding = ReviewedBindingLocked(pair);
            return _reviewedAntigravity.IsCurrent(binding?.Pair, binding?.Key, share, PublicationClock()) && revision==_reviewedAntigravity.Revision;
        }
    }

    internal Func<AntigravitySessionChoice,bool> GeminiCanReply {get;set;}=choice=>GeminiDesktop.Local.CanReply(choice);
    internal Func<Guid,string?,Func<bool>?,Task<string>> GeminiExchange {get;set;}=GeminiDesktop.ReplyAsync;

    private bool CurrentReplyLocked(ReadRequest request,Tab5Pairing pair,string share,string id,string snapshot,long issued)=>
        ReferenceEquals(request,_reviewedGrantRequest)&&RequestCurrentLocked(request,true)&&
        ReviewedBindingLocked(pair,request) is {} current &&
        _reviewedAntigravity.CanLease(pair,current.Key,share,id,snapshot,PublicationClock(),issued);

    private async Task DeliverGeminiAsync(ReadRequest request,AntigravitySessionChoice target,
        string share,string id,string snapshot,long issued,string text)
    {
        bool Current(){
            lock(_reviewedLanGate)return ReferenceEquals(target,request.Target)&&request.ReplyState=="pending"&&
                ReviewedWallClock()-issued is >=-2000 and <=6000 &&
                CurrentReplyLocked(request,request.Pair,share,id,snapshot,issued);
        }
        string outcome="unknown";
        try {
            if(!Current()||!GeminiCanReply(target)){outcome="failed";return;}
            outcome=await GeminiExchange(Guid.ParseExact(target.Id[4..],"D"),text,Current);
        }
        finally {
            lock(_reviewedLanGate)
                if(ReferenceEquals(request.Target,target)&&request.ReplyState=="pending"&&
                    CurrentReplyLocked(request,request.Pair,share,id,snapshot,issued))request.ReplyState=outcome;
        }
    }

    private (int Status, byte[]? Packet) ReadReviewedAntigravity(JsonElement root, Tab5Pairing pair, byte[] key,
        string nonce, string transport, Action<Func<bool>>? deliveryGuard, CancellationToken token)
    {
        long revision=_reviewedAntigravity.Revision;
        if (transport is not ("Wi-Fi" or "USB" or "BLE") || deliveryGuard is null)
            return Reply(403, new { error = "review_transport_required" });

        bool replying=Text(root,"kind")=="gemini-reply";
        string op = Text(root, "op");
        if(replying && op is not ("lease" or "send"))return Reply(400,new{error="invalid_reply"});
        bool detailLease = op == "lease" && (root.TryGetProperty("id", out _) || root.TryGetProperty("snapshot", out _));
        string[] allowed = replying && op=="send" ? ["kind","v","op","session","issuedAt","share","id","snapshot","message"] :
            replying && !detailLease ? [] : op is "list" or "project-list" or "catalog" or "projects" ? ["kind", "v", "op", "session", "issuedAt"] :
            op is "directory" or "row" ? ["kind","v","op","session","issuedAt","share","offset"] :
            op == "history" ? ["kind", "v", "op", "session", "issuedAt", "share", "id", "snapshot", "turn", "page"] :
            op == "select" || detailLease ? ["kind", "v", "op", "session", "issuedAt", "share", "id", "snapshot"] :
            op == "lease" ? ["kind", "v", "op", "session", "issuedAt", "share"] : [];
        var fields = root.EnumerateObject().Select(item => item.Name).ToArray();
        if (allowed.Length == 0 || fields.Length != allowed.Length ||
            !fields.OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(allowed.OrderBy(x => x, StringComparer.Ordinal)) ||
            !root.GetProperty("v").TryGetInt32(out int version) || version != AntigravityTab5ReviewedShare.ProtocolVersion)
            return Reply(400, new { error = "invalid_review_read" });

        // In addition to the generic RPC session, time and replay checks,
        // reject queued requests that could disclose a newer local grant.
        long now = ReviewedWallClock();
        if (!root.GetProperty("issuedAt").TryGetInt64(out long issued) || issued < now - 6000 || issued > now + 2000)
            return Reply(409, new { error = "review_request_expired" });

#if AIBOT_LOCAL_DEVELOPMENT
        // Timings for paired navigation tests. Never log IDs, labels, payloads or text.
        if(op is "projects" or "directory" or "row" or "history")
            Tab5LocalDiagnostics.Write($"GEMINI_NAV operation={op} transport={transport}");
#endif
        if(op is "catalog" or "projects"){
            token.ThrowIfCancellationRequested();
            return QueueReadRequest(pair,transport,op=="projects")?Reply(202,new{v=2,pending=true}):Reply(403,new{error="review_unavailable"});
        }

        ReviewedBinding? binding;
        lock (_reviewedLanGate)
        {
            // Manual desktop grants remain Wi-Fi only. Automatic catalogs
            // pin all list, history, lease and send operations to one link.
            if ((_reviewedGrantRequest?.Transport??"Wi-Fi")!=transport)
                return Reply(403,new{error="review_unavailable"});
            binding=ReviewedBindingLocked(pair);
        }
        long tick = PublicationClock();
        if (op is "list" or "project-list" or "directory" or "row")
        {
            var catalog = _reviewedAntigravity.ReadCatalog(binding?.Pair, binding?.Key, tick, issued);
            if (catalog is null || op=="project-list" && catalog.Project is null) return Reply(403, new { error = "review_unavailable" });
            if(op is "directory" or "row")
            {
                lock(_reviewedLanGate)
                {
                    if(_reviewedGrantRequest is not {Grouped:true,Lazy:true} menu || !RequestCurrentLocked(menu,true) ||
                       catalog.Project is null || Text(root,"share")!=catalog.Share ||
                       root.GetProperty("offset").ValueKind!=JsonValueKind.Number ||
                       !root.GetProperty("offset").TryGetInt32(out var offset) || offset<0 || offset>=menu.Headings.Length)
                        return Reply(403,new{error="review_unavailable"});
                    if(op=="directory"){
                        // Titles only, from this grant's immutable App index. Never resolve a path from the device.
                        menu.FocusShare=catalog.Share;
                        var entries=menu.Headings.Skip(offset).Take(8).ToArray();
                        while(entries.Length>1 && JsonSerializer.SerializeToUtf8Bytes(entries,JsonDefaults.Options).Length>3800)
                            entries=entries[..^1];
                        return Reply(200,new{v=2,share=catalog.Share,offset,total=menu.Headings.Length,entries},catalog.Share);
                    }
                    var aliases=_reviewedAntigravity.ProjectRows(catalog);
                    if(aliases is null||offset>=aliases.Length)return Reply(403,new{error="review_unavailable"});
                    return Reply(200,new{v=2,share=catalog.Share,project=catalog.Project,sessions=new[]{aliases[offset]}},catalog.Share);
                }
            }
            if(op=="project-list")
            {
                var rows=_reviewedAntigravity.ProjectRows(catalog);
                if(rows is null)return Reply(403,new{error="review_unavailable"});
                lock(_reviewedLanGate)if(_reviewedGrantRequest?.Grouped==true)
                    rows=catalog.Sessions.Count>0?catalog.Sessions.Cast<object>().ToArray():rows.Take(1).ToArray();
                return Reply(200,new {v=2,share=catalog.Share,project=catalog.Project,sessions=rows},catalog.Share);
            }
            lock(_reviewedLanGate)if(_reviewedGrantRequest?.Lazy==true)return Reply(400,new{error="invalid_review_read"});
            return Reply(200, new { v = 2, share = catalog.Share, sessions = catalog.Sessions }, catalog.Share);
        }

        static bool Alias(string value) => value.Length == 32 && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
        string share = Text(root, "share");
        string? id = op is "history" or "select" || detailLease || replying ? Text(root, "id") : null;
        string? snapshot = op is "history" or "select" || detailLease || replying ? Text(root, "snapshot") : null;
        if (!Alias(share) || id is not null && !Alias(id) || snapshot is not null && !Alias(snapshot))
            return Reply(400, new { error = "invalid_review_read" });

        if(replying)
        {
            string? text=op=="send"?Text(root,"message"):null;
            if(text!=null&&!GeminiChannel.Valid(text))return Reply(400,new{error="invalid_message"});
            token.ThrowIfCancellationRequested();
            string state;
            lock(_reviewedLanGate)
            {
                if(_reviewedGrantRequest is not {Lazy:true} request ||
                   request.Transport!=transport||!CurrentReplyLocked(request,pair,share,id!,snapshot!,issued))
                    return Reply(403,new{error="review_unavailable"});
                if(text!=null && request is {ReplyState:"ready",Target:{} target})
                {
                    // Reserve exactly once before dispatch, even when the HTTP reply is lost.
                    request.ReplyState="pending";
                    _=Task.Run(()=>DeliverGeminiAsync(request,target,share,id!,snapshot!,issued,text));
                }
                state=request.ReplyState;
            }
            return Reply(200,new{v=2,share,id,snapshot,reply=state},share);
        }

        if(op=="select")
        {
            token.ThrowIfCancellationRequested();
            lock(_reviewedLanGate)
            {
                if(_reviewedGrantRequest is not {Lazy:true} request || !RequestCurrentLocked(request,true) ||
                   ReviewedBindingLocked(pair,request) is not {} current || binding!=current ||
                   _reviewedAntigravity.Select(request,pair,current.Key,share,id!,snapshot!,PublicationClock(),issued) is not {} selection)
                    return Reply(403,new{error="review_unavailable"});
                request.Target=null;
                request.ReplyState="readonly";
                request.Selection=selection;
                if(request.Selected.CurrentCount==0)request.Selected.Release();
                Interlocked.Exchange(ref request.LastRead,ReviewedRequestClock());
            }
            return Reply(202,new{v=2,pending=true});
        }

        if (op == "lease")
        {
            // Only echoes opaque current grant/selection tokens. This check
            // cannot renew local consent, discover sessions or read history.
            if (!_reviewedAntigravity.CanLease(binding?.Pair, binding?.Key, share, id, snapshot, tick, issued))
                return Reply(403, new { error = "review_unavailable" });
            return id is null ? Reply(200, new { v = 2, share }, share)
                : Reply(200, new { v = 2, share, id, snapshot }, share);
        }

        if (!root.GetProperty("turn").TryGetInt32(out int turn) || turn < 0 || turn >= AntigravityTab5ReviewedShare.MaximumMessages ||
            !root.GetProperty("page").TryGetInt32(out int page) || page < 0 || page >= AntigravityTab5ReviewedShare.MaximumPages)
            return Reply(400, new { error = "invalid_review_read" });
        var history = _reviewedAntigravity.ReadHistory(binding?.Pair, binding?.Key, share, id!, snapshot!, turn, page, tick, issued);
        if (history is null) return Reply(403, new { error = "review_unavailable" });
        return Reply(200, new { v = 2, share = history.Share, id = history.Id, snapshot = history.Snapshot,
            turn = history.Turn, turnCount = history.TurnCount, page = history.Page, pageCount = history.PageCount, entries = history.Entries }, history.Share);

        (int Status, byte[]? Packet) Reply(int code, object body, string? grant = null)
        {
            token.ThrowIfCancellationRequested();
            if (grant is not null && !ReviewedDeliveryCurrent(pair, grant,revision)) return (401, null);
            if(grant is not null)lock(_reviewedLanGate)
                if(_reviewedGrantRequest is {} current)Interlocked.Exchange(ref current.LastRead,ReviewedRequestClock());
            var bytes = JsonSerializer.SerializeToUtf8Bytes(new { status = code, body }, JsonDefaults.Options);
            if (bytes.Length > AntigravityTab5ReviewedShare.MaximumResponseBytes)
                return (401, null); // Defensive invariant: never return a partial reviewed excerpt.
            var encrypted = Tab5Protocol.Encrypt(key, nonce, bytes, Tab5Protocol.MaximumFrame);
            if (grant is not null)
            {
                if (!ReviewedDeliveryCurrent(pair, grant,revision)) return (401, null);
                // Check at HTTP submission or each physical mailbox write.
                deliveryGuard!(() => !token.IsCancellationRequested && ReviewedDeliveryCurrent(pair, grant,revision));
            }
            return (200, encrypted);
        }
    }
}
