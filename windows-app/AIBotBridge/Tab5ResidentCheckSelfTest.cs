using System.Security.Cryptography;
using System.Text.Json;

namespace AIBotBridge;
internal static class Tab5ResidentCheckSelfTest
{
    internal static async Task RunAsync()
    {
        const string device="0123456789ab",owner="0123456789abcdef0123456789abcdef";
        var ui=new Tab5UIAutomation();var screen=new Tab5ScreenPreview();
        var initial=new Tab5ResidentCheck.State(new(device,"local",["USB"]),owner,12,3,1,true,false);
        Tab5ResidentCheck.State? state=initial;
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(10));
        Task<Tab5ResidentCheck.Receipt> Start(string op="screen")=>
            Tab5ResidentCheck.RunAsync(op,device,()=>state,ui,screen,timeout.Token);
        static void Check(bool ok){if(!ok)throw new Exception("TAB5 resident assertion failed");}
        async Task Reject(Task task) {
            try {await task;throw new Exception("unexpected acceptance");}
            catch(InvalidOperationException){Check(!ui.Pending);}
        }
        foreach(var bad in new Tab5ResidentCheck.State?[]{null,initial with {Authenticated=false},
            initial with {Busy=true},initial with {RpcActive=true},initial with {Context=initial.Context with {Device="bad"}},
            initial with {Context=initial.Context with {Transports=["Wi-Fi"]}},
            initial with {Context=initial.Context with {Available=false}}}) {
            state=bad;await Reject(Start());Check(screen.Command is null);
        }
        static void Expect(string reason,Action run){
            try {run();throw new Exception("accepted invalid ACK");}
            catch(InvalidOperationException ex) when(ex.Message==reason){}
        }
        Tab5ResidentCheck.CheckAck(true,true,5999,true,0);
        Expect("stale_ack",()=>Tab5ResidentCheck.CheckAck(true,true,6000,true,1));
        Expect("stale_ack",()=>Tab5ResidentCheck.CheckAck(true,true,-1,true,1));
        Expect("stale_claim",()=>Tab5ResidentCheck.CheckAck(true,true,2,false,1));
        Expect("host_unverified",()=>Tab5ResidentCheck.CheckAck(false,true,2,true,1));
        Expect("usb_inactive",()=>Tab5ResidentCheck.CheckAck(true,false,2,true,1));
        Expect("page_missing",()=>Tab5ResidentCheck.CheckAck(true,true,2,true,-1));
        foreach(var invalid in new[]{(initial with {Page=-1},"page_missing"),
            (initial with {Context=initial.Context with {Device="bad"}},"device_mismatch")}){
            state=invalid.Item1;
            try {await Start("inspect");throw new Exception("accepted invalid target");}
            catch(InvalidOperationException ex) when(ex.Message==invalid.Item2){}
            Check(ui.CommandForFrame(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),owner:owner)==null);
        }
        state=initial;
        foreach(var op in new[]{"tap","swipe","ota","wifi-test","restore","unknown","quota.select.-1","quota.select.12","quota.select.01","quota.select.1.extra"})await Reject(Start(op));
        string Ack() {
            var now=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            Check(ui.CommandForFrame(now,owner:"other") is null);
            var cmd=JsonSerializer.SerializeToElement(ui.CommandForFrame(now,owner:owner));
            Check(cmd.GetProperty("op").GetString()=="probe"&&cmd.GetProperty("transport").GetString()=="USB");
            string id=cmd.GetProperty("requestId").GetString()!;
            var ack=JsonSerializer.SerializeToElement(new{uiAutomation=$"1,{id},2,1280,720,0"});
            ui.Observe(ack,"other");Check(ui.Snapshot()==null);ui.Observe(ack,owner);return id;
        }
        var probe=Start("probe");string id=Ack();Check((await probe).Request==id&&screen.Command==null);
        foreach(var changed in new[]{initial with {Generation=13},initial with {GalleryGeneration=4},
            initial with {Page=2},initial with {Owner="new"},initial with {Busy=true}}) {
            var pending=Start();Ack();state=changed;await Reject(pending);state=initial;
        }
        await Reject(Start("nav.quota")); // cannot navigate from an unexpected page
        string CheckId(string op) {
            var fields=JsonSerializer.SerializeToElement(ui.CommandForFrame(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),owner:owner));
            Check(fields.GetProperty("op").GetString()==op&&!fields.TryGetProperty("x",out _));
            return fields.GetProperty("requestId").GetString()!;
        }
        void Observe(string value)=>ui.Observe(JsonSerializer.SerializeToElement(new{uiAutomation=value}),owner);
        var legacy=Start("quota.open");string oldId=CheckId("inspect");
        Observe($"1,{oldId},2,1280,720,0");Check(ui.Snapshot()==null);
        Observe($"1,{oldId},3,1280,720,0");await Reject(legacy);
        var selecting=Start("quota.select.11");string ticket=CheckId("inspect");
        Observe($"1,{ticket},2,1280,720,0,1,1,1");
        while(ui.Snapshot()!=null||!ui.Pending)await Task.Delay(5,timeout.Token);
        string request=CheckId("control");
        var packet=JsonSerializer.SerializeToElement(ui.CommandForFrame(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),owner:owner));
        Check(packet.GetProperty("ticket").GetString()==ticket&&packet.GetProperty("provider").GetInt32()==11);
        Observe($"1,{request},2,1280,720,0,1,0,11");Check((await selecting).Provider==11);
        var viewer=screen.Start(initial.Context);screen.Renew(viewer,initial.Context);
        var collision=Start();Ack();await Reject(collision);Check(screen.Command!=null);screen.Stop(viewer);
        async Task<JsonElement> Next() {
            while(screen.Command==null)await Task.Delay(5,timeout.Token);
            return JsonSerializer.SerializeToElement(screen.Command);
        }
        var lost=Start();Ack();await Next();state=null;await Reject(lost);
        Check(screen.Command==null);state=initial;
        var rejected=Start();Ack();var old=await Next();
        string Stream(JsonElement c)=>c.GetProperty("streamId").GetString()!;
        string Request(JsonElement c)=>c.GetProperty("requestId").GetString()!;
        int Feed(object value,byte[] bytes)=>screen.Receive(JsonSerializer.SerializeToElement(value),bytes,initial.Context,device,"USB").Status;
        Check(Feed(new{streamId=Stream(old),requestId=Request(old),op="error",error="busy"},[])==200);
        await Reject(rejected);
        var fresh=Start();id=Ack();var command=await Next();
        Check(Stream(old)!=Stream(command)&&Request(old)!=Request(command));
        Check(Feed(new{streamId=Stream(old),requestId=Request(old),op="begin"},[])==409);
        var data=new List<byte>();
        for(int n=640*360;n>0;n-=32767){int v=Math.Min(n,32767)|32768;data.AddRange([(byte)v,(byte)(v>>8),0,0]);}
        byte[] bytes=data.ToArray();
        static string Sha(byte[] b)=>Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();
        Check(Feed(new{streamId=Stream(command),requestId=Request(command),op="frame",width=640,height=360,
            offset=0,size=bytes.Length,encoding="rgb565-rle1",sha256=Sha(bytes)},bytes)==200);
        var receipt=await fresh;
        Check(receipt.Request==id&&receipt.Page==1&&receipt.Rgb565Sha256==Sha(new byte[640*360*2]));
        Check(!ui.Pending&&screen.Command==null);
        Console.WriteLine("TAB5_RESIDENT_OK probe frame identity busy generation gallery stale ownership");
    }
}
