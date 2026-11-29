using System.Globalization;
using System.Net;
using System.Text.Json;
using DomesticService = AIBotBridge.MigratedDomestic.DomesticQuotaService;

namespace AIBotBridge;

internal static class XiaomiPlanApiSelfTest
{
    private const string Endpoint = "https://token-plan-cn.xiaomimimo.com/v1/platform/token_plan";
    private const string FirstKey = "tp-fixture-one";
    private const string SecondKey = "tp-fixture-two";

    internal static async Task RunAsync()
    {
        if (!AppPaths.IsPublicSelfTest) throw new InvalidOperationException("An isolated profile is required.");
        var now = DateTimeOffset.UtcNow;
        var start = DateTimeOffset.FromUnixTimeSeconds(now.AddMonths(-1).ToUnixTimeSeconds());
        var end = start.AddYears(1);
        string Fixture(long total, long used, long left, DateTimeOffset? from = null, DateTimeOffset? to = null)
        {
            string Utc(DateTimeOffset time) => time.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            return JsonSerializer.Serialize(new
            {
                @object = "token_plan",
                quota = new { total_credits = total, used_credits = used, remaining_credits = left },
                period = new { start_at = Utc(from ?? start), end_at = Utc(to ?? end) }
            });
        }

        var fixture = Fixture(1250, 500, 750);
        var seen = 0;
        var key = FirstKey;
        var body = fixture;
        var code = HttpStatusCode.OK;
        var changeSource = false;
        var rotateKey = false;
        DomesticService? service = null;
        using var http = new HttpClient(new Handler(request =>
        {
            ++seen;
            Check(request.Method == HttpMethod.Get && request.RequestUri?.AbsoluteUri == Endpoint && request.Content == null, "fixed GET");
            Check(request.Headers.Authorization?.Scheme == "Bearer" && request.Headers.Authorization.Parameter == key, "personal bearer");
            if (changeSource) service!.SelectXiaomiSource(api: false);
            if (rotateKey) key = SecondKey;
            var response = new HttpResponseMessage(code) { Content = new StringContent(body) };
            if (code == HttpStatusCode.Redirect) response.Headers.Location = new Uri("https://example.invalid/redirect");
            return response;
        }));
        service = new DomesticService(() => key, http);
        service.SelectXiaomiSource(api: false);
        service.SetXiaomi(25);
        Check(service.Plan("xiaomi")?.PlanPercent == 25, "existing Web cache");
        service.SelectXiaomiSource(api: true);
        Check(service.Plan("xiaomi") == null, "Web cache cannot populate API");
        foreach (var bad in new[] { "sk-fixture", "ttp-fixture", "tp-", "tp-fake\r\na: b" })
        {
            key = bad;
            Check(!service.HasOfficialApi("xiaomi") && !(await service.RefreshOfficialApi("xiaomi")).Success && seen == 0, "invalid key never sent");
            try { service.SaveOfficialApiKey("xiaomi", bad); throw new InvalidOperationException("Invalid key reached credential store."); }
            catch (FormatException) { }
        }
        key = FirstKey;
        service.Refresh("xiaomi", force: true, webOnly: true);
        Check(seen == 0, "explicit Web refresh cannot use the API source");
        Check((await service.RefreshOfficialApi("xiaomi")).Success, "official API refresh");
        var active = service.Plan("xiaomi")!;
        Check(active.PlanPercent == 40 && active.PlanResetsAt == end && active.PlanResetsAt?.Offset == TimeSpan.Zero
            && active.PlanWindowSeconds == (long)(end - start).TotalSeconds && active.Balance == null, "compensation and annual UTC period");
        var reload = new DomesticService(() => key, http);
        Check(reload.Plan("xiaomi") == active, "API cache roundtrip");
        var status = SessionActivityReader.Capture() with { DomesticQuotas = new(null, null, null, null, Xiaomi: active) };
        var tab5 = Tab5Details.Quotas(status).Single(q => q.Id == "xiaomi");
        Check(tab5.PlanWindowSeconds == active.PlanWindowSeconds && tab5.PlanResetEpoch == end.ToUnixTimeSeconds()
            && tab5.PlanPercent == 40 && tab5.BillingMode == "subscription", "annual period on existing TAB5 wire");
        var expired = reload.XiaomiDisplay(reload.Snapshot, end);
        Check(expired is { Stale: true, PlanPercent: null, PlanWindowSeconds: null, PlanResetsAt: null }
            && reload.Snapshot.XiaomiApiQuota == active, "cached expiry hides current progress but keeps record");

        var cache = File.ReadAllText(Path.Combine(AppPaths.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AI-bot", "domestic-provider-cache.json"));
        Check(!cache.Contains(FirstKey) && !JsonSerializer.Serialize(status).Contains(FirstKey), "credential not exported");
        foreach (var statusCode in new[] { HttpStatusCode.Redirect, HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden, HttpStatusCode.BadGateway, HttpStatusCode.TooManyRequests })
        {
            code = statusCode;
            var before = seen;
            Check(!(await service.RefreshOfficialApi("xiaomi")).Success && seen == before + 1 && service.Plan("xiaomi") == active, "HTTP failure keeps API cache");
        }
        Check(!(await service.RefreshOfficialApi("xiaomi")).Success, "rate limit backoff");
        service.SelectXiaomiSource(api: true); // Clear backoff for further simulated queries.
        code = HttpStatusCode.OK;
        foreach (var bad in new[] { "{}", "{", fixture.Replace("total_credits", "unknown"), fixture.Replace("used_credits", "unknown"),
            fixture.Replace("remaining_credits", "unknown"), fixture.Replace("end_at", "unknown"), fixture.Replace("start_at", "unknown"),
            Fixture(0, 0, 0), Fixture(1250, -1, 1251), Fixture(1250, 500, 749), Fixture(1250, 400, 850, now.AddDays(-2), now.AddDays(-1)),
            Fixture(1250, 400, 850, now.AddDays(1), now.AddDays(2)), Fixture(1250, 400, 850, end, start) })
        {
            body = bad;
            Check(!(await service.RefreshOfficialApi("xiaomi")).Success && service.Plan("xiaomi") == active, "invalid response keeps API cache");
        }
        body = Fixture(100, 120, 0);
        Check((await service.RefreshOfficialApi("xiaomi")).Success && service.Plan("xiaomi")?.PlanPercent == 100, "overuse saturates at 100");
        body = Fixture(100, 0, 100);
        Check((await service.RefreshOfficialApi("xiaomi")).Success && service.Plan("xiaomi")?.PlanPercent == 0, "zero usage is valid");
        changeSource = true;
        body = fixture;
        Check(!(await service.RefreshOfficialApi("xiaomi")).Success && service.Plan("xiaomi")?.PlanPercent == 25, "in-flight API cannot write after switching to Web");
        changeSource = false;
        service.SelectXiaomiSource(api: true);
        Check(service.Plan("xiaomi")?.PlanPercent == 0, "late response kept previous API cache");
        service.SetXiaomi(75);
        rotateKey = true;
        Check(!(await service.RefreshOfficialApi("xiaomi")).Success && service.Plan("xiaomi") == null, "different key cannot inherit or write old quota");
        service.SelectXiaomiSource(api: false);
        Check(service.Plan("xiaomi")?.PlanPercent == 25, "late Web capture did not replace retained Web cache");
        Console.WriteLine("MIMO_PLAN_API_SELF_TEST_OK fixed endpoint/key, HTTP failures, compensation, UTC/annual, source and key isolation, expiry, cache and TAB5 wire");
    }

    private static void Check(bool ok, string description)
    {
        if (!ok) throw new InvalidOperationException("MiMo: " + description);
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(send(request));
    }
}
