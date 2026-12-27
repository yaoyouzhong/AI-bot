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
            var status=Sample(i*5,60+i);
            values=engine.Capture(status);
            Check(values.Count==3&&values.Values.Distinct().Count()==1,"used vs remaining");
            var result=values["gemini"];
            Check(result.Risk==(i>=7),"debounce");
            if(i<6)Check(result.EmptyAt==null,"warming up");
            if(i==6)Check(!engine.Capture(status)["claude"].Risk,"no duplicate sampling");
        }
        Check(values!["codex"].Daily==10.7&&values["codex"].EmptyAt==start.AddMinutes(200).ToUnixTimeSeconds(),"rate and budget");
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
        for(int i=0;i<=36;i++) values=burst.Capture(Sample(i*5,i<=30?10+i*0.1:13+(i-30)*1.5));
        foreach(var id in new[]{"codex","claude","gemini"}){
            var v=values![id];
            Check(v.Level=="tight"&&v.Risk&&v.EarliestAt<v.EmptyAt&&v.EmptyAt<v.LatestAt,"variable pace "+id);
            Check(v.TimeLeft(start.AddHours(3).ToUnixTimeSeconds(),false).Contains('-'),"range notification");
        }
        var frame=Sample(180,22) with {Forecasts=values};
        using(var wire=JsonDocument.Parse(Tab5Protocol.Snapshot(frame,"001122334455","fixture",2,inputClock:()=>0))){
            var mapped=wire.RootElement.GetProperty("data").GetProperty("quotaForecast");
            foreach(var id in new[]{"codex","claude","gemini"}){
                var p=mapped.GetProperty(id);
                Check(p.GetProperty("level").GetString()=="tight"&&p.GetProperty("earliestAt").GetInt64()<p.GetProperty("latestAt").GetInt64(),"wire "+id);
            }
        }

        foreach(var (used,level) in new[]{(0d,"normal"),(95d,"critical")}){
            var pace=new QuotaForecast();
            for(int i=0;i<=8;i++){
                var row=Sample(5*i,used+0.25*i);
                if(used==0){
                    var q=row.Quotas!;
                    var soon=start.AddHours(2);
                    row=row with {Quotas=new(q.Claude! with {WeeklyResetsAt=soon},q.Codex! with {WeeklyResetsAt=soon},
                        new("agy_usage","ok",row.CapturedAt,false,[new("gemini","Gemini",[new(604800,100-i*0.25,null,soon,false)])]))};
                }
                values=pace.Capture(row);
                if(i==6&&used>0)Check(values.Values.All(v=>v.Level=="watch"&&!v.Risk),"single sample warning");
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
