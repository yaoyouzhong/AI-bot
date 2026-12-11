using System.Net;
using System.Security.Cryptography;
using System.Text.Json;

namespace AIBotBridge;

// Existing authenticated RPC middleware using synthetic pairing/status/approved
// content only. No sockets, device, installed CLI, session store or account.
internal static class AntigravityTab5ReviewedRpcSelfTest
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Antigravity reviewed RPC: " + message);
    }

    internal static void Run()
    {
        AntigravityTab5ReviewedShareSelfTest.Run();
        if (!AppPaths.IsPublicSelfTest) throw new InvalidOperationException("Requires isolated self-test profile.");
        var store = new Tab5PairingStore(Path.Combine(AppPaths.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "AI-bot", "synthetic-antigravity-reviewed-pair.dat"));
        var pair = store.Pair("001122334456", @"USB\REVIEWED-FIXTURE");
        using var tasks = new Tab5CodexTasks(new Tab5CodexDesktop("unused-antigravity-reviewed-fixture"), () => [], new Tab5CodexJournal());
        using var service = new Tab5Service(store, tasks, presentationOnly: true) { DiagnosticInputClock = () => 0 };
        long clock = 10000, wall = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 30000;
        service.PublicationClock = () => clock;
        service.ReviewedWallClock = () => wall;
        var now = DateTimeOffset.UtcNow;
        var snapshot = new StatusSnapshot(1, "12:00", now.ToUnixTimeSeconds(), 0, now, new("idle", null), new("idle", null));
        service.SetBinding(new LanPairing(IPAddress.Parse("192.0.2.10"), 8765, "fixture"));
        string? registration = "synthetic-registration";
        service.AntigravityRegistryAllows = id => id == pair.DeviceId ? registration : null;
        service.ActivitySourceEnabled = true;
        service.Publish(snapshot);
        using var initial = JsonDocument.Parse(service.CurrentFrame!);
        string session = initial.RootElement.GetProperty("session").GetString()!;
        byte[] key = Convert.FromBase64String(pair.Key);
        var owner = new object();
        var preview = new AntigravityApprovedPreview("Reviewed fixture", [
            new("user", "Synthetic question", 0), new("assistant", "Reviewed synthetic answer", 0),
            new("user", "Second question", 1), new("assistant", new string('界', 2500), 1)], filtered:true, truncated:true);
        var secondPreview = new AntigravityApprovedPreview("Second reviewed conversation", [new("assistant","Second session text",0)]);
        var approved = new[] { preview, secondPreview };
        Check(service.CaptureAntigravityPreviewRecipient(owner) is null, "preview recipient available without authenticated live status consent");

        void ObserveLink()
        {
            // Direct in-process middleware, not a network request.
            string nonce = Guid.NewGuid().ToString("N");
            var response = service.Respond(pair.DeviceId, nonce, Tab5Protocol.Proof(key, "GET|" + pair.DeviceId + "|" + nonce));
            Check(response is not null, "synthetic authenticated status link");
        }
        void GrantStatus()
        {
            Check(service.ShareAntigravity(owner,AntigravitySessionState.Connected,begin:true), "current status consent");
            service.RefreshPublication(); ObserveLink();
        }
        bool Begin(bool advanceWall = true)
        {
            var recipient = service.CaptureAntigravityPreviewRecipient(owner);
            bool ok = recipient is not null && service.ShareAntigravityHistory(owner,approved,recipient);
            if (ok && advanceWall) wall = (wall / 1000 + 1) * 1000;
            return ok;
        }
        GrantStatus();

        Dictionary<string, object?> Request(string op) => new()
        {
            ["kind"] = "antigravity-read", ["v"] = 2, ["op"] = op,
            ["session"] = session, ["issuedAt"] = wall
        };

        (string Nonce, string Proof, byte[] Packet) Seal(Dictionary<string, object?> request)
        {
            string nonce = Guid.NewGuid().ToString("N");
            var packet = Tab5Protocol.Encrypt(key, nonce, JsonSerializer.SerializeToUtf8Bytes(request, JsonDefaults.Options));
            string digest = Convert.ToHexString(SHA256.HashData(packet)).ToLowerInvariant();
            return (nonce, Tab5Protocol.Proof(key, $"POST|/tab5/v1/rpc|{pair.DeviceId}|{nonce}|{digest}"), packet);
        }

        (int Status, JsonElement Body, Func<bool>? Delivery) Rpc(Dictionary<string, object?> request,
            string transport = "Wi-Fi", bool guard = true)
        {
            var sealedRequest = Seal(request);
            Func<bool>? delivery = null;
            var result = service.RpcAsync(pair.DeviceId, sealedRequest.Nonce, sealedRequest.Proof, sealedRequest.Packet,
                CancellationToken.None, transport: transport, reviewedDelivery: guard ? valid => delivery = valid : null)
                .GetAwaiter().GetResult();
            if (result.Status != 200 || result.Packet is null) return (result.Status, default, delivery);
            var clear = Tab5Protocol.Decrypt(key, sealedRequest.Nonce, result.Packet);
            Check(clear.Length <= AntigravityTab5ReviewedShare.MaximumResponseBytes, "decoded response bounds");
            using var doc = JsonDocument.Parse(clear);
            return (doc.RootElement.GetProperty("status").GetInt32(), doc.RootElement.GetProperty("body").Clone(), delivery);
        }

        Check(Rpc(Request("list")).Status == 403, "default-off list");
        var oldListRequest = Request("list");
        Check(Begin(advanceWall:false), "explicit reviewed preview rejected");
        Check(Rpc(Request("list")).Status == 403, "same-second request disclosed new grant");
        wall = (wall / 1000 + 1) * 1000;
        Check(Rpc(oldListRequest).Status == 403, "pre-approval list request disclosed newer choice");
        var list = Rpc(Request("list"));
        Check(list.Status == 200 && list.Delivery?.Invoke() == true, "authenticated list");
        Check(list.Body.EnumerateObject().Count() == 3 && list.Body.GetProperty("v").GetInt32() == 2, "list schema");
        string grant = list.Body.GetProperty("share").GetString()!;
        var entries = list.Body.GetProperty("sessions");
        Check(entries.GetArrayLength() == 2 && entries[0].EnumerateObject().Count() == 8
            && entries[0].GetProperty("title").GetString() == preview.Title
            && entries[0].GetProperty("turnCount").GetInt32() == 2
            && entries[0].GetProperty("messageCount").GetInt32() == 4
            && entries[0].GetProperty("filtered").GetBoolean() && entries[0].GetProperty("truncated").GetBoolean(),
            "only approved list and truthful history metadata");
        string alias = entries[0].GetProperty("id").GetString()!, revision = entries[0].GetProperty("snapshot").GetString()!;
        string alias2 = entries[1].GetProperty("id").GetString()!, revision2 = entries[1].GetProperty("snapshot").GetString()!;
        Dictionary<string, object?> History(string share, string id, string revision, int turn = 0, int page = 0)
        {
            var request = Request("history");
            request["share"] = share; request["id"] = id; request["snapshot"] = revision;
            request["turn"] = turn; request["page"] = page;
            return request;
        }
        Dictionary<string, object?> Lease(string share, string? id = null, string? revision = null)
        {
            var request = Request("lease"); request["share"] = share;
            if (id is not null) request["id"] = id;
            if (revision is not null) request["snapshot"] = revision;
            return request;
        }
        var history = Rpc(History(grant, alias, revision));
        Check(history.Status == 200 && history.Delivery?.Invoke() == true, "selected history");
        Check(history.Body.EnumerateObject().Count() == 9 && history.Body.GetProperty("share").GetString() == grant
            && history.Body.GetProperty("id").GetString() == alias && history.Body.GetProperty("snapshot").GetString() == revision
            && history.Body.GetProperty("turn").GetInt32() == 0 && history.Body.GetProperty("turnCount").GetInt32() == 2
            && history.Body.GetProperty("entries")[1].GetProperty("text").GetString() == "Reviewed synthetic answer", "exact selected turn");
        var nextTurn = Rpc(History(grant,alias,revision,1));
        Check(nextTurn.Status == 200 && nextTurn.Body.GetProperty("turn").GetInt32() == 1
            && nextTurn.Body.GetProperty("pageCount").GetInt32() > 1
            && nextTurn.Body.GetProperty("entries")[0].GetProperty("message").GetInt32() == 2, "actual logical next turn");
        var nextPage = Rpc(History(grant,alias,revision,1,1));
        Check(nextPage.Status==200&&nextPage.Body.GetProperty("page").GetInt32()==1
            &&nextPage.Body.GetProperty("pageCount").GetInt32()==nextTurn.Body.GetProperty("pageCount").GetInt32(), "intra-turn pagination");
        var switched=Rpc(History(grant,alias2,revision2));
        Check(switched.Status==200&&switched.Body.GetProperty("entries")[0].GetProperty("text").GetString()=="Second session text",
            "switch explicitly approved immutable session");
        var listLease=Rpc(Lease(grant));var detailLease=Rpc(Lease(grant,alias,revision));
        Check(listLease.Status==200&&listLease.Body.EnumerateObject().Count()==2&&listLease.Body.GetProperty("share").GetString()==grant
            &&detailLease.Status==200&&detailLease.Body.EnumerateObject().Count()==4&&detailLease.Body.GetProperty("snapshot").GetString()==revision,
            "authorization-only lease no private content");
        Check(Rpc(Lease(grant,alias,revision2)).Status==403 && Rpc(Lease(grant,alias)).Status==400,"wrong lease selection");
        Check(Rpc(History(grant, new string('0', 32),revision)).Status == 403 && Rpc(History(new string('0', 32), alias,revision)).Status == 403
            &&Rpc(History(grant,alias,revision2)).Status==403&&Rpc(History(grant,alias,revision,2)).Status==403,"wrong grant/alias/snapshot/turn");
        Check(Rpc(History(grant,alias,revision,0,999)).Status==403,"wrong page");
        Check(Rpc(Request("list"), "USB").Status == 403 && Rpc(Request("list"), "BLE").Status == 403, "queued transports fail closed");
        Check(Rpc(Request("list"), guard: false).Status == 403, "missing final delivery guard fail closed");
        Check(Rpc(Request("send")).Status == 400, "no mutating operation");
        var extra = History(grant,alias,revision); extra["message"] = "Never accepted";
        Check(Rpc(extra).Status == 400, "no extra or write fields");
        var old = Request("list"); old["issuedAt"] = wall - 7000;
        Check(Rpc(old).Status == 409, "stale read request");
        var future = Request("list"); future["v"] = 1;
        Check(Rpc(future).Status == 400, "v1 pilot must not masquerade as v2 history");

        var sealedRequest = Seal(Request("list"));
        var wrongPair = service.RpcAsync("ffffffffffff", sealedRequest.Nonce, sealedRequest.Proof, sealedRequest.Packet, CancellationToken.None,
            transport: "Wi-Fi", reviewedDelivery: _ => throw new Exception("unauthenticated delivery")).GetAwaiter().GetResult();
        Check(wrongPair.Status == 401 && wrongPair.Packet is null, "wrong device");
        var forged = service.RpcAsync(pair.DeviceId, sealedRequest.Nonce, new string('0',64), sealedRequest.Packet, CancellationToken.None,
            transport: "Wi-Fi", reviewedDelivery: _ => throw new Exception("unauthenticated delivery")).GetAwaiter().GetResult();
        Check(forged.Status == 401 && forged.Packet is null, "forged proof");
        var accepted = service.RpcAsync(pair.DeviceId, sealedRequest.Nonce, sealedRequest.Proof, sealedRequest.Packet, CancellationToken.None,
            transport: "Wi-Fi", reviewedDelivery: _ => { }).GetAwaiter().GetResult();
        Check(accepted.Status == 200 && accepted.Packet is not null, "fresh authenticated packet");
        var replay = service.RpcAsync(pair.DeviceId, sealedRequest.Nonce, sealedRequest.Proof, sealedRequest.Packet, CancellationToken.None,
            transport: "Wi-Fi", reviewedDelivery: _ => throw new Exception("replayed delivery")).GetAwaiter().GetResult();
        using (var replayBody = JsonDocument.Parse(Tab5Protocol.Decrypt(key, sealedRequest.Nonce, replay.Packet!)))
            Check(replayBody.RootElement.GetProperty("status").GetInt32() == 409, "nonce replay");

        string publicFrame = System.Text.Encoding.UTF8.GetString(service.CurrentFrame!);
        Check(!publicFrame.Contains(preview.Title) && !publicFrame.Contains("Reviewed synthetic answer")
            && !publicFrame.Contains(grant) && !publicFrame.Contains(alias), "history leaked into status");
        service.StopAntigravityPreview(owner);
        Check(history.Delivery?.Invoke() == false && list.Delivery?.Invoke() == false && detailLease.Delivery?.Invoke()==false
            && Rpc(Lease(grant)).Status==403 && Rpc(Request("list")).Status == 403,
            "revocation after encryption/before actual writer");
        Check(!service.ObserveAntigravityPreview(owner, true), "heartbeat revived revoked grant");
        Check(Begin(), "explicit new grant");
        var fresh = Rpc(Request("list"));
        Check(fresh.Body.GetProperty("share").GetString() != grant && Rpc(History(grant, alias,revision)).Status == 403, "old grant survived selection");
        Check(!service.ObserveAntigravityPreview(owner, false) && fresh.Delivery?.Invoke() == false, "connection loss");
        Check(Begin(), "explicit grant after disconnect");
        clock += AntigravityTab5ReviewedShare.FreshMilliseconds;
        Check(Rpc(Request("list")).Status == 403 && !service.ObserveAntigravityPreview(owner, true), "lease expiry");
        service.Publish(snapshot); GrantStatus();
        Check(Begin(), "explicit grant after expiry");
        registration = null;
        Check(Rpc(Request("list")).Status == 403, "registration removed");
        registration = "new-registration";
        Check(Rpc(Request("list")).Status == 403, "registration recreated cannot revive grant");
        GrantStatus();
        Check(Begin(), "new registration explicit grant");
        service.ActivitySourceEnabled = false;
        Check(Rpc(Request("list")).Status == 403, "activity disabled");
        service.ActivitySourceEnabled = true;
        Check(Rpc(Request("list")).Status == 403, "activity re-enable did not restore grant");
        GrantStatus();
        var statusToken = service.CaptureAntigravityPreviewRecipient(owner)!;
        service.StopAntigravityShare(owner); GrantStatus();
        Check(!service.ShareAntigravityPreview(owner,preview,statusToken), "revoked status modal approval reused");
        Check(Begin(), "new grant before pairing replacement");
        var pairLease = Rpc(Request("list"));
        var modalToken = service.CaptureAntigravityPreviewRecipient(owner)!;
        store.Pair(pair.DeviceId, @"USB\REVIEWED-REPLACEMENT");
        Check(pairLease.Delivery?.Invoke() == false && Rpc(Request("list")).Status == 403, "pair replacement revoked in-flight data");
        service.Publish(snapshot); GrantStatus();
        Check(Rpc(Request("list")).Status == 403 && !service.ObserveAntigravityPreview(owner, true)
            && !service.ShareAntigravityPreview(owner,preview,modalToken), "re-pair cannot inherit consent/modal approval");
        var lanToken = service.CaptureAntigravityPreviewRecipient(owner)!;
        service.SetBinding(null);
        service.SetBinding(new LanPairing(IPAddress.Parse("192.0.2.10"),8765,"fixture"));
        Check(service.CaptureAntigravityPreviewRecipient(owner) is null, "old Wi-Fi status inherited after LAN rebind");
        ObserveLink();
        Check(!service.ShareAntigravityPreview(owner,preview,lanToken), "LAN epoch modal approval reused");
        Check(Begin(), "new grant before listener loss");
        service.SetBinding(null);
        Check(Rpc(Request("list")).Status == 403 && !service.ObserveAntigravityPreview(owner,true), "listener loss");
        Console.WriteLine("ANTIGRAVITY_REVIEWED_RPC_SELF_TEST_OK authenticated Wi-Fi list/history only; stale/replay/wrong device/alias/transport/revoke; no public status");
    }
}
