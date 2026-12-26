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
                [new("gemini","Gemini",[new(604800,100-used,null,reset,false)])]);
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
        Check(engine.Capture(Sample(45,70,"two"))["codex"].EmptyAt==null,"account changed");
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
        Console.WriteLine("QUOTA_FORECAST_OK week, direction, rate, budget, gap, stale, debounce, reset, identity, privacy");
    }
}
