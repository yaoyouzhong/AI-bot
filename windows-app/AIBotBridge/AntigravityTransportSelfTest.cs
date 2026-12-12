using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AIBotBridge;

// Synthetic account observations only. Never invoke agy, log in, or obtain keys.
internal static class AntigravityTransportSelfTest
{
    internal static AntigravityQuotaSnapshot Fixture(DateTimeOffset now) => new("agy_usage","ok",now,false,[
        new("gemini","Gemini Models",[
            new(18000,0,null,now.AddHours(2),false),
            new(604800,64.75,null,now.AddDays(3),false)]),
        new("claude_gpt","Claude and GPT Models",[
            new(18000,null,null,null,null),
            new(604800,null,null,null,true)]),
        new("gemini_argon","Gemini Argon",[
            new(604800,null,99_999_999,now.AddDays(4),false)])
    ]);

    internal static void Run()
    {
        var now = new DateTimeOffset(2026,12,10,12,0,0,TimeSpan.Zero).AddTicks(7654321);
        var oldProvider = new ProviderQuotaSnapshot("claude","MAX",34.5,now.AddHours(2),61.2,now.AddDays(3),
            null,[],now,false){PrimaryWindowSeconds=18000,WeeklyWindowSeconds=604800};
        var window = new DomesticProviderQuotaSnapshot("kimi","Ultra",20,now.AddHours(3),42,now.AddDays(4),null,null,null,now,false)
            {PrimaryWindowSeconds=18000,WeeklyWindowSeconds=604800};
        var plan = new DomesticProviderQuotaSnapshot("alibaba","Token Plan",null,null,null,null,null,null,null,now,false)
            {PlanPercent=25,PlanResetsAt=now.AddDays(20),PlanWindowSeconds=2592000,PlanExpiresAt=now.AddDays(40)};
        var balance = new DomesticProviderQuotaSnapshot("deepseek","PAYG",null,null,null,null,28.5,9.75,"CNY",now,false);
        var snapshot = new StatusSnapshot(1,"12:00:00",now.ToUnixTimeSeconds(),28800,now,
            new("working",0,now.ToUnixTimeSeconds(),128,true,false,9_999_999),new("idle",120,TokensToday:123_456),
            MusicPlaying:true,
            Weather:new("北京","多云转小雨",26,31,19,58,2,13.2,46,"fixture",now,false) {
                Hourly=Enumerable.Range(0,24).Select(i=>new WeatherHour(now.AddHours(i).ToString("O"),"雷阵雨",28,90)).ToArray(),
                Daily=Enumerable.Range(0,7).Select(i=>new WeatherDay(now.AddDays(i).ToString("yyyy-MM-dd"),"多云",20,30,90,10)).ToArray()
            },
            Stocks:new(Enumerable.Range(0,20).Select(i=>new StockQuote("sh000001",$"{i:D6}",new string('股',100),
                "1234567890.12","+100.00%",1)).ToArray(),now,false),
            Quotas:new(oldProvider,oldProvider with {Provider="codex",Plan="PLUS",PrimaryPercent=0,
                ResetCreditsAvailable=2,ResetCreditExpiresAt=[now.AddDays(3).ToUnixTimeSeconds(),now.AddDays(10).ToUnixTimeSeconds()]},Fixture(now)),
            DomesticQuotas:new(plan,window,window with {Provider="minimax"},balance,balance with {Provider="zhipu",Balance=0},
                balance with {Provider="stepfun"},plan with {Provider="baidu"},plan with {Provider="xiaomi"}),
            SystemMetrics:new(31.4,72.8,238_900,4_821_100,now){SampleSession="fixture",SampleSequence=64,
                Samples=Enumerable.Range(0,64).Select(_=>new NetworkSample(1234,5678)).ToArray()},
            Music:new(new string('音',200),new string('人',200),"fixture",true,95,260,now),
            DisplayPolicy:new("antigravity",false,15,DisplayModes.Pages.Select(p=>p.Mode).ToArray()),
            FollowApp:"codex");
        void Check(bool condition,string name) {if(!condition)throw new InvalidOperationException("Google wire: "+name);}
        static int Bytes(JsonObject frame)=>Encoding.UTF8.GetByteCount("@AIBOT "+frame.ToJsonString(JsonDefaults.Options));
        var original=JsonSerializer.Serialize(snapshot,JsonDefaults.Options);
        var legacy=snapshot with {Quotas=snapshot.Quotas! with {Antigravity=null}};
        var oldFrame=DeviceStatusFrame.Create(legacy);
        var usb=DeviceStatusFrame.Create(snapshot);
        var data=usb["data"]!;
        Check(Bytes(usb)<=DeviceStatusFrame.MaximumLineBytes,"combined ESP USB frame fits");
        Check(data["stocks"]!["quotes"]!.AsArray().Count==20,"all stock quotes retained");
        Check(data["displayPolicy"]!["pages"]!.AsArray().Count==DisplayModes.Pages.Length&&data["displayPolicy"]!["selectedMode"]!.GetValue<string>()=="antigravity",
            "manual page and cycle list retained");
        var oldData=oldFrame["data"]!;
        foreach(var id in new[]{"claude","codex"})
            foreach(var field in new[]{"plan","primaryPercent","weeklyPercent","primaryResetsAt","weeklyResetsAt","resetCreditsAvailable","resetCreditExpiresAt","stale"})
                Check(JsonNode.DeepEquals(data["quotas"]?[id]?[field],oldData["quotas"]?[id]?[field]),id+" retained "+field);
        foreach(var id in new[]{"alibaba","kimi","miniMax","deepSeek","zhipu","stepFun","baidu","xiaomi"})
            foreach(var field in new[]{"plan","planPercent","planResetsAt","primaryPercent","weeklyPercent","primaryResetsAt","weeklyResetsAt","balance","usedCost","currency","stale"})
                Check(JsonNode.DeepEquals(data["domesticQuotas"]?[id]?[field],oldData["domesticQuotas"]?[id]?[field]),id+" retained "+field);
        var google=data["quotas"]!["antigravity"]!;
        Check(google["source"]!.GetValue<string>()=="agy_usage"&&google["status"]!.GetValue<string>()=="ok"&&
            google["updatedAt"] is not null&&!google["stale"]!.GetValue<bool>(),"source and freshness retained");
        var groups=google["groups"]!.AsArray();
        Check(groups.Count==3&&groups[0]!["windows"]![0]!["remainingPercent"]!.GetValue<double>()==0&&
            groups[2]!["windows"]![0]!["remainingCount"]!.GetValue<double>()==99_999_999,"zero and real count retained");
        Check(groups[1]!["windows"]![0]!["remainingPercent"] is null&&groups[1]!["windows"]![0]!["remainingCount"] is null&&
            groups[1]!["windows"]![1]!["disabled"]!.GetValue<bool>(),"unknown and disabled retained, not zero");
        Check(groups[0]!["windows"]![1]!["resetAt"] is not null&&groups[0]!["windows"]![1]!["durationSeconds"]!.GetValue<int>()==604800,
            "reset time and actual duration retained");
        var lan=DeviceStatusFrame.CreateLan(snapshot);
        Check(JsonNode.DeepEquals(lan["quotas"]!["antigravity"],JsonSerializer.SerializeToNode(snapshot.Quotas!.Antigravity,JsonDefaults.Options)),
            "ESP Wi-Fi receives the full observation");
        var bytes=Tab5Protocol.Snapshot(snapshot,"001122334455","fixture",1,inputClock:()=>0);
        var tab5=JsonNode.Parse(bytes)!["data"]!;
        Check(JsonNode.DeepEquals(tab5["quotas"]!["antigravity"],lan["quotas"]!["antigravity"]),"TAB5 USB/Wi-Fi/BLE common observation");
        Check(tab5["quotaDetails"]!.AsArray().Count==11&&tab5["quotaDetails"]![0]!["id"]!.GetValue<string>()=="claude"&&
            tab5["quotaDetails"]![1]!["id"]!.GetValue<string>()=="codex"&&tab5["quotaDetails"]![10]!["id"]!.GetValue<string>()=="volcengine","existing TAB5 provider indices unchanged");
        Check(bytes.Length+28<=Tab5Protocol.MaximumFrame,"combined TAB5 status fits legacy maximum");
        Check(!((JsonObject)oldData["quotas"]!).ContainsKey("antigravity")&&
            !((JsonObject)JsonNode.Parse(Tab5Protocol.Snapshot(legacy,"001122334455","fixture",2,inputClock:()=>0))!["data"]!["quotas"]!).ContainsKey("antigravity"),
            "optional Google field absent on disabled or legacy sender");
        // All five known windows can carry the largest supported observations.
        // Test that the additional present values also leave the heartbeat valid.
        var maximal=Fixture(now) with {Groups=Fixture(now).Groups.Select(g=>g with {
            Windows=g.Windows.Select(w=>w with {RemainingPercent=null,RemainingCount=999_999_999_999_999.9,
                ResetAt=now.AddDays(7).AddTicks(1234567),Disabled=false}).ToArray()}).ToArray()};
        var maximalFrame=DeviceStatusFrame.Create(snapshot with {Quotas=snapshot.Quotas! with {Antigravity=maximal}});
        Check(Bytes(maximalFrame)<=DeviceStatusFrame.MaximumLineBytes&&
            maximalFrame["data"]!["quotas"]!["antigravity"]!["groups"]![2]!["windows"]![0]!["remainingCount"]!.GetValue<double>()==999_999_999_999_999.9,
            "maximum supported count and all five windows survive the combined heartbeat");
        // Force the quota section itself to be deferred under transport
        // pressure after the user turns off Google. Recovery must not replay
        // the earlier Google observation alongside cached legacy values.
        var oversized=JsonNode.Parse(Tab5Protocol.Snapshot(legacy,"001122334455","fixture",2,inputClock:()=>0))!;
        oversized["data"]!["quotas"]!["syntheticPadding"]=new string('x',20_000);
        var recovered=Tab5StatusRecovery.Build(JsonSerializer.SerializeToUtf8Bytes(oversized,Tab5Protocol.StatusJson),bytes,out var deferred);
        Check(deferred.Contains("quotas")&&JsonNode.Parse(recovered)!["data"]!["quotas"]!["antigravity"] is null&&
            recovered.Length+28<=Tab5Protocol.MaximumFrame,"disable clears cache even when quota section is deferred");
        var missing=snapshot with {Quotas=snapshot.Quotas! with {Antigravity=AntigravityQuota.Missing("unsupported_version")}};
        var unknown=DeviceStatusFrame.Create(missing)["data"]!["quotas"]!["antigravity"]!;
        Check(unknown["status"]!.GetValue<string>()=="unsupported_version"&&unknown["stale"]!.GetValue<bool>()&&unknown["groups"]!.AsArray().Count==0,"unsupported version is no quota");
        Check(JsonSerializer.Serialize(snapshot,JsonDefaults.Options)==original,"no mutation of shared snapshot");
        Console.WriteLine($"ANTIGRAVITY_WIRE_SELF_TEST_OK espBytes={Bytes(usb)} baselineBytes={Bytes(oldFrame)} maxGoogleBytes={Bytes(maximalFrame)} tab5Bytes={bytes.Length+28} stocks=20 existingProviders=11 googleGroups=3");
    }
}
