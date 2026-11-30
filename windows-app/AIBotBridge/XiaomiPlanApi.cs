using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;

namespace AIBotBridge;

internal static class XiaomiPlanApi
{
    private const string Endpoint = "https://token-plan-cn.xiaomimimo.com/v1/platform/token_plan";
    internal static bool IsPersonalKey(string key) => key.Length > 3
        && key.StartsWith("tp-", StringComparison.Ordinal)
        && key.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or '~' or '+' or '/' or '=');

    internal static HttpRequestMessage CreateRequest(string key)
    {
        if (!IsPersonalKey(key)) throw new FormatException("Expected a personal MiMo Token Plan key.");
        var request = new HttpRequestMessage(HttpMethod.Get, Endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        return request;
    }

    internal static DomesticProviderQuotaSnapshot Parse(JsonElement root, DateTimeOffset now)
    {
        var type = QuotaCycle.Field(root, "object");
        if (type.ValueKind != JsonValueKind.String || type.GetString() != "token_plan")
            throw new JsonException("Missing MiMo personal plan.");

        var quota = QuotaCycle.Field(root, "quota");
        var total = Credits(quota, "total_credits");
        var used = Credits(quota, "used_credits");
        var left = Credits(quota, "remaining_credits");
        if (total == 0 || left != Math.Max(0, total - used))
            throw new JsonException("Invalid MiMo quota counters.");

        var period = QuotaCycle.Field(root, "period");
        var start = UtcTime(period, "start_at");
        var end = UtcTime(period, "end_at");
        if (QuotaCycle.ValidSeconds((end - start).TotalSeconds) is not long duration || now < start || now >= end)
            throw new JsonException("No active MiMo quota period.");

        // The official total already includes compensation. Usage may exceed it.
        return new("xiaomi", "Token Plan", null, null, null, null, null, null, null, now, false)
        {
            PlanPercent = Math.Min(used, total) / (double)total * 100,
            PlanResetsAt = end,
            PlanWindowSeconds = duration
        };
    }

    private static long Credits(JsonElement quota, string key)
    {
        var field = QuotaCycle.Field(quota, key);
        return field.ValueKind == JsonValueKind.Number && field.TryGetInt64(out var value) && value >= 0
            ? value : throw new JsonException("Missing or invalid MiMo credit count.");
    }

    private static DateTimeOffset UtcTime(JsonElement period, string key)
    {
        var field = QuotaCycle.Field(period, key);
        return field.ValueKind == JsonValueKind.String
            && DateTimeOffset.TryParseExact(field.GetString(), "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var result)
            ? result : throw new JsonException("Missing or invalid MiMo UTC period.");
    }
}
