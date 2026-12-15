using AIBotBridge.MigratedDomestic;

namespace AIBotBridge;

// Local non-secret collection choices. Absence is automatic, explicit true or
// false overrides configuration defaults. Keep original legacy domestic array
// independently so an upgrade never silently enables a previously unchecked web vendor.
internal static class QuotaProviderSelection
{
    internal static bool? LegacyGoogleChoice(BridgeSettings settings)=>settings.Get(AntigravityQuota.Setting,"absent") switch {"true"=>true,"false"=>false,_=>null};
    internal static Dictionary<string,bool> Overrides(RegisteredDevice device,bool? legacyGoogle)
    {
        if(device.QuotaProviderOverrides is {} saved)return new(saved,StringComparer.Ordinal);
        var choices=DeviceRegistryStore.DomesticProviderIds.ToDictionary(id=>id,id=>device.Providers.Contains(id),StringComparer.Ordinal);
        if(legacyGoogle is bool enabled)choices["antigravity"]=enabled;
        return choices;
    }
    internal static bool Candidate(RegisteredDevice device,string id,bool? legacyGoogle)
    {
        if(!device.Enabled||!device.Sources.Contains("quotas"))return false;
        var choices=Overrides(device,legacyGoogle);
        return !choices.TryGetValue(id,out bool explicitChoice)||explicitChoice;
    }
    internal static bool Checked(RegisteredDevice device,string id,bool? legacyGoogle,ProviderConfigurationStatus configured)
    {
        var choices=Overrides(device,legacyGoogle);
        return choices.TryGetValue(id,out bool selected)?selected:ProviderConfigurationPresentation.IsConfigured(configured);
    }
    internal static HashSet<string> Candidates(DeviceRegistry registry,bool? legacyGoogle)
    {
        if(registry.Devices.Length==0)return DeviceRegistryStore.ProviderIds.Where(id=>id!="antigravity"||legacyGoogle!=false).ToHashSet(StringComparer.Ordinal);
        return DeviceRegistryStore.ProviderIds.Where(id=>registry.Devices.Any(d=>Candidate(d,id,legacyGoogle))).ToHashSet(StringComparer.Ordinal);
    }
    internal static HashSet<string> LegacyWebCandidates(DeviceRegistry registry,bool? legacyGoogle)=>
        DeviceRegistryStore.DomesticProviderIds.Where(id=>registry.Devices.Any(d=>d.Providers.Contains(id)&&Candidate(d,id,legacyGoogle))).ToHashSet(StringComparer.Ordinal);
    internal static HashSet<string> SelectedForDevice(RegisteredDevice device,bool? legacyGoogle,IReadOnlyDictionary<string,ProviderConfigurationStatus> configuration)=>
        device.Enabled&&device.Sources.Contains("quotas")?DeviceRegistryStore.ProviderIds.Where(id=>Checked(device,id,legacyGoogle,configuration.GetValueOrDefault(id,ProviderConfigurationStatus.Unconfirmed))).ToHashSet(StringComparer.Ordinal):[];
    internal static Dictionary<string,bool> Tab5Flags(RegisteredDevice device,bool? legacyGoogle,IReadOnlyDictionary<string,ProviderConfigurationStatus> configuration)
    {
        var choices=Overrides(device,legacyGoogle);
        var flags=new Dictionary<string,bool>(StringComparer.Ordinal);
        foreach(var id in DeviceRegistryStore.ProviderIds) {
            if(!device.Enabled||!device.Sources.Contains("quotas")||!choices.GetValueOrDefault(id,true))flags[id]=false;
            else if(configuration.TryGetValue(id,out var state)&&state!=ProviderConfigurationStatus.Unconfirmed)
                flags[id]=ProviderConfigurationPresentation.IsConfigured(state);
        }
        return flags;
    }
    internal static StatusSnapshot Project(StatusSnapshot s,IReadOnlySet<string> ids)
    {
        T? Pick<T>(string id,T? value) where T:class=>ids.Contains(id)?value:null;
        return s with {
            Quotas=s.Quotas is {} q?new(Pick("claude",q.Claude),Pick("codex",q.Codex),Pick("antigravity",q.Antigravity)):null,
            DomesticQuotas=s.DomesticQuotas is {} d?new(Pick("qwen",d.Alibaba),Pick("kimi",d.Kimi),Pick("minimax",d.MiniMax),Pick("deepseek",d.DeepSeek),Pick("zhipu",d.Zhipu),Pick("stepfun",d.StepFun),Pick("baidu",d.Baidu),Pick("xiaomi",d.Xiaomi)):null,
            QuotaProviderSelection=ids.ToHashSet(StringComparer.Ordinal)
        };
    }
}

// Cancels provider-scoped automatic work on a selection update, including a
// delayed retry from a lease which was disabled and quickly re-enabled.
internal sealed class QuotaCollectionGate : IDisposable
{
    private readonly object _sync=new();
    private readonly Dictionary<string,CancellationTokenSource> _enabled=new(StringComparer.Ordinal);
    internal void Set(IEnumerable<string> requested)
    {
        var next=requested.ToHashSet(StringComparer.Ordinal);CancellationTokenSource[] removed;
        lock(_sync){removed=_enabled.Where(pair=>!next.Contains(pair.Key)).Select(pair=>pair.Value).ToArray();
            foreach(var id in _enabled.Keys.Where(id=>!next.Contains(id)).ToArray())_enabled.Remove(id);
            foreach(var id in next)if(!_enabled.ContainsKey(id))_enabled[id]=new();}
        foreach(var stop in removed){stop.Cancel();stop.Dispose();}
    }
    internal bool Contains(string id){lock(_sync)return _enabled.ContainsKey(id);}
    internal CancellationTokenSource? Lease(string id,CancellationToken parent=default){lock(_sync)return _enabled.TryGetValue(id,out var stop)?CancellationTokenSource.CreateLinkedTokenSource(stop.Token,parent):null;}
    public void Dispose()=>Set([]);
}
