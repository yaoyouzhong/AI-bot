using System.Text.Json;

namespace AIBotBridge;

internal sealed class MigratedDomesticBridge : IDisposable
{
    private readonly MigratedDomestic.DomesticQuotaService _service = new();
    private readonly DomesticQuotaSnapshot? _fallback = new DomesticQuotaService().Snapshot;
    private readonly DateTimeOffset _startedAt = DateTimeOffset.UtcNow;
    private readonly WebQuotaSchedule _webSchedule = new();
    private DisplayPolicy? _monitorPolicy;
    private string[] _webProviders = [];
    private string[] _apiProviders = [];
    private DateTimeOffset _nextApiRefresh;
    private static readonly string[] Providers = ["qwen", "kimi", "minimax", "deepseek", "zhipu", "stepfun", "baidu", "xiaomi"];
    private HashSet<string>? _selected;
    private HashSet<string> _legacyWeb=[];
    private IReadOnlyDictionary<string,MigratedDomestic.ProviderConfigurationStatus> _configuration=new Dictionary<string,MigratedDomestic.ProviderConfigurationStatus>();
    private readonly QuotaCollectionGate _collection=new();
    internal IReadOnlyDictionary<string,MigratedDomestic.ProviderConfigurationStatus> ConfigurationSnapshot=>Volatile.Read(ref _configuration);
    internal MigratedDomestic.ProviderConfigurationStatus LocalConfigurationStatus(string id)=>_service.LocalConfigurationStatus(id);
    internal void SetCollectionSelection(IEnumerable<string> selected,IEnumerable<string> legacyWeb){
        var ids=selected.Where(Providers.Contains).ToHashSet(StringComparer.Ordinal);
        _legacyWeb=legacyWeb.Where(ids.Contains).ToHashSet(StringComparer.Ordinal);
        var previous=Volatile.Read(ref _selected);
        Volatile.Write(ref _selected,ids);_collection.Set(ids);
        if(previous is null||!previous.SetEquals(ids))lock(_displayLock)_display=null;
        _service.AutomaticCollectionAllowed=id=>_collection.Contains(id);
        _service.StopDisabledBackgroundCollection();
    }
    internal Func<HashSet<string>>? DeviceProviders {get;set;}
    internal Func<bool> Tab5Paired { get; set; } = () => false;

    private static readonly JsonSerializerOptions DisplayJson = new() { IncludeFields = true };
    private readonly object _displayLock = new();
    private sealed record DisplayCache(DomesticQuotaSnapshot Value, MigratedDomestic.DomesticQuotaSnapshot Source,
        bool XiaomiUsesApi, (long Data, long Settings, long Health) Version, string[] WebProviders,
        DateTimeOffset BuiltAt, DateTimeOffset ValidUntil);
    private DisplayCache? _display;

    internal DomesticQuotaSnapshot Snapshot => CaptureDisplay(DateTimeOffset.UtcNow);

