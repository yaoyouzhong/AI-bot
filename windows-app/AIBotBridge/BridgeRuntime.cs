namespace AIBotBridge;

internal sealed class BridgeRuntime : IDisposable
{
    private readonly CancellationTokenSource _shutdown = new();
    private readonly MigratedWeatherService _weather;
    private readonly StockService _stocks;
    private readonly QuotaService _quotas;
    private readonly MigratedDomesticBridge _domesticQuotas;
    private readonly SystemMetricsService _systemMetrics;
    private readonly NowPlayingService _music;
    private readonly RuntimeHealthService _health;
    private readonly LocalizedTextResources _localizedText = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string,CollectorWorker> _workers = new();
    private HashSet<string> _sources=DeviceRegistryStore.SourceIds.ToHashSet();
    private readonly Func<string,CancellationToken,Task>? _collector;
    private readonly SemaphoreSlim _demandGate=new(1,1);
    internal string[] ActiveCollectors=>_workers.Keys.Order().ToArray();
    internal int FaultedCollectors=>_workers.Values.Count(w=>w.Faulted);
    internal bool MonitorExpected=>_workers.ContainsKey("health")&&_health.Options.Enabled;
    internal Func<RuntimeHealthCheck?>? GuardCheck {get;set;}
    private DisplayPolicy? _displayPolicy;
    private readonly AutoFollowTracker _follow=new();
    internal void SetDisplayPolicy(DisplayPolicy policy) => _displayPolicy = policy;
    internal event Action? MusicArtworkChanged {add=>_music.ArtworkChanged+=value;remove=>_music.ArtworkChanged-=value;}
    internal string MusicDiagnostic => _music.Diagnostic;
    internal MusicSnapshot? Music => _music.Snapshot;
    internal Task AcceptBrowserArtworkAsync(string json,CancellationToken token)=>_music.AcceptBrowserArtworkAsync(json,token);

    internal BridgeRuntime(bool startRefresh = true,Func<string,CancellationToken,Task>? collector=null)
    {
        _collector=collector;
        var settings = BridgeSettings.Load();
        _weather = new MigratedWeatherService();
        _stocks = new StockService(settings);
        _quotas = new QuotaService();
        _domesticQuotas = new MigratedDomesticBridge();
        _domesticQuotas.LocalSubscriptionQuotas = new(
            ()=>_quotas.Snapshot,()=>_quotas.ConfigurationSnapshot,ReadConfigurationForSettings,
            ()=>GoogleQuotaSelected,RefreshGoogleQuotaAsync,()=>_quotas.Antigravity.LastDiagnostic);
        _systemMetrics = new SystemMetricsService();
        _music = new NowPlayingService();
        _health = new RuntimeHealthService(()=>_systemMetrics.Snapshot);
        if(startRefresh)StartCollectors(_sources);
    }
    private void StartCollectors(HashSet<string> sources) {
        foreach(var (name,run) in new (string,Func<CancellationToken,Task>)[]{("weather",_weather.RunAsync),("stocks",_stocks.RunAsync),("quotas",_quotas.RunAsync),("system",_systemMetrics.RunAsync),("music",_music.RunAsync),("health",_health.RunAsync)}) {
            if(!sources.Contains(name=="health"?"system":name)||_workers.ContainsKey(name))continue;
            _workers[name]=new CollectorWorker(name,_collector is null?run:token=>_collector(name,token),_shutdown.Token);
        }
    }
    internal async Task ApplyDemandAsync(DeviceDataDemand demand) {
        _quotas.SetSelection(demand.Providers,demand.LegacyGoogleUsageAllowed);
        _domesticQuotas.SetCollectionSelection(demand.Providers,demand.LegacyWebProviders);
        await _demandGate.WaitAsync();try {
            foreach(string key in _workers.Keys.Where(k=>!demand.Sources.Contains(k=="health"?"system":k)).ToArray()) {
                var worker=_workers[key];worker.Stop.Cancel();try{await worker.Run;}catch(OperationCanceledException) when(worker.Stop.IsCancellationRequested){}finally{worker.Stop.Dispose();_workers.TryRemove(key,out _);}
            }
            _sources=new(demand.Sources);StartCollectors(_sources);
        }finally{_demandGate.Release();}
    }

