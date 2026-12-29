using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AIBotBridge;

internal sealed record QuotaAlert(string Key,string Title,string Message);

// Remember the highest announced level until the provider resets the window.
// A new time estimate, a reconnect or a dip in severity must not re-arm it.
internal sealed class QuotaEscalations
{
    internal const string FileName="quota-alerts-v1.json";
    private sealed record Seen(string Scope,long Reset,int Level);
    private readonly List<Seen> seen=Load();
    private bool dirty;
    private DateTimeOffset retryAfter;
    private static List<Seen> Load()
    {
        try {
            var entries=UserPreferenceFile.Read<List<Seen>>(FileName);
            if(entries is { Count: <=128 } && entries.All(s=>s is { Scope.Length:64, Reset:>0, Level:3 or 4 }))
                return entries;
        } catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException) {
            System.Diagnostics.Trace.TraceWarning("Quota notification history unavailable: {0}",e.GetType().Name);
        }
        return [];
    }

    private void Save(DateTimeOffset at)
    {
        if(!dirty||at<retryAfter)return;
        try {
            UserPreferenceFile.Write(FileName,seen);
            dirty=false;
        } catch(Exception e) when(e is IOException or UnauthorizedAccessException) {
            retryAfter=at.AddMinutes(1);
            System.Diagnostics.Trace.TraceWarning("Quota notification history not saved: {0}",e.GetType().Name);
        }
    }

    internal QuotaAlert? Capture(StatusSnapshot status,bool en)
    {
        long now=status.EpochUtc;
        dirty|=seen.RemoveAll(entry=>entry.Reset<=now)>0;
        var changes=new List<(string Key,string Provider,QuotaEstimate Value)>();
        if(status.Forecasts!=null)foreach(var (id,v) in status.Forecasts) {
            if(id is not ("codex" or "claude" or "gemini") || !v.Risk || v.Severity<3 || v.Reset<=now)continue;
            var q=status.Quotas;
            string? account=id switch {
                "codex"=>q?.Codex?.ForecastIdentity??q?.Codex?.Plan,
                "claude"=>q?.Claude?.ForecastIdentity??q?.Claude?.Plan,
                _=>q?.Antigravity?.ForecastIdentity??q?.Antigravity?.Source
            };
            string scope=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{id}/{v.Window}/{account}")));
            int index=seen.FindIndex(s=>s.Scope==scope && Math.Abs(s.Reset-v.Reset)<=60);
            if(index>=0 && seen[index].Level>=v.Severity)continue;
            if(index>=0)seen.RemoveAt(index);
            if(seen.Count>=128)seen.RemoveAt(0);
            seen.Add(new(scope,v.Reset,v.Severity));
            dirty=true;
            string name=id switch {"codex"=>"Codex","claude"=>"Claude",_=>"Gemini"};
            changes.Add(($"{scope}-{v.Reset}-{v.Severity}",name,v));
        }
        Save(status.CapturedAt);
        if(changes.Count==0)return null;
        // A tray icon has one balloon. Group simultaneous changes to avoid replacement.
        var sorted=changes.OrderByDescending(c=>c.Value.Severity).ToArray();
        string key=string.Join("/",sorted.Select(c=>c.Key));
        string Period(QuotaEstimate v)=>v.Window=="week"?(en?"weekly":"周额度"):(en?"5h":"5小时额度");
        string Label(QuotaEstimate v)=>v.Exhausted==true?(en?"L4 Exhausted":"4级 已耗尽"):
            v.Severity==4?(en?"L4 Critical":"4级 即将耗尽"):(en?"L3 Tight":"3级 额度紧张");
        string Action(QuotaEstimate v)=>v.Exhausted==true?(en?"Switch models or wait for reset":"请切换模型或等待重置"):
            v.Severity==4?(en?"Save quota for essential tasks":"建议为重要任务保留额度"):
            (en?"Consider switching models":"建议切换模型");
        if(sorted.Length>1){
            var lines=sorted.Select(c=>$"{c.Provider} · {Period(c.Value)} · {Label(c.Value)} · {Action(c.Value)}");
            return new(key,en?"Quota alerts":"额度预警",string.Join(Environment.NewLine,lines));
        }
        var (_,provider,estimate)=sorted[0];
        string title=$"{provider} · {Label(estimate)}";
        string detail=$"{Period(estimate)} · {Action(estimate)}";
        if(estimate.EmptyAt is long end && end>now && end<estimate.Reset && estimate.Exhausted!=true){
            string time=estimate.TimeLeft(now,en);
            detail+=en?$" · About {time} left":$" · 预计可用 {time}";
        }
        return new(key,title,detail);
    }
}