    internal DomesticQuotaSnapshot CaptureDisplay(DateTimeOffset now)
    {
        lock (_displayLock)
        {
            var version = (_service.Revision, BridgeSettings.Revision, _service.RefreshHealth.Revision);
            var webProviders = Volatile.Read(ref _webProviders);
            var cache = _display;
            if (cache is null || cache.Version != version || cache.WebProviders != webProviders ||
                now < cache.BuiltAt || now >= cache.ValidUntil)
            {
                var settings = BridgeSettings.Load();
                var source = _service.DisplaySource();
                var legacy = LegacyDisplayCache.ParseDomestic(JsonSerializer.SerializeToElement(source, DisplayJson));
                var validUntil = now.AddSeconds(30); // Also pick up external settings edits.
                void ExpireAt(DateTimeOffset at) { if (at > now && at < validUntil) validUntil = at; }
                DomesticProviderQuotaSnapshot? Pick(DomesticProviderQuotaSnapshot? value,
                    DomesticProviderQuotaSnapshot? fallback = null, string? healthKey = null)
                {
                    if (value is null || fallback is not null && fallback.UpdatedAt > value.UpdatedAt) value = fallback;
                    if (value is null) return null;
                    int staleSeconds = WebQuotaSchedule.StaleSeconds(webProviders, value.Provider);
                    ExpireAt(value.UpdatedAt.AddSeconds(staleSeconds));
                    return DisplayState(value, healthKey, now, staleSeconds);
                }
                DomesticProviderQuotaSnapshot? Selected(string provider, DomesticProviderQuotaSnapshot? wallet,
                    DomesticProviderQuotaSnapshot? fallback = null)
                {
                    string product = _service.Product(provider, settings, source);
                    bool plan = provider == "qwen" ? product == "coding" : CodingPlanSources.IsPlan(product);
                    return plan ? Pick(source.Plans.GetValueOrDefault(CodingPlanSources.Key(provider, product)))
                        : provider == "zhipu" ? ZhipuBalance.Normalize(Pick(wallet, fallback)) : Pick(wallet, fallback);
                }
                var deepSeek = DeepSeekWebDisplay(source, now);
                if (deepSeek is { } web) {
                    ExpireAt(web.UpdatedAt);
                    if (web.UsedCost.HasValue) ExpireAt(web.UpdatedAt.AddHours(24).AddTicks(1));
                }
                bool xiaomiApi = settings.Get("mimo_quota_source") == "api";
                var xiaomiWeb = xiaomiApi ? null : XiaomiQuota.Snapshot(source.XiaomiPlanPct, source.XiaomiFetchedAt,
                    source.XiaomiPlanResetAt, source.XiaomiPlanWindowSeconds);
                var value = new DomesticQuotaSnapshot(Selected("qwen", legacy.Alibaba, _fallback?.Alibaba),
                    Pick(legacy.Kimi, _fallback?.Kimi), Pick(legacy.MiniMax, _fallback?.MiniMax),
                    Pick(deepSeek, healthKey: "deepseek-web"), Selected("zhipu", source.Zhipu, _fallback?.Zhipu),
                    Selected("stepfun", source.StepFun), Selected("baidu", source.Baidu), Pick(xiaomiWeb));
                _display = cache = new(value, source, xiaomiApi, version, webProviders, now, validUntil);
            }
            if (!cache.XiaomiUsesApi) return cache.Value;
            // Credential Manager can rotate a key outside the application.
            var api = _service.XiaomiApiDisplay(cache.Source, now);
            return api is null ? cache.Value : cache.Value with { Xiaomi = DisplayState(api, "xiaomi", now, WebQuotaSchedule.ApiStaleSeconds) };
        }
    }

    private DomesticProviderQuotaSnapshot DisplayState(DomesticProviderQuotaSnapshot value, string? healthKey,
        DateTimeOffset now, int staleSeconds)
    {
        string id=value.Provider=="alibaba"?"qwen":value.Provider;
        bool stale = (Volatile.Read(ref _selected) is not null&&!_collection.Contains(id))||
            (value.Provider == "xiaomi" && value.Stale) ||
            _service.RefreshHealth.Failed(healthKey ?? (value.Provider == "alibaba" ? "qwen" : value.Provider)) ||
            value.UpdatedAt < _startedAt || now - value.UpdatedAt >= TimeSpan.FromSeconds(staleSeconds);
        return value with { Plan = CodingPlanSources.DisplayName(value.Plan), Stale = stale };
    }

    // Devices use one web response for both amounts, independently of an API key.
    internal static DomesticProviderQuotaSnapshot? DeepSeekWebDisplay(MigratedDomestic.DomesticQuotaSnapshot source, DateTimeOffset now)
    {
        if (source.DeepSeekWebBalance is not double balance || !double.IsFinite(balance)
            || source.DeepSeekWebCurrency is not ("CNY" or "USD") || source.DeepSeekWebFetchedAt is not DateTime fetched)
            return null;
        var updated = new DateTimeOffset(DateTime.SpecifyKind(fetched, DateTimeKind.Utc));
        double? cost = source.DeepSeekWebUsedCost is double used && used >= 0 && double.IsFinite(used)
            && source.DeepSeekWebUsedCostFetchedAt == fetched && now >= updated && now - updated <= TimeSpan.FromHours(24) ? used : null;
        return new("deepseek", "网页余额", null, null, null, null, balance, cost, source.DeepSeekWebCurrency, updated, false);
    }
    // Called by the tray's UI timer: WebView2 and its window remain on the STA.
    private HashSet<string> Requested(DisplayPolicy policy, bool paired)
    {
        if(Volatile.Read(ref _selected) is {} selected)return new(selected,StringComparer.Ordinal);
        if (DeviceProviders is not null) return DeviceProviders();
        return QuotaMonitoringPolicy.Monitored(policy, BridgeSettings.Load().Get("domestic_provider", "alibaba"), _ => true, paired);
    }

