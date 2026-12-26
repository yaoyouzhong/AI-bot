namespace AIBotBridge;

// Percentages are points of the full window. No token or API balance conversion.
internal sealed record QuotaEstimate(string Window,long Reset,long? EmptyAt,double? Daily,bool Risk);
internal sealed class QuotaForecast
{
    private sealed record Reading(DateTimeOffset At,double Used);
    private sealed class Series
    {
        internal readonly List<Reading> Points=[];
        internal string? Plan;
        internal long Reset;
        internal int RiskSamples;
    }
    private readonly Dictionary<string,Series> windows=[];
    private readonly object gate=new();
    private static readonly TimeSpan Gap=TimeSpan.FromMinutes(11);
    private QuotaEstimate? Observe(string id,string window,string? plan,DateTimeOffset now,DateTimeOffset at,
        double? used,DateTimeOffset? reset,bool stale)
    {
        var key=id+"/"+window;
        if(stale||used is not (>=0 and <=100)||reset is null||reset<=now||at>now.AddSeconds(30)||now-at>Gap){
            windows.Remove(key);return null;
        }
        long end=reset.Value.ToUnixTimeSeconds();
        if(!windows.TryGetValue(key,out var s)||s.Plan!=plan||Math.Abs(s.Reset-end)>60||
           s.Points.Count>0&&(at-s.Points[^1].At>Gap||at<s.Points[^1].At||used.Value<s.Points[^1].Used)){
            s=windows[key]=new(){Plan=plan,Reset=end};
            if(id=="codex"){
                var rows=QuotaHistory.Shared.Read();
                if(rows.LastOrDefault() is {} latest&&latest.At==at&&!string.IsNullOrEmpty(latest.AccountFingerprint)){
                    foreach(var row in rows.Reverse().Skip(1)){
                        var previous=window=="week"?row.Weekly:row.FiveHour;
                        var previousReset=window=="week"?row.WeeklyReset:row.FiveHourReset;
                        if(row.AccountFingerprint!=latest.AccountFingerprint||row.Plan!=latest.Plan||previousReset!=reset||
                           row.At>=at||at-row.At>TimeSpan.FromHours(24)||previous is not (>=0 and <=100)||
                           (s.Points.LastOrDefault()?.At??at)-row.At>Gap||previous>(s.Points.LastOrDefault()?.Used??used))break;
                        s.Points.Add(new(row.At,previous.Value));
                    }
                    s.Points.Reverse();
                }
            }
        }
        var points=s.Points;
        bool added=points.Count==0||points[^1].At!=at;
        if(added)points.Add(new(at,used.Value));
        var horizon=window=="week"?24:2;
        points.RemoveAll(p=>at-p.At>TimeSpan.FromHours(horizon));
        if(points.Count>1441)points.RemoveRange(0,points.Count-1441);
        var span=at-points[0].At;
        double left=100-used.Value,delta=used.Value-points[0].Used;
        // Multiple distinct observations and a meaningful movement protect against rounded readings.
        if(points.Count<4||span.TotalMinutes<(window=="week"?30:15)||delta<0.25){
            s.RiskSamples=0;return new(window,s.Reset,null,null,false);
        }
        long empty=at.AddSeconds(Math.Ceiling(span.TotalSeconds*left/delta)).ToUnixTimeSeconds();
        var remaining=(reset.Value-now).TotalDays;
        double? budget=window=="week"?Math.Floor(left/Math.Max(1,remaining)*10)/10:null;
        bool early=empty+300<s.Reset;
        if(added)s.RiskSamples=early?Math.Min(2,s.RiskSamples+1):0;
        return new(window,s.Reset,empty,budget,early&&s.RiskSamples>=2);
    }

    internal Dictionary<string,QuotaEstimate> Capture(StatusSnapshot snapshot)
    {
        lock(gate){
            var output=new Dictionary<string,QuotaEstimate>();
            var now=snapshot.CapturedAt;
            void Add(string id,string? plan,DateTimeOffset at,bool stale,double? weekly,DateTimeOffset? weekEnd,
                double? primary,DateTimeOffset? primaryEnd){
                var week=Observe(id,"week",plan,now,at,weekly,weekEnd,stale);
                var first=Observe(id,"short",plan,now,at,primary,primaryEnd,stale);
                var best=new[]{week,first}.OfType<QuotaEstimate>().OrderByDescending(v=>v.Risk)
                    .ThenByDescending(v=>v.EmptyAt!=null).ThenBy(v=>v.Risk?v.EmptyAt:0).FirstOrDefault();
                if(best!=null)output[id]=best;
            }
            var q=snapshot.Quotas;
            if(q?.Codex is {} codex){
                bool primary=Tab5Details.CodexHasFiveHour(codex.Plan);
                Add("codex",codex.Plan+":"+codex.ForecastIdentity,codex.UpdatedAt,codex.Stale,codex.WeeklyPercent,codex.WeeklyResetsAt,
                    primary?codex.PrimaryPercent:null,codex.PrimaryResetsAt);
            }
            if(q?.Claude is {} claude)Add("claude",claude.Plan,claude.UpdatedAt,claude.Stale,claude.WeeklyPercent,claude.WeeklyResetsAt,
                claude.PrimaryPercent,claude.PrimaryResetsAt);
            if(q?.Antigravity is {Status:"ok",UpdatedAt:{} stamp} google&&google.Groups.FirstOrDefault(g=>g.Id=="gemini") is {} gem){
                var weekly=gem.Windows.FirstOrDefault(v=>v.DurationSeconds==604800&&v.Disabled!=true);
                var primary=gem.Windows.FirstOrDefault(v=>v.DurationSeconds==18000&&v.Disabled!=true);
                Add("gemini",google.Source,stamp,google.Stale,100-weekly?.RemainingPercent,weekly?.ResetAt,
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
            return output;
        }
    }
}
