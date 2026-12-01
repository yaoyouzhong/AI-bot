using System.Security.Cryptography;
using System.Text;
using Settings = AIBotBridge.MigratedWeather.Settings;

namespace AIBotBridge.MigratedDomestic;

sealed partial class DomesticQuotaService
{
    private readonly Func<string>? _xiaomiTestKey;
    private readonly HttpClient? _xiaomiTestClient;

    internal DomesticQuotaService() { }

    internal DomesticQuotaService(Func<string> testKey, HttpClient testClient)
    {
        if (!AppPaths.IsPublicSelfTest) throw new InvalidOperationException("An isolated profile is required.");
        _xiaomiTestKey = testKey;
        _xiaomiTestClient = testClient;
    }

    internal bool XiaomiUsesApi => Settings.Get("mimo_quota_source") == "api";

    internal void SelectXiaomiSource(bool api)
    {
        lock (_lock)
        {
            Settings.Set("mimo_quota_source", api ? "api" : "web");
            _backoffUntil.Remove("xiaomi");
            _lastRefreshAttempt.Remove("xiaomi:api");
            _lastRefreshAttempt.Remove("xiaomi:web");
            RefreshHealth.Recover("xiaomi");
        }
    }

    private bool XiaomiRequestCurrent(string key) => XiaomiUsesApi && ApiKey("xiaomi") == key;
    private static string XiaomiKeyScope(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));

    internal DomesticProviderQuotaSnapshot? XiaomiDisplay(DomesticQuotaSnapshot snapshot, DateTimeOffset now)
        => XiaomiUsesApi ? XiaomiApiDisplay(snapshot, now)
            : XiaomiQuota.Snapshot(snapshot.XiaomiPlanPct, snapshot.XiaomiFetchedAt,
                snapshot.XiaomiPlanResetAt, snapshot.XiaomiPlanWindowSeconds);

    internal DomesticProviderQuotaSnapshot? XiaomiApiDisplay(DomesticQuotaSnapshot snapshot, DateTimeOffset now)
    {
        if (snapshot.XiaomiApiQuota is not { PlanResetsAt: { } end } quota) return null;
        var key = ApiKey("xiaomi");
        if (!XiaomiPlanApi.IsPersonalKey(key) || snapshot.XiaomiApiKeyScope != XiaomiKeyScope(key)) return null;
        return now >= end ? quota with { PlanPercent = null, PlanResetsAt = null, PlanWindowSeconds = null, Stale = true } : quota;
    }
}
