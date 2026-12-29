using System.Text.Json;
namespace AIBotBridge;

internal static class QuotaForecastSelfTest
{
    internal static void Run(){
        static void Check(bool value,string message){if(!value)throw new InvalidOperationException(message);}
        var engine=new QuotaForecast();
        var start=DateTimeOffset.UtcNow;
        var reset=start.AddDays(3);
        var idle=new ToolState("idle",null);
        StatusSnapshot Sample(int minutes,double used,string identity="one",bool stale=false){
            var at=start.AddMinutes(minutes);
            var codex=new ProviderQuotaSnapshot("codex","PRO",null,null,used,reset,null,[],at,stale){ForecastIdentity=identity};
            var google=new AntigravityQuotaSnapshot("agy_usage","ok",at,stale,
                [new("gemini","Gemini",[new(604800,100-used,null,reset,false)])]){ForecastIdentity=identity};
            return new(1,"12:00",at.ToUnixTimeSeconds(),0,at,idle,idle,
                Quotas:new(codex with {Provider="claude"},codex,google));
        }
        Dictionary<string,QuotaEstimate>? values=null;
        for(int i=0;i<=8;i++){
            var status=Sample(i*5,70+i);
            values=engine.Capture(status);
            Check(values.Count==3&&values.Values.Distinct().Count()==1,"used vs remaining");
            var result=values["gemini"];
            Check(result.Risk==(i>=7),"debounce");
            if(i<6)Check(result.EmptyAt==null,"warming up");
            if(i==6)Check(!engine.Capture(status)["claude"].Risk,"no duplicate sampling");
        }
        Check(values!["codex"].Daily==7.4&&values["codex"].EmptyAt==start.AddMinutes(150).ToUnixTimeSeconds(),"rate and budget");
        var switched=engine.Capture(Sample(45,70,"two"));
        Check(switched.Count==3&&switched.Values.All(v=>v.EmptyAt==null&&!v.Risk),"account changed");
        Check(engine.Capture(Sample(50,4))["claude"].EmptyAt==null,"reset");
        Check(engine.Capture(Sample(70,9))["gemini"].EmptyAt==null,"gap");
        Check(engine.Capture(Sample(75,10,stale:true)).Count==0,"stale");
        Check(engine.Capture(Sample(76,double.NaN)).Count==0,"invalid");
        Check(engine.Capture(Sample(4400,10)).Count==0,"expired");
        for(int i=0;i<=8;i++)values=engine.Capture(Sample(i*5,10));
        Check(values!["gemini"].EmptyAt==null,"flat sample");
        var snapshot=Sample(40,10) with{Forecasts=values};
        Check(!JsonSerializer.Serialize(snapshot,JsonDefaults.Options).Contains("ForecastIdentity",StringComparison.OrdinalIgnoreCase)&&
            !DeviceStatusFrame.CreateLan(snapshot).ContainsKey("forecasts"),"transport privacy");
        // All three suppliers must map usage in the same direction. Deliberate
        // rate changes give an interval; muted demand alone cannot fire a warning.
        var burst=new QuotaForecast();
        for(int i=0;i<=36;i++) values=burst.Capture(Sample(i*5,i<=30?70+i*0.1:73+(i-30)*1.5));
        foreach(var id in new[]{"codex","claude","gemini"}){
            var v=values![id];
            Check(v.Level=="tight"&&v.Risk&&v.EarliestAt<v.EmptyAt&&v.EmptyAt<v.LatestAt,"variable pace "+id);
            Check(v.TimeLeft(start.AddHours(3).ToUnixTimeSeconds(),false).Contains('-'),"range notification");
        }
        var frame=Sample(180,82) with {Forecasts=values};
        using(var wire=JsonDocument.Parse(Tab5Protocol.Snapshot(frame,"001122334455","fixture",2,inputClock:()=>0))){
            var mapped=wire.RootElement.GetProperty("data").GetProperty("quotaForecast");
            foreach(var id in new[]{"codex","claude","gemini"}){
                var p=mapped.GetProperty(id);
                Check(p.GetProperty("level").GetString()=="tight"&&p.GetProperty("earliestAt").GetInt64()<p.GetProperty("latestAt").GetInt64(),"wire "+id);
            }
        }

        foreach(var (used,level) in new[]{(0d,"normal"),(85d,"critical")}){
            var pace=new QuotaForecast();
            for(int i=0;i<=8;i++){
                var row=Sample(5*i,used+(used>0?1:0.25)*i);
                if(used==0){
                    var q=row.Quotas!;
                    var soon=start.AddHours(2);
                    row=row with {Quotas=new(q.Claude! with {WeeklyResetsAt=soon},q.Codex! with {WeeklyResetsAt=soon},
                        new("agy_usage","ok",row.CapturedAt,false,[new("gemini","Gemini",[new(604800,100-i*0.25,null,soon,false)])]))};
                }
                values=pace.Capture(row);
                if(i==6&&used>0)Check(values.Values.All(v=>v.Level=="tight"&&v.Risk),"low balance before confirmed acceleration");
            }
            Check(values!.Count==3&&values.Values.All(v=>v.Level==level&&v.EarliestAt==null&&v.LatestAt==null),"stable "+level);
        }
        var crossed=new QuotaForecast();
        var originalReset=reset;
        reset=start.AddHours(15);
        for(int i=0;i<=36;i++)values=crossed.Capture(Sample(i*5,i<=30?10+i*0.1:13+(i-30)*1.5));
        Check(values!.Count==3&&values.Values.All(v=>v.EmptyAt<v.Reset&&v.LatestAt>v.Reset&&v.Level=="watch"&&!v.Risk),"reset inside interval");
        var hidden=Sample(180,22);
        var disabled=hidden.Quotas!.Antigravity! with {Groups=[new("gemini","Gemini",[new(604800,78,null,reset,true)])]};
        Check(!crossed.Capture(hidden with {Quotas=new(null,null,disabled)}).ContainsKey("gemini"),"disabled quota");
        Check(crossed.Capture(hidden with {CapturedAt=start.AddHours(4)}).Count==0,"expired sample");
        reset=originalReset;
        var shortPace=new QuotaForecast();
        for(int i=0;i<=5;i++){
            var row=Sample(i*5,0);
            var q=row.Quotas!;
            var close=start.AddHours(3);
            var entry=q.Codex! with {Plan="PLUS",WeeklyPercent=null,PrimaryPercent=85+i,PrimaryResetsAt=close};
            values=shortPace.Capture(row with {Quotas=new(entry with {Provider="claude"},entry,
                new("agy_usage","ok",row.CapturedAt,false,[new("gemini","Gemini",[new(18000,15-i,null,close,false)])]))});
        }
        Check(values!.Count==3&&values.Values.All(v=>v.Window=="short"&&v.Daily==null&&v.Level=="critical"),"short window conversion");

        // A first valid reading already carries a level. ETA is independently optional.
        var brands=new[]{"codex","claude","gemini"};
        StatusSnapshot Reading(double left,string owner,int minute=0){
            var row=Sample(minute,100-left,owner);
            return row with {Forecasts=new QuotaForecast().Capture(row)};
        }
        foreach(var (left,grade) in new[]{(100d,1),(30.1,1),(30d,2),(15.1,2),(15d,3),(5.1,3),(5d,4),(0d,4)}){
            var current=Reading(left,"bands");
            Check(current.Forecasts!.Count==3&&current.Forecasts.Values.All(v=>
                v.Severity==grade&&v.Risk==(grade>=3)&&v.EmptyAt==null&&(v.Exhausted==true)==(left==0)),"balance band "+left);
        }
        var savedReset=reset;
        reset=start.AddMinutes(5);
        Check(Reading(3,"near").Forecasts!.Values.All(v=>v.Severity==2&&!v.Risk),"reset imminent");
        Check(Reading(0,"near").Forecasts!.Values.All(v=>v.Exhausted==true&&v.Risk),"empty before reset");
        reset=start.AddMinutes(7);
        var grace=new QuotaForecast();
        var beforeReset=Sample(0,97);
        Check(grace.Capture(beforeReset).Values.All(v=>v.Severity==4),"before reset grace");
        var later=start.AddMinutes(2);
        var cached=grace.Capture(beforeReset with {CapturedAt=later,EpochUtc=later.ToUnixTimeSeconds()});
        Check(cached.Count==3&&cached.Values.All(v=>v.Severity==2&&!v.Risk),"cached reset grace");
        reset=savedReset;
        using(var message=JsonDocument.Parse(Tab5Protocol.Snapshot(Reading(0,"no-eta"),"001122334455","fixture",2,inputClock:()=>0))){
            var forecasts=message.RootElement.GetProperty("data").GetProperty("quotaForecast");
            foreach(string id in brands){
                var entry=forecasts.GetProperty(id);
                Check(entry.GetProperty("level").GetString()=="critical"&&entry.GetProperty("exhausted").GetBoolean()&&
                    (!entry.TryGetProperty("emptyAt",out var time)||time.ValueKind==JsonValueKind.Null),"no time required "+id);
            }
        }
        var highBalance=new QuotaForecast();
        for(int i=0;i<=8;i++)values=highBalance.Capture(Sample(i*5,20+i));
        Check(values!.Values.All(v=>v.Severity==2&&!v.Risk),"a fast burst cannot exhaust the alert budget");

        var alerts=new QuotaEscalations();
        var tray=new BridgeNotifications();
        var alertTime=DateTimeOffset.Now;
        foreach(var brand in brands){
            string owner="private-fixture-"+brand;
            StatusSnapshot Only(double left,int minute=0){
                var row=Reading(left,owner,minute);
                return row with {Forecasts=new Dictionary<string,QuotaEstimate>{{brand,row.Forecasts![brand]}}};
            }
            Check(alerts.Capture(Only(75),false)==null&&alerts.Capture(Only(30),false)==null,"silent L1 L2");
            var tight=alerts.Capture(Only(15),false);
            Check(tight!=null&&tight.Title.Contains("3级")&&tight.Message.Contains("切换模型")&&!tight.Message.Contains("小时"),"L3 with no ETA");
            Check(tray.Evaluate("quota",tight!.Key,tight.Title,alertTime,quotaEscalation:true).Show,"independent L3 "+brand);
            Check(alerts.Capture(Only(15),true)==null&&alerts.Capture(Only(29),true)==null,"same or lower");
            alerts=new QuotaEscalations();
            Check(alerts.Capture(Only(12,1),true)==null,"restart and language switch");
            var critical=alerts.Capture(Only(5,2),true);
            Check(critical!=null&&critical.Title.Contains("L4")&&critical.Message.Contains("essential"),"L4");
            Check(tray.Evaluate("quota",critical!.Key,critical.Title,alertTime.AddSeconds(3),quotaEscalation:true).Show,"urgent not coalesced");
            Check(!tray.Evaluate("quota",critical.Key,critical.Title,alertTime.AddSeconds(4),quotaEscalation:true).Show,"duplicate balloon");
            Check(alerts.Capture(Only(15),false)==null&&alerts.Capture(Only(0),false)==null,"rebound after critical");
            reset=savedReset.AddSeconds(45);
            Check(alerts.Capture(Only(4),false)==null,"same reset jitter");
            reset=savedReset.AddDays(7);
            Check(alerts.Capture(Only(13),false)!=null,"new reset");
            reset=savedReset;
        }
        var direct=Reading(3,"direct");
        var group=alerts.Capture(direct,false);
        Check(group!=null&&brands.All(id=>group.Message.Contains(id,StringComparison.OrdinalIgnoreCase))&&
            !group.Message.Contains("3级")&&group.Message.Split(Environment.NewLine).Length==3,"one grouped jump to L4");
        Check(alerts.Capture(Reading(12,"direct"),true)==null&&alerts.Capture(Reading(5,"direct"),true)==null,"never backfill L3");
        Check(alerts.Capture(Reading(3,"different"),true)!=null,"independent account");
        Check(!File.ReadAllText(UserPreferenceFile.PathFor(QuotaEscalations.FileName)).Contains("private-fixture"),"anonymous alert state");
        var both=Sample(0,86);
        var weekly=both.Quotas!.Codex! with {Plan="PLUS",PrimaryPercent=96,PrimaryResetsAt=start.AddHours(2)};
        var two=both with {Quotas=new(null,weekly)};
        var bothWindows=new QuotaForecast().Capture(two);
        Check(bothWindows["codex"] is { Window:"short",Level:"critical" },"show highest severity");
        Check(alerts.Capture(two with {Forecasts=bothWindows},true)!=null,"independent short window");
        Check(alerts.Capture(two with {Forecasts=new QuotaForecast().Capture(both)},true)!=null,"independent weekly window");
        tray.Save(new(Quota:false));
        Check(!tray.Evaluate("quota","mute","L4",alertTime,quotaEscalation:true).Show&&tray.History[0].Result==NotificationOutcome.Disabled,"respect mute");
        tray.Save(new(Quiet:true,QuietStart:60,QuietEnd:180));
        Check(!tray.Evaluate("quota","quiet","L4",new DateTimeOffset(DateTime.Today.AddHours(2)),quotaEscalation:true).Show&&
            tray.History[0].Result==NotificationOutcome.Quiet,"respect quiet");
        Console.WriteLine("QUOTA_LEVELS_OK thresholds, no ETA, reset, L3 to L4, quiet, aggregation, persistence, accounts and windows");

        string path=Path.Combine(AppPaths.GetFolderPath(Environment.SpecialFolder.ApplicationData),"history-test","pace.json");
        var learned=new QuotaHabits(path);
        var monday=new DateTimeOffset(new DateTime(2026,12,21,12,0,0,DateTimeKind.Local));
        foreach(var key in new[]{"codex/week","claude/week","gemini/week"}){
            learned.Select(key,"fixture-account",monday);
            foreach(int day in new[]{-7,-6,-2,-1})
                foreach(int hour in new[]{0,12})
                    for(int i=0;i<12;i++){
                        var at=monday.AddDays(day).AddHours(hour-12).AddMinutes(i*5);
                        learned.Learn(key,at,at.AddMinutes(5),hour==0?0:day>=-2?0.25:0.5);
                    }
        }
        learned.Save(monday,true);
        Check(learned.Error==null&&!File.ReadAllText(path).Contains("fixture-account"),"local aggregation privacy");
        var restored=new QuotaHabits(path);
        foreach(var key in new[]{"codex/week","claude/week","gemini/week"}){
            Check(!restored.Select(key,"fixture-account",monday),"profile restart");
            Check(Math.Abs((QuotaHabits.Rate(restored.Schedule(key,monday),monday)??0)-6)<0.01&&QuotaHabits.Rate(restored.Schedule(key,monday),monday.AddHours(12))==0,"day and night");
            Check(Math.Abs((QuotaHabits.Rate(restored.Schedule(key,monday),monday.AddDays(5))??0)-3)<0.01,"weekend");
            Check(QuotaHabits.Rate(restored.Schedule(key,monday.AddDays(31)),monday)==null,"retention");
            Check(restored.Select(key,"other-account",monday)&&QuotaHabits.Rate(restored.Schedule(key,monday),monday)==null,"profile reset");
        }
        Console.WriteLine("ADAPTIVE_QUOTA_OK all providers, week/5h, four levels, range, TAB5 wire, habits, isolation and persistence");
        Console.WriteLine("QUOTA_FORECAST_OK week, direction, rate, budget, gap, stale, debounce, reset, identity, privacy");
    }
}
