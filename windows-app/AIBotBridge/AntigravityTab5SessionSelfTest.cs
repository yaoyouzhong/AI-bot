using System.Text.Json;
using System.Text.Json.Nodes;

namespace AIBotBridge;

internal static class AntigravityTab5SessionSelfTest
{
    private static void Check(bool pass,string detail){if(!pass)throw new InvalidOperationException("Antigravity TAB5 status: "+detail);}
    internal static void Run()
    {
        var share=new AntigravityTab5SessionShare();var owner=new object();var other=new object();var pairIdentity=new object();
        Check(share.Capture(pairIdentity,"registered",0).Summary is null,"default off");
        Check(!share.Begin(owner,pairIdentity,null,AntigravitySessionState.Connected,0),"unregistered target accepted");
        Check(!share.Begin(owner,pairIdentity,"registered",(AntigravitySessionState)123,0),"unknown enum invented");
        Check(share.Begin(owner,pairIdentity,"registered",AntigravitySessionState.Connecting,0),"explicit opt-in rejected");
        var first=share.Capture(pairIdentity,"registered",0);
        Check(first.Summary==new AntigravitySessionSummary("owned_cli_acp","connecting"),"invalid summary");
        Check(!share.Begin(other,pairIdentity,"registered",AntigravitySessionState.Connected,1)&&!share.Observe(other,pairIdentity,"registered",AntigravitySessionState.Connected,1),"other owner accepted");
        Check(share.Observe(owner,pairIdentity,"registered",AntigravitySessionState.Connected,1)&&share.Capture(pairIdentity,"registered",1).Generation!=first.Generation,"state change did not invalidate old publication");
        Check(share.Capture(pairIdentity,"registered",3001).Summary is null&&!share.Observe(owner,pairIdentity,"registered",AntigravitySessionState.Connected,3002),"expired observation revived without user opt-in");
        Check(share.Begin(owner,pairIdentity,"registered",AntigravitySessionState.Connected,3010),"re-opt-in failed");
        Check(share.Capture(pairIdentity,"replacement",3011).Summary is null,"registration replacement inherited consent");
        Check(share.Begin(owner,pairIdentity,"registered",AntigravitySessionState.Connected,3012),"re-opt-in failed");
        Check(share.Capture(new object(),"registered",3013).Summary is null,"pair replacement inherited consent");
        foreach(var state in Enum.GetValues<AntigravitySessionState>()){
            Check(share.Begin(owner,pairIdentity,"registered",state,4000),"supported state rejected");
            string raw=JsonSerializer.Serialize(share.Capture(pairIdentity,"registered",4000).Summary,Tab5Protocol.StatusJson);
            using var json=JsonDocument.Parse(raw);Check(json.RootElement.EnumerateObject().Count()==2&&json.RootElement.GetProperty("scope").GetString()=="owned_cli_acp"&&json.RootElement.GetProperty("state").GetString()==AntigravityTab5SessionShare.WireState(state),"summary contains extra data");
            share.Clear(owner);
        }

        // Real paired TAB5 publication path with a synthetic local lease, not a CLI or device connection.
        var store=new Tab5PairingStore();var pair=store.Pair("001122334455",@"USB\SYNTHETIC");
        using var tasks=new Tab5CodexTasks(new Tab5CodexDesktop("unused-antigravity-session-fixture"),()=>[],new Tab5CodexJournal());
        using var service=new Tab5Service(store,tasks,presentationOnly:true){DiagnosticInputClock=()=>0};
        long clock=10000;service.PublicationClock=()=>clock;
        var now=DateTimeOffset.UtcNow;
        var snapshot=new StatusSnapshot(1,"12:00",now.ToUnixTimeSeconds(),0,now,new("idle",null),new("idle",null));
        JsonObject Data(byte[] frame)=>JsonNode.Parse(frame)!["data"]!.AsObject();
        service.Publish(snapshot);Check(!Data(service.CurrentFrame!).ContainsKey("antigravitySession"),"default frame contains summary");
        Check(!service.ShareAntigravity(owner,AntigravitySessionState.Connected,true),"unregistered service opted in");
        var registry=new DeviceRegistryStore();var registration=DeviceRegistryStore.Create(HardwareKind.Tab5,"Synthetic TAB5",pair.DeviceId);
        registry.Add(registration);registry.Tab5ActivityBindingChanged+=service.RevokeAntigravityShare;
        service.AntigravityRegistryAllows=id=>registry.Snapshot.Devices.SingleOrDefault(d=>d.Kind==HardwareKind.Tab5&&d.Enabled&&d.HardwareId==id&&d.Sources.Contains("activity"))?.Id;
        Check(!service.ShareAntigravity(owner,AntigravitySessionState.Connected,true),"disabled activity opted in");
        service.ActivitySourceEnabled=true;
        Check(service.ShareAntigravity(owner,AntigravitySessionState.Connected,true),"registered paired local source rejected");
        Check(service.CurrentFrame is null,"old frame accepted after generation changed");
        service.RefreshPublication();var shared=service.CurrentFrame!;
        var summary=Data(shared)["antigravitySession"]!.AsObject();
        Check(summary.Count==2&&summary["scope"]!.GetValue<string>()=="owned_cli_acp"&&summary["state"]!.GetValue<string>()=="connected","paired summary shape");
        Check(!JsonSerializer.Serialize(snapshot,JsonDefaults.Options).Contains("antigravitySession")&&!DeviceStatusFrame.CreateLan(snapshot).ContainsKey("antigravitySession")&&!DeviceStatusFrame.Create(snapshot)["data"]!.AsObject().ContainsKey("antigravitySession"),"summary escaped into public/ESP status");
        string nonce=Guid.NewGuid().ToString("N");var key=Convert.FromBase64String(pair.Key);
        Check(service.Respond(pair.DeviceId,nonce,"invalid") is null,"unauthenticated Wi-Fi summary");
        byte[]? response=service.Respond(pair.DeviceId,nonce,Tab5Protocol.Proof(key,"GET|"+pair.DeviceId+"|"+nonce));
        Check(response is not null&&Data(Tab5Protocol.Decrypt(key,nonce,response))["antigravitySession"] is JsonObject,"authenticated Wi-Fi status missing");
        service.StopAntigravityShare(owner);Check(service.CurrentFrame is null&&service.Respond(pair.DeviceId,nonce,Tab5Protocol.Proof(key,"GET|"+pair.DeviceId+"|"+nonce)) is null,"revoked cached frame served");
        service.RefreshPublication();var cleared=service.CurrentFrame!;
        Check(!Data(cleared).ContainsKey("antigravitySession"),"closed consent not omitted");
        var delta=JsonNode.Parse(Tab5TelemetryDelta.Create(shared,cleared)!)!["changes"]!.AsArray();
        Check(delta.Any(x=>x?["remove"]?.GetValue<bool>()==true&&x["path"]?.AsArray().Select(p=>p!.GetValue<string>()).SequenceEqual(["antigravitySession"])==true),"delta did not remove revoked field");
        var recovered=Tab5StatusRecovery.Build(cleared,shared,out _);Check(!Data(recovered).ContainsKey("antigravitySession"),"recovery replayed old consent");
        Check(service.ShareAntigravity(owner,AntigravitySessionState.Connected,true),"new explicit consent");service.RefreshPublication();
        service.ActivitySourceEnabled=false;service.ActivitySourceEnabled=true;service.RefreshPublication();Check(!Data(service.CurrentFrame!).ContainsKey("antigravitySession"),"activity toggling revived consent");
        Check(service.ShareAntigravity(owner,AntigravitySessionState.Connected,true),"re-opt-in before rapid registry change");service.RefreshPublication();
        // No publication or owner heartbeat between these two persisted edits.
        registry.Update(registration with {Sources=registration.Sources.Where(s=>s!="activity").ToArray()});registry.Update(registration);
        Check(service.CurrentFrame is null,"off/on registry change did not invalidate old frame");service.RefreshPublication();Check(!Data(service.CurrentFrame!).ContainsKey("antigravitySession"),"registry off/on inherited consent");
        Check(service.ShareAntigravity(owner,AntigravitySessionState.Connected,true),"re-opt-in before target replacement");service.RefreshPublication();
        registry.Remove(registration.Id);registry.Add(DeviceRegistryStore.Create(HardwareKind.Tab5,"Replacement",pair.DeviceId));
        Check(service.CurrentFrame is null,"old registered target cached frame still readable");service.RefreshPublication();Check(!Data(service.CurrentFrame!).ContainsKey("antigravitySession"),"replacement registration inherited consent");
        Check(service.ShareAntigravity(owner,AntigravitySessionState.Connected,true),"re-opt-in before timeout");service.RefreshPublication();clock+=AntigravityTab5SessionShare.FreshMilliseconds;
        Check(service.CurrentFrame is null,"stale connected status served");service.RefreshPublication();Check(!Data(service.CurrentFrame!).ContainsKey("antigravitySession"),"stale state revived on refresh");
        AntigravityTab5ReviewedRpcSelfTest.Run();
        Console.WriteLine("ANTIGRAVITY_TAB5_SESSION_SELF_TEST_OK default-off, owner, pair, registration, activity, stale, exact summary, authenticated Wi-Fi, USB/BLE publication, delta/recovery, no public/ESP projections; no CLI or model call");
    }
}