    private sealed record ProviderPlan(HashSet<string> Requested, bool Paired, long Settings, long Data,
        HashSet<string> Monitored, string[] Api, string[] Web);
    private ProviderPlan? _plan;
    private Task<ProviderPlan>? _checkingPlan;
    private DateTimeOffset _reviewPlanAt, _retryPlanAt;

    private ProviderPlan CheckProviders(HashSet<string> requested, bool paired, long settings, long data)
    {
        var configuration=Providers.ToDictionary(p=>p,p=>_service.LocalConfigurationStatus(p),StringComparer.Ordinal);
        Volatile.Write(ref _configuration,configuration);
        var api = Providers.Where(p => requested.Contains(p) && _service.HasOfficialApi(p)).ToHashSet();
        var legacy=_legacyWeb;
        bool AuthorizedWeb(string p)=>_service.HasWebAuthorizationEvidence(p)||(Volatile.Read(ref _selected) is null||legacy.Contains(p))&&_service.WasAuthorized(p);
        var monitored = Providers.Where(p=>requested.Contains(p)&&(api.Contains(p)||AuthorizedWeb(p))).ToHashSet();
        var web = QuotaMonitoringPolicy.OrderWeb(Providers.Where(p => monitored.Contains(p) && AuthorizedWeb(p) &&
            (p == "deepseek" || (p == "xiaomi" ? !_service.XiaomiUsesApi : !api.Contains(p))) &&
            !(p is "stepfun" or "baidu" && !_service.SelectedIsPlan(p))), paired);
        return new(requested, paired, settings, data, monitored, api.ToArray(), web);
    }

