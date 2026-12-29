namespace AIBotBridge;

// Rates are percentage points of the provider's allowance per hour.
internal sealed record QuotaEstimate(string Window,long Reset,long? EmptyAt,double? Daily,bool Risk,
    string? Level=null,long? EarliestAt=null,long? LatestAt=null,bool? Exhausted=null)
{
    internal int Severity => Level switch { "critical"=>4,"tight"=>3,"watch"=>2,"normal"=>1,_=>Risk?3:0 };

    internal string TimeLeft(long now,bool en)
    {
        if (EmptyAt is not long end || end<=now) return en?"Check remaining quota":"请核对余量";
        if (EarliestAt is long lo && LatestAt is long hi && lo>now && lo<Reset) {
            long a=lo-now,b=Math.Min(hi,Reset)-now;
            if(b<7200)return $"{a/60}-{(b+59)/60} "+(en?"min":"分钟");
            string from=a<3600?$"{(a/360)/10.0:0.0}":$"{a/3600}";
            return $"{from}-{(b+3599)/3600} "+(en?"h":"小时");
        }
        return end-now<3600 ? $"{(end-now+59)/60} "+(en?"min":"分钟")
            : $"{(end-now)/3600.0:0.0} "+(en?"h":"小时");
    }
}

internal sealed class QuotaForecast(string? profilePath = null)
{
    private sealed record Reading(DateTimeOffset At,double Used);
    private sealed class Series(string? plan,long reset)
    {
        internal readonly List<Reading> Points=[];
        internal readonly string? Plan=plan;
        internal readonly long Reset=reset;
        internal int RiskSamples;
        internal QuotaEstimate? Estimate;
    }
    private readonly Dictionary<string,Series> windows=[];
    private readonly QuotaHabits habits=new(profilePath);
    private readonly object gate=new();
    private static readonly TimeSpan Gap=TimeSpan.FromMinutes(11);
    internal void Flush(){lock(gate)habits.Save(DateTimeOffset.UtcNow,true);}

    private void SeedCodex(Series s,string key,string? identity,DateTimeOffset at,DateTimeOffset reset,double used,bool seedHistory)
    {
        if(string.IsNullOrEmpty(identity))return;
        var rows=QuotaHistory.Shared.Read();
        if(rows.LastOrDefault() is not {} latest||latest.At!=at||latest.AccountFingerprint!=identity)return;
        bool week=key=="codex/week";
        double? Value(QuotaObservation row)=>week?row.Weekly:row.FiveHour;
        DateTimeOffset? Window(QuotaObservation row)=>week?row.WeeklyReset:row.FiveHourReset;
        bool Same(QuotaObservation row)=>row.AccountFingerprint==identity&&row.Plan==latest.Plan;
        if(seedHistory){
            for(int i=1;i<rows.Length;i++){
                var a=rows[i-1];var b=rows[i];
                if(a.At<at.AddDays(-30)||b.At>at||!Same(a)||!Same(b)||Window(a)!=Window(b)||Window(a)<=b.At||
                    Window(a)==null||Value(a) is not double from||from>=100||Value(b) is not double to)continue;
                habits.Learn(key,a.At,b.At,to-from);
            }
        }
        var next=new Reading(at,used);
        for(int i=rows.Length-2;i>=0;i--){
            var row=rows[i];
            if(!Same(row)||Window(row)!=reset||row.At>=next.At||at-row.At>TimeSpan.FromHours(24)||
               next.At-row.At>Gap||Value(row) is not double previous||previous>next.Used)break;
            s.Points.Add(next=new(row.At,previous));
        }
        s.Points.Reverse();
    }

    private static double Rate(List<Reading> points,int minutes)
    {
        var last=points[^1];
        int i=points.Count-2;
        var from=last.At.AddMinutes(-minutes);
        while(i>0&&points[i].At>from)i--;
        return (last.Used-points[i].Used)/(last.At-points[i].At).TotalHours;
    }