    internal StatusSnapshot Capture()
    {
        var now=DateTimeOffset.Now;
        var activity=_sources.Contains("activity")?SessionActivityReader.Capture():new StatusSnapshot(1,now.ToString("HH:mm:ss"),now.ToUnixTimeSeconds(),(int)now.Offset.TotalSeconds,now,new ToolState("idle",null),new ToolState("idle",null));
        // Bound the display interruption, without changing the underlying task or unread state.
        // The same snapshot drives the desktop preview, USB and LAN devices.
        activity=DisplayModes.ExpireCompletionNotice(activity);
        var snapshot = activity with
        {
            Weather = _weather.Snapshot,
            Stocks = _stocks.Snapshot,
            Quotas = _quotas.Snapshot,
            DomesticQuotas = _domesticQuotas.Snapshot,
            SystemMetrics = _systemMetrics.Snapshot,
            Music = _music.Snapshot,
            DisplayPolicy = _displayPolicy,
            RuntimeHealth = _sources.Contains("system")?_health.Capture(GuardCheck?.Invoke()):null
        };
        return snapshot with {FollowApp=_follow.Update(snapshot,Environment.TickCount64),Forecasts=forecast.Capture(snapshot)};
    }

    private readonly QuotaForecast forecast=new(Path.Combine(
        AppPaths.GetFolderPath(Environment.SpecialFolder.ApplicationData),"AI-bot","quota-pace-v1.json"));
    internal Func<string?>? EspDisplayLanguage {get;set;}
    internal IReadOnlyList<ResourcePayload> Resources() {
        var language=EspDisplayLanguage?.Invoke();
        return _music.Resources.Concat(_localizedText.Capture(_weather.Snapshot,_stocks.Snapshot))
            .Concat(_weather.Resources()).Concat(PetAnimationStore.Shared.AllResources()).Concat(LocalPageLogos.Resources())
            .Where(r=>DeviceDisplayLanguage.IncludeResource((int)r.Kind,language)).ToArray();
    }

    internal MigratedWeather.WeatherMonitor Weather => _weather.Monitor;
    internal SystemMetricsSnapshot? SystemMetrics => _systemMetrics.Snapshot;
    internal RuntimeHealthService Health => _health;
    internal MigratedDomesticBridge Domestic => _domesticQuotas;
    internal AntigravityQuotaSnapshot? GoogleQuota => _quotas.Antigravity.Snapshot;
    internal bool GoogleQuotaSelected=>_quotas.IsSelected("antigravity");
    internal Task RefreshGoogleQuotaAsync() => _quotas.RefreshGoogleAsync(_shutdown.Token,force:true);
    internal IReadOnlyDictionary<string,MigratedDomestic.ProviderConfigurationStatus> QuotaConfiguration {
        get{var values=new Dictionary<string,MigratedDomestic.ProviderConfigurationStatus>(_domesticQuotas.ConfigurationSnapshot,StringComparer.Ordinal);
            foreach(var pair in _quotas.ConfigurationSnapshot)values[pair.Key]=pair.Value;return values;}}
    internal MigratedDomestic.ProviderConfigurationStatus ReadConfigurationForSettings(string id){
        if(id is "claude" or "codex"){
            var local=QuotaService.LocalConfigurationStatus(id);
            return local==MigratedDomestic.ProviderConfigurationStatus.Configured&&_quotas.ConfigurationSnapshot.GetValueOrDefault(id)==MigratedDomestic.ProviderConfigurationStatus.ConfiguredUnavailable
                ?MigratedDomestic.ProviderConfigurationStatus.ConfiguredUnavailable:local;
        }
        return id=="antigravity"?_quotas.Antigravity.ConfigurationStatus:_domesticQuotas.LocalConfigurationStatus(id);
    }
    internal void ReloadSettings() => _stocks.ReloadSettings(BridgeSettings.Load());
    internal Task RefreshAsync() { var tasks=new List<Task>();if(_sources.Contains("quotas")){_domesticQuotas.RefreshNow();tasks.Add(_quotas.RefreshAsync(_shutdown.Token));}if(_sources.Contains("weather"))tasks.Add(_weather.Monitor.Refresh("general"));if(_sources.Contains("stocks"))tasks.Add(_stocks.RefreshAsync(_shutdown.Token));return Task.WhenAll(tasks); }

    internal void ApplyDomesticResponse(string provider, string json) =>
        _domesticQuotas.ApplyCapturedResponse(provider, json);

    public void Dispose()
    {
        _shutdown.Cancel();_quotas.Stop();
        forecast.Flush();
        _domesticQuotas.Dispose();
        // Worker token sources are released after cancellation; cached data remains available.
        foreach(var worker in _workers.Values){worker.Stop.Cancel();_=worker.Run.ContinueWith(_=>worker.Stop.Dispose(),TaskScheduler.Default);}
        _workers.Clear();
        _shutdown.Dispose();
    }
}
