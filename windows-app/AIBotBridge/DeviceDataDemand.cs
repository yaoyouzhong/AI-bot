namespace AIBotBridge;

internal sealed record DeviceDataDemand(HashSet<string> Sources,HashSet<string> Providers)
{
    internal HashSet<string> LegacyWebProviders {get;init;}=[];
    internal bool LegacyGoogleUsageAllowed {get;init;}
    internal static DeviceDataDemand From(DeviceRegistry registry,DisplayPolicy legacy,string domesticProvider,bool? legacyGoogle=null) {
        var sources=registry.Devices.Where(d=>d.Enabled).SelectMany(d=>d.Sources).ToHashSet(StringComparer.Ordinal);
        var providers=QuotaProviderSelection.Candidates(registry,legacyGoogle);
        // A disabled quota source or explicit provider selection must never be
        // overridden by the active ESP page. No registered devices retains
        // desktop configured defaults; registered-but-disabled means stop.
        if(registry.Devices.Length==0||providers.Count>0)sources.Add("quotas");else sources.Remove("quotas");
        return new(sources,providers){LegacyWebProviders=QuotaProviderSelection.LegacyWebCandidates(registry,legacyGoogle),LegacyGoogleUsageAllowed=legacyGoogle==true};
    }
}