    private (double hours,double spread) Estimate(string key,List<Reading> points,double left,DateTimeOffset reset)
    {
        var at=points[^1].At;
        double span=(at-points[0].At).TotalHours;
        double fast=Rate(points,30),medium=Rate(points,120),longRun=Rate(points,1440);
        // Short bursts should matter more near exhaustion. Rounded 1-point changes
        // carry little weight until a sustained change is visible.
        double urgency=Math.Clamp(1-left/Math.Max(medium,0.01)/4,0,1);
        double fastWeight=(0.20+0.25*urgency)*Math.Min(1,fast/4);
        double slowWeight=0.45*Math.Clamp(span/6,0,1);
        double rate=fast*fastWeight+medium*(1-fastWeight-slowWeight)+longRun*slowWeight;
        rate=Math.Max(rate,longRun*0.20);
        double spread=(Math.Abs(medium-longRun)+0.4*Math.Abs(fast-medium))/Math.Max(rate,0.01);
        // Treat the current pace as evidence, not a promise that this burst will
        // continue. Smooth sparse time slots with the user's typical observed rate.
        var schedule=habits.Schedule(key,at);
        double time=0,remaining=left;
        double limit=Math.Min(168,(reset-at).TotalHours);
        while(time<limit && remaining>0){
            double step=Math.Min(0.5,limit-time);
            double prior=QuotaHabits.Rate(schedule,at.AddHours(time+step/2))??rate;
            // Let today's measured pace dominate the next few hours. Increase
            // the historical share gradually, even when an observed slot is idle.
            double ahead=time+step/2;
            double weight=0.60*ahead/(ahead+3);
            double projected=rate+(Math.Min(prior,Math.Max(rate*3,1))-rate)*weight;
            spread=Math.Max(spread,Math.Abs(rate-prior)/Math.Max(Math.Max(rate,prior),0.01));
            if(projected*step>=remaining)return(time+remaining/projected,spread);
            remaining-=projected*step;
            time+=step;
        }
        return(time+remaining/rate,spread);
    }

    // The measured balance sets the baseline. A sustained burn can raise it
    // by one step, never straight from a healthy balance to an urgent alert.
    private static QuotaEstimate Grade(Series series,string window,double left,long now,
        long? empty=null,long? lo=null,long? hi=null)
    {
        long reset=series.Reset;
        bool soon=reset-now<=300;
        bool early=(hi??empty) is long upper && upper+300<reset;
        series.RiskSamples=early?Math.Min(2,series.RiskSamples+1):0;
        bool sustained=series.RiskSamples>=2;
        string level=left==0?"critical":
            soon?(left<=30?"watch":"normal"):
            left<=5 || (left<=15 && sustained && empty-now<=3600)?"critical":
            left<=15 || (left<=30 && sustained)?"tight":
            left<=30 || (lo??empty)<reset?"watch":"normal";
        double? daily=window=="week"?Math.Floor(left/Math.Max(1,(reset-now)/86400d)*10)/10:null;
        return new(window,reset,empty,daily,level is "tight" or "critical",level,lo,hi,left==0?true:null);
    }

    private QuotaEstimate? Observe(string id,string window,string? plan,DateTimeOffset now,DateTimeOffset at,
        double? used,DateTimeOffset? reset,bool stale,string? identity)
    {
        var key=id+"/"+window;
        bool adaptive=id is "codex" or "claude" or "gemini";
        if(stale||used is not (>=0 and <=100)||reset is null||reset<=now||reset<=at||at>now.AddSeconds(30)||now-at>Gap){
            windows.Remove(key);return null;
        }
        long end=reset.Value.ToUnixTimeSeconds();
        if(!windows.TryGetValue(key,out var s)||s.Plan!=plan||Math.Abs(s.Reset-end)>60||
           s.Points.Count>0&&(at-s.Points[^1].At>Gap||at<s.Points[^1].At||used.Value<s.Points[^1].Used)){
            s=windows[key]=new(plan,end);
            bool seed=adaptive&&habits.Select(key,plan,at);
            if(id=="codex")SeedCodex(s,key,identity,at,reset.Value,used.Value,seed);
        }else if(s.Points.Count>0){
            var prior=s.Points[^1];
            if(prior.At==at){
                // A cached sample can enter the reset grace period while the tray is running.
                if(adaptive&&s.Reset-now.ToUnixTimeSeconds()<=300&&used.Value<100&&s.Estimate?.Risk==true)
                    s.Estimate=s.Estimate with {Level="watch",Risk=false};
                return s.Estimate;
            }
            if(adaptive&&prior.Used<100)habits.Learn(key,prior.At,at,used.Value-prior.Used);
        }
        var points=s.Points;
        points.Add(new(at,used.Value));
        var horizon=adaptive||window=="week"?24:2;
        points.RemoveAll(p=>at-p.At>TimeSpan.FromHours(horizon));
        if(points.Count>1441)points.RemoveRange(0,points.Count-1441);
        var span=at-points[0].At;
        double left=100-used.Value,delta=used.Value-points[0].Used;
        if(points.Count<4||span.TotalMinutes<(window=="week"?30:15)||delta<0.25){
            if(adaptive)return s.Estimate=Grade(s,window,left,now.ToUnixTimeSeconds());
            s.RiskSamples=0;return s.Estimate=new(window,s.Reset,null,null,false);
        }
        var (hours,spread)=adaptive?Estimate(key,points,left,reset.Value):(span.TotalHours*left/delta,0d);
        long seconds=(long)Math.Ceiling(Math.Min(365*86400,Math.Round(hours*3600,6)));
        long empty=at.ToUnixTimeSeconds()+seconds;
        long? lo=null,hi=null;
        if(adaptive&&spread>=0.30&&seconds>=120&&hours<=192){
            long margin=(long)Math.Ceiling(seconds*Math.Clamp(spread*0.28,0.12,0.65));
            lo=empty-margin;hi=Math.Min(empty+margin,at.ToUnixTimeSeconds()+192*3600);
        }
        if(adaptive)return s.Estimate=Grade(s,window,left,now.ToUnixTimeSeconds(),empty,lo,hi);
        var remaining=(reset.Value-now).TotalDays;
        double? budget=window=="week"?Math.Floor(left/Math.Max(1,remaining)*10)/10:null;
        s.RiskSamples=empty+300<s.Reset?Math.Min(2,s.RiskSamples+1):0;
        return s.Estimate=new(window,s.Reset,empty,budget,s.RiskSamples>=2);
    }