    internal void RefreshNext(DisplayPolicy policy)
    {
        _monitorPolicy = policy;
        bool paired = Tab5Paired();
        var requested = Requested(policy, paired);
        long settings = BridgeSettings.Revision, data = _service.Revision;
        if (_checkingPlan is { IsCompleted: true } ready)
        {
            _checkingPlan = null;
            try
            {
                _plan = ready.GetAwaiter().GetResult();
                _reviewPlanAt = DateTimeOffset.UtcNow.AddSeconds(30);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
            {
                _retryPlanAt = DateTimeOffset.UtcNow.AddSeconds(5);
                Tab5LocalDiagnostics.Write("QUOTA_PROVIDER_CHECK failed=" + ex.GetType().Name);
            }
        }
        bool current = _plan is { } plan && plan.Paired == paired && plan.Settings == settings &&
            plan.Data == data && plan.Requested.SetEquals(requested);
        if ((!current || DateTimeOffset.UtcNow >= _reviewPlanAt) && _checkingPlan is null && DateTimeOffset.UtcNow >= _retryPlanAt)
            _checkingPlan = Task.Run(() => CheckProviders(requested, paired, settings, data));
        if (!current) { _plan = null; return; }
        var web = _plan!.Web;
        if (!_webProviders.AsSpan().SequenceEqual(web)) Volatile.Write(ref _webProviders, web);
        var now = DateTimeOffset.UtcNow;
        if (!_apiProviders.AsSpan().SequenceEqual(_plan.Api)) {
            _apiProviders = _plan.Api;
            _nextApiRefresh = DateTimeOffset.MinValue;
        }
        if (now >= _nextApiRefresh) {
            _nextApiRefresh = now.AddMinutes(2);
            foreach (var provider in _plan.Api) RefreshSelected(provider);
        }
        if (_webSchedule.TakeDue(web, now) is { } due) RefreshSelected(due, webOnly: true);
    }
    internal void RefreshNow()
    {
        var paired = Tab5Paired();
        var plan = CheckProviders(Requested(_monitorPolicy ?? DisplayModes.Load(BridgeSettings.Load()), paired), paired, BridgeSettings.Revision, _service.Revision);
        foreach (var provider in plan.Api) RefreshSelected(provider,force:true);
        var web=plan.Web.FirstOrDefault();
        if (web is not null) {
            _webSchedule.Record(web, DateTimeOffset.UtcNow);
            RefreshSelected(web,force:true,webOnly:true);
        }
    }
    private void RefreshSelected(string provider,bool force=false,bool webOnly=false){
        if(Volatile.Read(ref _selected) is null){_service.Refresh(provider,force,webOnly);return;}
        var lease=_collection.Lease(provider);if(lease is null)return;
        _service.Refresh(provider,force,webOnly,lease);
    }
    internal string? TakeRefreshWarning(DomesticQuotaSnapshot? snapshot)
    {
        if (_plan is null || snapshot is null) return null;
        var monitored = _plan.Monitored;
        var uptime = DateTimeOffset.UtcNow - _startedAt;
        if (uptime.TotalSeconds >= WebQuotaSchedule.ApiStaleSeconds) {
            var s=snapshot;
            foreach(var q in new[]{s.Alibaba,s.Kimi,s.MiniMax,s.DeepSeek,s.Zhipu,s.StepFun,s.Baidu,s.Xiaomi}) {
                if(q is null) continue;
                var provider=q.Provider=="alibaba"?"qwen":q.Provider;
                var healthKey=provider=="deepseek"?"deepseek-web":provider;
                if(monitored.Contains(provider) && q.Stale && uptime.TotalSeconds >= WebQuotaSchedule.StaleSeconds(_plan.Web, provider) && !_service.RefreshHealth.Failed(healthKey)) _service.RefreshHealth.Fail(healthKey,
                    $"{MigratedDomestic.DomesticProviderCatalog.All.First(p=>p.Id==provider).Name} 额度暂未更新，正在自动重试并显示旧数据。可打开国产模型额度设置查看详情。");
            }
        }
        return _service.RefreshHealth.TakeWarning(provider => monitored.Contains(provider)
            || provider=="deepseek-web" && monitored.Contains("deepseek"),
            provider => provider == "deepseek-web" || provider != "deepseek" && _plan.Web.Contains(provider)
                ? TimeSpan.FromSeconds(WebQuotaSchedule.WebStaleSeconds) : _service.RefreshHealth.WarningDelay);
    }
    internal LocalSubscriptionQuotaAccess? LocalSubscriptionQuotas {get=>_service.LocalSubscriptionQuotas;set=>_service.LocalSubscriptionQuotas=value;}
    internal void OpenAuthorization(string provider = "qwen") => _service.OpenAuthorization(provider);
    internal void ApplyCapturedResponse(string provider, string json)
    {
        if(provider=="xiaomi") {
            using var doc=JsonDocument.Parse(json);
            _service.SetXiaomi(XiaomiQuota.ParseSnapshot(doc.RootElement)); return;
        }
        var value = DomesticQuotaService.Parse(provider, json);
        switch (value.Provider)
        {
            case "alibaba": _service.SetQwen(value.PlanPercent!.Value, value.Plan, value.PlanResetsAt, value.PlanExpiresAt,value.PlanWindowSeconds); break;
            case "kimi": _service.SetKimi(value); break;
            case "minimax": _service.SetMiniMax(value.WeeklyPercent!.Value, value.PrimaryPercent, value.Plan, value.WeeklyResetsAt, value.PrimaryResetsAt, value.PlanExpiresAt,
                value.PrimaryWindowSeconds,value.WeeklyWindowSeconds); break;
            case "zhipu": _service.SetZhipu(value); break;
            case "deepseek": _service.SetDeepSeekWeb(value.Balance!.Value, value.Currency, null, null, value.UsedCost); break;
        }
    }
    public void Dispose(){_collection.Dispose();_service.DisposeBrowser();}
}
