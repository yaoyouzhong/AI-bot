namespace AIBotBridge;

internal sealed record DeviceDataDemand(HashSet<string> Sources,HashSet<string> Providers)
{
    internal HashSet<string> LegacyWebProviders {get;init;}=[];
    internal bool LegacyGoogleUsageAllowed {get;init;}
    internal static bool NeedsWeather(DeviceRegistry registry,Func<RegisteredDevice,bool> online) =>
        registry.Devices.Any(d=>d.Enabled && d.Sources.Contains("weather") && online(d));

    internal static bool Fresh(long now,long at,long ttl)=>at>0 && now>=at && now-at<ttl;
    internal static bool TabWeather(long now,long usb,long wifi,long ble,bool usbAuthorized) =>
        (usbAuthorized && Fresh(now,usb,15000)) || Fresh(now,wifi,8000) || Fresh(now,ble,15000);
    internal static bool EspWeather(EspConnectionMode mode,bool usbActive,long now,long lanAt) =>
        (mode!=EspConnectionMode.Wifi && usbActive) ||
        (mode!=EspConnectionMode.Usb && Fresh(now,lanAt,15000));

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