    internal Dictionary<string,QuotaEstimate> Capture(StatusSnapshot snapshot)
    {
        lock(gate){
            var output=new Dictionary<string,QuotaEstimate>();
            var now=snapshot.CapturedAt;
            void Add(string id,string? plan,DateTimeOffset at,bool stale,double? weekly,DateTimeOffset? weekEnd,
                double? primary,DateTimeOffset? primaryEnd,string? identity=null){
                var week=Observe(id,"week",plan,now,at,weekly,weekEnd,stale,identity);
                var first=Observe(id,"short",plan,now,at,primary,primaryEnd,stale,identity);
                var best=new[]{week,first}.OfType<QuotaEstimate>().OrderByDescending(v=>v.Severity)
                    .ThenByDescending(v=>v.Exhausted==true)
                    .ThenByDescending(v=>v.EmptyAt!=null).ThenBy(v=>v.Risk?v.EmptyAt:0).FirstOrDefault();
                if(best!=null)output[id]=best;
            }
            var q=snapshot.Quotas;
            if(q?.Codex is {} codex){
                bool primary=Tab5Details.CodexHasFiveHour(codex.Plan);
                Add("codex",codex.Plan+":"+codex.ForecastIdentity,codex.UpdatedAt,codex.Stale,codex.WeeklyPercent,codex.WeeklyResetsAt,
                    primary?codex.PrimaryPercent:null,primary?codex.PrimaryResetsAt:null,codex.ForecastIdentity);
            }
            if(q?.Claude is {} claude)Add("claude",claude.Plan+":"+claude.ForecastIdentity,claude.UpdatedAt,claude.Stale,claude.WeeklyPercent,claude.WeeklyResetsAt,
                claude.PrimaryPercent,claude.PrimaryResetsAt);
            if(q?.Antigravity is {Status:"ok",UpdatedAt:{} stamp} google&&google.Groups.FirstOrDefault(g=>g.Id=="gemini") is {} gem){
                var weekly=gem.Windows.FirstOrDefault(v=>v.DurationSeconds==604800&&v.Disabled!=true);
                var primary=gem.Windows.FirstOrDefault(v=>v.DurationSeconds==18000&&v.Disabled!=true);
                Add("gemini",google.Source+":"+google.ForecastIdentity,stamp,google.Stale,100-weekly?.RemainingPercent,weekly?.ResetAt,
                    100-primary?.RemainingPercent,primary?.ResetAt);
            }
            var d=snapshot.DomesticQuotas;
            foreach(var item in new[]{("alibaba",d?.Alibaba),("kimi",d?.Kimi),("minimax",d?.MiniMax),("zhipu",d?.Zhipu),
                ("stepfun",d?.StepFun),("baidu",d?.Baidu),("xiaomi",d?.Xiaomi)}){
                var value=item.Item2;
                if(value is null||value.Balance!=null||value.UsedCost!=null||value.Plan?.Contains("PAYG",StringComparison.OrdinalIgnoreCase)==true)continue;
                Add(item.Item1,value.Plan,value.UpdatedAt,value.Stale,value.WeeklyPercent,value.WeeklyResetsAt,value.PrimaryPercent,value.PrimaryResetsAt);
            }
            foreach(var key in windows.Keys.Where(k=>!output.ContainsKey(k.Split('/')[0])).ToArray())windows.Remove(key);
            habits.Save(now);
            return output;
        }
    }
}
