using System.Text;
using System.Text.Json;
using AIBotBridge.MigratedDomestic;

namespace AIBotBridge;

internal sealed class QuotaService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private readonly object _sync = new();
    private QuotaSnapshot? _snapshot;
    private readonly QuotaCollectionGate _collection=new();
    private readonly Dictionary<string,ProviderConfigurationStatus> _configuration=new(StringComparer.Ordinal);
    private volatile bool _legacyGoogleUsageAllowed;
    private readonly bool _useGoogleCache;
    internal IReadOnlyDictionary<string,ProviderConfigurationStatus> ConfigurationSnapshot { get {lock(_sync){var values=new Dictionary<string,ProviderConfigurationStatus>(_configuration,StringComparer.Ordinal);values["antigravity"]=Antigravity.ConfigurationStatus;return values;}} }
    internal bool IsSelected(string provider)=>_collection.Contains(provider);
    internal void SetSelection(IEnumerable<string> providers,bool legacyGoogleUsageAllowed){
        var selected=providers.ToHashSet(StringComparer.Ordinal);_legacyGoogleUsageAllowed=legacyGoogleUsageAllowed;
        bool startingGoogle=_useGoogleCache&&!IsSelected("antigravity");
        _collection.Set(selected.Where(id=>id is "claude" or "codex" or "antigravity"));
        if(!selected.Contains("antigravity"))Antigravity.StopCollection();
        else if(startingGoogle&&Antigravity.Snapshot is null)Antigravity.RestoreDisplayCache();
        lock(_sync){if(_snapshot is {} old)_snapshot=new(selected.Contains("claude")?old.Claude:Stale(old.Claude),selected.Contains("codex")?old.Codex:Stale(old.Codex));}
    }
    internal void Stop()=>SetSelection([],false);
    internal async Task<AntigravityQuotaDiagnostic> RefreshGoogleAsync(CancellationToken token,bool force=false)
    {
        using var lease=_collection.Lease("antigravity",token);
        if(lease is null)return AntigravityQuotaDiagnostic.Empty(AntigravityQuotaOutcome.NotSelected);
        var diagnostic=await Antigravity.RefreshAsync(lease.Token,force,_legacyGoogleUsageAllowed).ConfigureAwait(false);
        if(lease.IsCancellationRequested&&!token.IsCancellationRequested)return diagnostic with{Outcome=AntigravityQuotaOutcome.Revoked,NormalizedStatus=null,SnapshotState=AntigravityQuotaSnapshotState.NoSnapshot,KnownWindowCount=0};
        if(_useGoogleCache&&!lease.IsCancellationRequested&&diagnostic.Outcome==AntigravityQuotaOutcome.Success)
            AntigravityQuota.SaveDisplayCache(Antigravity.Snapshot);
        return diagnostic;
    }
    internal AntigravityQuota Antigravity { get; }

    internal QuotaService():this(null){}
    private QuotaService(AntigravityQuota? inMemoryGoogleCollector)
    {
        Antigravity=inMemoryGoogleCollector??new();
        if(inMemoryGoogleCollector is not null){
            // Same selected lease + actual collector, but no unrelated settings,
            // profile/cache/history or device mutations and no other providers.
            SetSelection(["antigravity"],legacyGoogleUsageAllowed:false);
            return;
        }
        _useGoogleCache=true;
        bool? legacyGoogle=QuotaProviderSelection.LegacyGoogleChoice(BridgeSettings.Load());
        SetSelection(DeviceRegistryStore.ProviderIds.Where(id=>id!="antigravity"||legacyGoogle!=false),legacyGoogle==true);
        var cached = SnapshotCache.Load<QuotaSnapshot>("usage-cache.json");
        var legacy = LegacyDisplayCache.Usage();
        cached = new(cached?.Claude ?? legacy?.Claude, cached?.Codex ?? legacy?.Codex);
        if (cached is not null)
            _snapshot = new QuotaSnapshot(Stale(cached.Claude), Stale(cached.Codex));
    }

    internal static QuotaService InMemoryGoogleCollector(AntigravityQuota collector)=>new(collector);
    internal static async Task DiagnoseGoogleCollectorAsync(bool observeThreePolls,Action<AntigravityQuotaDiagnostic> emit,CancellationToken token)
    {
        using var gate=new QuotaDiagnosticLease(new QuotaService(new AntigravityQuota()));
        int count=observeThreePolls?3:1;
        for(int i=0;i<count;i++){
            if(i>0){
                // Same five-minute cooldown as normal collection; no retries,
                // early forced refresh, additional account checks or escalation.
                await Task.Delay(AntigravityQuota.NormalPollIntervalMs+100,token).ConfigureAwait(false);
            }
            token.ThrowIfCancellationRequested();
            var receipt=await gate.Service.RefreshGoogleAsync(token,force:i==0).ConfigureAwait(false);
            emit(receipt);
            if(token.IsCancellationRequested)break;
        }
    }
    private sealed class QuotaDiagnosticLease(QuotaService service):IDisposable
    {
        internal QuotaService Service {get;}=service;
        public void Dispose()=>Service.Stop();
    }

    internal QuotaSnapshot? Snapshot
    {
        get { lock (_sync) { var google=IsSelected("antigravity")?Antigravity.Snapshot:null; return google is null?_snapshot:(_snapshot??new QuotaSnapshot(null,null)) with {Antigravity=google}; } }
    }

    internal async Task RunAsync(CancellationToken cancellationToken)
    {
        await RefreshAsync(cancellationToken);
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        while (await timer.WaitForNextTickAsync(cancellationToken))
            await RefreshAsync(cancellationToken);
    }

    internal async Task RefreshAsync(CancellationToken cancellationToken)
    {
        using var claudeLease=_collection.Lease("claude",cancellationToken);
        using var codexLease=_collection.Lease("codex",cancellationToken);
        var googleTask=RefreshGoogleAsync(cancellationToken);
        async Task<ProviderQuotaSnapshot?> Collect(string id,CancellationTokenSource? lease,Func<CancellationToken,Task<ProviderQuotaSnapshot?>> fetch){
            if(lease is null)return null;
            var configuration=LocalConfigurationStatus(id);
            lock(_sync)_configuration[id]=configuration;
            if(!ProviderConfigurationPresentation.IsConfigured(configuration)||lease.IsCancellationRequested)return null;
            var result=await fetch(lease.Token);
            if(!lease.IsCancellationRequested)lock(_sync)_configuration[id]=result is null?ProviderConfigurationStatus.ConfiguredUnavailable:ProviderConfigurationStatus.Configured;
            return lease.IsCancellationRequested?null:result;
        }
        var claudeTask=Collect("claude",claudeLease,FetchClaudeAsync);var codexTask=Collect("codex",codexLease,FetchCodexAsync);
        await Task.WhenAll(claudeTask,codexTask);
        lock(_sync){
            var claude=claudeLease?.IsCancellationRequested==false?claudeTask.Result??Stale(_snapshot?.Claude):Stale(_snapshot?.Claude);
            var codex=MergeCodex(codexLease?.IsCancellationRequested==false?codexTask.Result:null,_snapshot?.Codex);
            if(claude is not null||codex is not null){_snapshot=new(claude,codex);if(claude?.Stale==false||codex?.Stale==false)SnapshotCache.Save("usage-cache.json",_snapshot);}
        }
        await googleTask;
    }

    internal static ProviderQuotaSnapshot? MergeCodex(ProviderQuotaSnapshot? fresh, ProviderQuotaSnapshot? previous)
    {
        if (fresh is null) return Stale(previous);
        if (fresh.ResetCreditsAvailable is > 0 && fresh.ResetCreditsAvailable == previous?.ResetCreditsAvailable &&
            fresh.ResetCreditExpiresAt.Count == 0 && previous.ResetCreditExpiresAt.Count > 0)
            return fresh with { ResetCreditExpiresAt = previous.ResetCreditExpiresAt.ToArray(), Stale = true };
        return fresh;
    }

    internal static ProviderQuotaSnapshot ParseClaude(string json, string? credentialPlan = null)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var fiveHour = root.TryGetProperty("five_hour", out var primary) ? primary : default;
        var sevenDay = root.TryGetProperty("seven_day", out var weekly) ? weekly : default;
        return new ProviderQuotaSnapshot(
            "claude",
            PlanDisplay.Normalize(String(root, "plan_type") ?? String(root, "subscription_type") ?? credentialPlan),
            Number(fiveHour, "utilization"), Date(fiveHour, "resets_at"),
            Number(sevenDay, "utilization"), Date(sevenDay, "resets_at"),
            null, Array.Empty<long>(), DateTimeOffset.UtcNow, false)
        {
            PrimaryWindowSeconds = fiveHour.ValueKind == JsonValueKind.Object ? 5 * 3600 : null,
            WeeklyWindowSeconds = sevenDay.ValueKind == JsonValueKind.Object ? 7 * 86400 : null
        };
    }

    internal static ProviderQuotaSnapshot ParseCodex(string usageJson, string? creditsJson = null,
        string? credentialPlan = null)
    {
        using var document = JsonDocument.Parse(usageJson);
        var root = document.RootElement;
        if (!root.TryGetProperty("rate_limit", out var rateLimit))
            throw new JsonException("rate_limit is missing.");

        double? primaryPercent = null, weeklyPercent = null;
        DateTimeOffset? primaryReset = null, weeklyReset = null;
        long? primaryWindowSeconds = null, weeklyWindowSeconds = null;
        foreach (var name in new[] { "primary_window", "secondary_window" })
        {
            if (!rateLimit.TryGetProperty(name, out var window) || window.ValueKind != JsonValueKind.Object)
                continue;
            var seconds = Number(window, "limit_window_seconds");
            var isWeekly = seconds is >= 172800;
            if (isWeekly)
            {
                weeklyPercent = Number(window, "used_percent");
                weeklyReset = UnixDate(window, "reset_at");
                weeklyWindowSeconds = WindowSeconds(seconds);
            }
            else
            {
                primaryPercent = Number(window, "used_percent");
                primaryReset = UnixDate(window, "reset_at");
                primaryWindowSeconds = WindowSeconds(seconds);
            }
        }

        int? available = null;
        var expirations = new List<long>();
        if (root.TryGetProperty("rate_limit_reset_credits", out var embedded))
            available = Integer(embedded, "available_count");
        if (!string.IsNullOrWhiteSpace(creditsJson))
        {
            using var creditsDocument = JsonDocument.Parse(creditsJson);
            var credits = creditsDocument.RootElement;
            if (credits.ValueKind != JsonValueKind.Object) throw new JsonException("Invalid reset credit metadata.");
            available = Integer(credits, "available_count") ?? available;
            if (credits.TryGetProperty("credits", out var rows) && rows.ValueKind == JsonValueKind.Array)
            {
                foreach (var row in rows.EnumerateArray())
                {
                    if (!string.Equals(String(row, "status"), "available", StringComparison.OrdinalIgnoreCase))
                        continue;
                    var expires = Date(row, "expires_at");
                    if (expires.HasValue) expirations.Add(expires.Value.ToUnixTimeSeconds());
                }
                expirations.Sort();
            }
        }

        return new ProviderQuotaSnapshot(
            "codex", PlanDisplay.Normalize(String(root, "plan_type") ?? credentialPlan),
            primaryPercent, primaryReset, weeklyPercent, weeklyReset,
            available, expirations, DateTimeOffset.UtcNow, false)
        {
            PrimaryWindowSeconds = primaryWindowSeconds,
            WeeklyWindowSeconds = weeklyWindowSeconds
        };
    }

    private static long? WindowSeconds(double? seconds) =>
        seconds is > 0 and <= int.MaxValue && seconds.Value == Math.Truncate(seconds.Value)
            ? (long)seconds.Value : null;

    private static async Task<ProviderQuotaSnapshot?> FetchClaudeAsync(CancellationToken cancellationToken)
    {
        var credential = ReadClaudeCredential();
        if (credential is null||cancellationToken.IsCancellationRequested) return null;
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.anthropic.com/api/oauth/usage");
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + credential.Value.Token);
        request.Headers.TryAddWithoutValidation("Accept", "application/json");
        request.Headers.TryAddWithoutValidation("anthropic-beta", "oauth-2025-04-20");
        request.Headers.TryAddWithoutValidation("User-Agent", "claude-code/2.1.0");
        try
        {
            using var response = await Http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode) return null;
            var account=credential.Value.Account;
            return ParseClaude(await response.Content.ReadAsStringAsync(cancellationToken), credential.Value.Plan) with {
                ForecastIdentity=string.IsNullOrWhiteSpace(account)?null:
                    Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(account)))
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
        {
            return null;
        }
    }

    private static async Task<ProviderQuotaSnapshot?> FetchCodexAsync(CancellationToken cancellationToken)
    {
        var credential = ReadCodexCredential();
        if (credential is null||cancellationToken.IsCancellationRequested) return null;
        try
        {
            // Bind history to the account actually used for this response, not a later auth-file read.
            var fingerprint = string.IsNullOrEmpty(credential.Value.AccountId) ? null :
                Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(credential.Value.AccountId)));
            var result=await CollectCodexAsync((endpoint, ct) => SendCodexAsync(
                "https://chatgpt.com/backend-api/wham/" + endpoint, credential.Value, ct),
                credential.Value.Plan, fingerprint, QuotaHistory.Shared, cancellationToken);
            if(result is not null)result=result with {ForecastIdentity=fingerprint};
            if(result is not null)CodexConnectionHealth.Shared.Observe("usage","ok",DateTimeOffset.UtcNow);
            return result;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
        {
            if(!cancellationToken.IsCancellationRequested)CodexConnectionHealth.Shared.Observe("usage",ex is TaskCanceledException?"timeout":ex is HttpRequestException?"network":"unknown",DateTimeOffset.UtcNow);
            return null;
        }
    }

    internal static async Task<ProviderQuotaSnapshot?> CollectCodexAsync(
        Func<string, CancellationToken, Task<string?>> send, string? plan, string? fingerprint,
        QuotaHistory history, CancellationToken cancellationToken, DateTimeOffset? pollStartedAt = null)
    {
        if(cancellationToken.IsCancellationRequested)return null;
        var local = TimeZoneInfo.ConvertTime(pollStartedAt ?? DateTimeOffset.UtcNow, QuotaHistory.StatisticsZone);
        bool nearMidnight = local is { Hour: 23, Minute: >= 58 } or { Hour: 0, Minute: < 2 };
        string? usage;
        try
        {
            usage = await send("usage", cancellationToken);
        }
        catch (Exception ex) when (nearMidnight && !cancellationToken.IsCancellationRequested &&
            ex is (TaskCanceledException or HttpRequestException { StatusCode: null }))
        {
            // A transient transport failure near midnight gets one more chance
            // to produce a real observation before the next scheduled poll.
            await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
            usage = await send("usage", cancellationToken);
        }
        if (usage is null||cancellationToken.IsCancellationRequested) return null;
        var parsed = ParseCodex(usage, credentialPlan: plan);
        // Persist a successful usage response immediately. Optional credit metadata must
        // never discard it or move its observation time to the end of another request.
        history.Record(parsed, fingerprint);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var credits = await send("rate-limit-reset-credits", cancellationToken);
            if (credits is not null) parsed = ParseCodex(usage, credits, plan) with { UpdatedAt = parsed.UpdatedAt };
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
        {
            // Credits and history are independent optional sources.
        }
        var cursors = new HashSet<string>(); string? cursor = null;
        using var historyBudget=CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        historyBudget.CancelAfter(TimeSpan.FromSeconds(4));
        bool historyComplete=false;string? historyError="page_limit";
        try
        {
            for (int page=0;page<4;page++)
            {
                historyBudget.Token.ThrowIfCancellationRequested();
                var json = await send("rate-limit-reset-credits/history" + (cursor is null ? "" : "?cursor="+Uri.EscapeDataString(cursor)), historyBudget.Token);
                if (json is null) {historyError="unavailable";break;}
                var (events,next) = ParseCodexResetHistory(json);
                history.RecordResetEvidence(parsed with {ResetCreditRedemptions=events},fingerprint);
                if (string.IsNullOrEmpty(next)) {historyComplete=true;historyError=null;break;}
                if (!cursors.Add(next)) {historyError="repeated_cursor";break;}
                cursor=next;
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
        { historyError=ex is JsonException?"invalid_response":ex is TaskCanceledException?"timeout_or_cancelled":"network"; }
        history.ResetHistoryChecked(historyComplete,historyError);
        return parsed;
    }

    // Read-only contract used by the installed Codex desktop history page:
    // GET /wham/rate-limit-reset-credits/history; events[{id,kind,occurred_at}], next_cursor.
    internal static (QuotaResetEvidence[] Events,string? Next) ParseCodexResetHistory(string json)
    {
        using var document=JsonDocument.Parse(json);var root=document.RootElement;
        if (root.ValueKind!=JsonValueKind.Object || !root.TryGetProperty("events",out var rows) || rows.ValueKind!=JsonValueKind.Array || rows.GetArrayLength()>512)
            throw new JsonException("Invalid reset history page.");
        var events=new List<QuotaResetEvidence>();
        foreach(var row in rows.EnumerateArray())
            if (String(row,"kind")=="redeemed" && String(row,"id") is {Length:>0 and <=256} id &&
                Date(row,"occurred_at") is {} at && at>DateTimeOffset.UnixEpoch)
                events.Add(new(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(id))),at));
        var next=String(root,"next_cursor");if(next?.Length>1024)throw new JsonException("Invalid reset history cursor.");
        return (events.DistinctBy(x=>x.IdHash).ToArray(),next);
    }

    private static async Task<string?> SendCodexAsync(
        string url, (string Token, string? AccountId, string? Plan) credential,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + credential.Token);
        request.Headers.TryAddWithoutValidation("Accept", "application/json");
        request.Headers.TryAddWithoutValidation("User-Agent", "AI-bot/0.1");
        if (!string.IsNullOrWhiteSpace(credential.AccountId))
            request.Headers.TryAddWithoutValidation("ChatGPT-Account-Id", credential.AccountId);
        using var response = await Http.SendAsync(request, cancellationToken);
        // Optional credit metadata must not mask a failed usage request.
        if(!response.IsSuccessStatusCode&&url.EndsWith("/usage",StringComparison.Ordinal))CodexConnectionHealth.Shared.ObserveHttp((int)response.StatusCode,DateTimeOffset.UtcNow);
        return response.IsSuccessStatusCode
            ? await response.Content.ReadAsStringAsync(cancellationToken) : null;
    }

    // Only normalize existing local credential readiness to a non-secret
    // presentation status; neither a cached quota nor a new request proves login.
    internal static MigratedDomestic.ProviderConfigurationStatus LocalConfigurationStatus(string id) {
        if(id is not ("claude" or "codex"))return MigratedDomestic.ProviderConfigurationStatus.Unconfirmed;
        try {
            bool configured=id=="claude"?ReadClaudeCredential() is not null:ReadCodexCredential() is not null;
            if(configured)return MigratedDomestic.ProviderConfigurationStatus.Configured;
            string path=Path.Combine(AppPaths.GetFolderPath(Environment.SpecialFolder.UserProfile),id=="claude"?".claude":".codex",id=="claude"?".credentials.json":"auth.json");
            // An unreadable/expired file is not evidence that the account is
            // unconfigured; equally it cannot authorize a quota request.
            return File.Exists(path)?MigratedDomestic.ProviderConfigurationStatus.Unconfirmed:MigratedDomestic.ProviderConfigurationStatus.NotConfigured;
        } catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException){return MigratedDomestic.ProviderConfigurationStatus.Unconfirmed;}
    }

    private static (string Token, string? Plan, string? Account)? ReadClaudeCredential()
    {
        var path = Path.Combine(AIBotBridge.AppPaths.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".claude", ".credentials.json");
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var oauth = document.RootElement.GetProperty("claudeAiOauth");
            var token = String(oauth, "accessToken");
            return string.IsNullOrWhiteSpace(token) ? null
                : (token, String(oauth, "subscriptionType") ?? String(oauth, "subscription_type"), String(oauth,"accountUuid") ?? String(oauth,"account_uuid"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException)
        {
            return null;
        }
    }

    private static (string Token, string? AccountId, string? Plan)? ReadCodexCredential()
    {
        var path = Path.Combine(AIBotBridge.AppPaths.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".codex", "auth.json");
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var tokens = document.RootElement.GetProperty("tokens");
            var access = String(tokens, "access_token");
            if (string.IsNullOrWhiteSpace(access) || JwtExpired(access)) return null;
            var accountId = String(tokens, "account_id");
            string? plan = null;
            var idToken = String(tokens, "id_token");
            if (!string.IsNullOrWhiteSpace(idToken) && TryReadJwt(idToken, out var claims))
            {
                if (claims.TryGetProperty("https://api.openai.com/auth", out var auth))
                {
                    accountId ??= String(auth, "chatgpt_account_id");
                    plan = String(auth, "chatgpt_plan_type");
                }
            }
            return (access, accountId, plan);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException)
        {
            return null;
        }
    }

    private static bool JwtExpired(string token)
    {
        if (!TryReadJwt(token, out var claims)) return false;
        var expires = Number(claims, "exp");
        return expires.HasValue && expires.Value <= DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 60;
    }

    private static bool TryReadJwt(string token, out JsonElement claims)
    {
        claims = default;
        try
        {
            var parts = token.Split('.');
            if (parts.Length < 2) return false;
            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
            using var document = JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(payload)));
            claims = document.RootElement.Clone();
            return true;
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            return false;
        }
    }

    private static ProviderQuotaSnapshot? Stale(ProviderQuotaSnapshot? value) =>
        value is null ? null : value with { Stale = true };

    private static string? String(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static double? Number(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.Number ? value.GetDouble() : null;

    private static int? Integer(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : null;

    private static DateTimeOffset? Date(JsonElement parent, string name) =>
        DateTimeOffset.TryParse(String(parent, name), out var value) ? value : null;

    private static DateTimeOffset? UnixDate(JsonElement parent, string name)
    {
        var value = Number(parent, name);
        return value.HasValue ? DateTimeOffset.FromUnixTimeSeconds((long)value.Value) : null;
    }
}
