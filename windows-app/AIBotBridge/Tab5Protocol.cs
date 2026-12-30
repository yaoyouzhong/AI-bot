using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Text.RegularExpressions;
using System.Text.Unicode;

namespace AIBotBridge;

internal static class Tab5Protocol
{
    internal const string Prefix = "@AIBOT ";
    internal const int MaximumFrame = 32768;
    internal const int MaximumStatusFrame = 65536;
    internal const int StatusTargetFrame = 49152;
    // This is UTF-8 device JSON, not HTML. Keep Chinese characters compact
    // without changing the shared desktop/persistence serializer or values.
    internal static readonly JsonSerializerOptions StatusJson = new(JsonDefaults.Options) {
        Encoder=JavaScriptEncoder.Create(UnicodeRanges.All),
        // Only the explicitly optional ACP summary is omitted when null. All
        // existing status null semantics and provider indices stay unchanged.
        TypeInfoResolver=new DefaultJsonTypeInfoResolver {Modifiers={info=>{
            if(info.Kind==JsonTypeInfoKind.Object)foreach(var property in info.Properties)
                if(property.Name=="antigravityConfiguration"||(property.Name=="antigravitySession"&&property.PropertyType==typeof(AntigravitySessionSummary)))
                    property.ShouldSerialize=(_,value)=>value is not null;
        }}}
    };
    internal static readonly Guid Service = new("7af50001-7f23-4a91-bc65-667a19320101");
    internal static readonly Guid Info = new("7af50002-7f23-4a91-bc65-667a19320101");
    internal static readonly Guid Input = new("7af50003-7f23-4a91-bc65-667a19320101");
    internal static readonly Guid HostBinding = new("7af50007-7f23-4a91-bc65-667a19320101");
    internal static bool ValidId(string? id) => id is not null && Regex.IsMatch(id, "^[0-9a-f]{12}$");
    internal static bool ValidNonce(string? value) => value is not null && Regex.IsMatch(value, "^[0-9a-f]{32}$");
    internal static string Proof(byte[] key, string message) => Convert.ToHexString(
        HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(message))).ToLowerInvariant();
    internal static bool Verify(byte[] key, string message, string? proof)
    {
        if (proof is null || !Regex.IsMatch(proof, "^[0-9a-f]{64}$")) return false;
        return CryptographicOperations.FixedTimeEquals(Convert.FromHexString(Proof(key,message)), Convert.FromHexString(proof));
    }
    // AES-256-GCM: nonce[12], tag[16], ciphertext. BLE adds a uint32-LE length.
    internal static byte[] Encrypt(byte[] key, string challenge, byte[] clear,int maximum=MaximumFrame)
    {
        if (!ValidNonce(challenge) || clear.Length > maximum-28) throw new ArgumentException("Invalid TAB5 packet");
        var result = new byte[clear.Length+28];
        RandomNumberGenerator.Fill(result.AsSpan(0,12));
        using var aes = new AesGcm(key,16);
        aes.Encrypt(result.AsSpan(0,12),clear,result.AsSpan(28),result.AsSpan(12,16),Encoding.ASCII.GetBytes(challenge));
        return result;
    }
    internal static byte[] Decrypt(byte[] key, string challenge, byte[] packet,int maximum=MaximumFrame)
    {
        if (packet.Length<28 || packet.Length>maximum || !ValidNonce(challenge)) throw new ArgumentException("Invalid TAB5 packet");
        var clear = new byte[packet.Length-28];
        using var aes = new AesGcm(key,16);
        aes.Decrypt(packet.AsSpan(0,12),packet.AsSpan(28),packet.AsSpan(12,16),clear,Encoding.ASCII.GetBytes(challenge));
        return clear;
    }
    internal static byte[] WithLength(byte[] packet)
    {
        var frame = new byte[packet.Length+4];
        BinaryPrimitives.WriteUInt32LittleEndian(frame,(uint)packet.Length);
        packet.CopyTo(frame,4); return frame;
    }
    internal static byte[] Snapshot(StatusSnapshot snapshot, string id, string session, long sequence, object? resource=null, string?[]? assetIds=null, object? codexTasks=null, object? ota=null, object? connectionHealth=null, object? claudeSession=null, object? claudeTasks=null, Func<long?>? inputClock=null) =>
        JsonSerializer.SerializeToUtf8Bytes(CaptureStatus(snapshot,id,session,sequence,assetIds,ota,connectionHealth,claudeSession,inputClock)(resource,codexTasks,claudeTasks),StatusJson);

    internal static Func<object?,object?,object?,object> CaptureStatus(StatusSnapshot snapshot,string id,string session,long sequence,
        string?[]? assetIds,object? ota,object? connectionHealth,object? claudeSession,Func<long?>? inputClock,Tab5CloudSummary? cloudActivity=null,AntigravitySessionSummary? antigravitySession=null,long geminiCatalogRevision=0,object? geminiFocus=null)
    {
        // Every capacity variant of one publication carries the same sampled state.
        var pcInput=new {session,sequence,lastInputTickMs=inputClock is null?SystemIdleTime.LastInputTickMilliseconds():inputClock()};
        object? google=snapshot.Quotas?.Antigravity;
        object? antigravityConfiguration=null;
        if(snapshot.Tab5Configuration is {} flags&&flags.TryGetValue("antigravity",out bool configured)){
            if(snapshot.Quotas?.Antigravity is {} g)google=new {g.Source,g.Status,g.UpdatedAt,g.Stale,g.Groups,configured};
            else antigravityConfiguration=new {configured}; // keep absent observations absent for old clients
        }
        var quotas=snapshot.Quotas is null?null:new QuotaSummaries(
            SummaryQuota(snapshot.Quotas.Claude),SummaryQuota(snapshot.Quotas.Codex,true),google);
        var stocks=snapshot.Stocks is null?null:snapshot.Stocks with {Quotes=snapshot.Stocks.Quotes.Take(20).ToArray()};
        var systemMetrics=snapshot.SystemMetrics is null?null:snapshot.SystemMetrics with {Samples=(snapshot.SystemMetrics.History??snapshot.SystemMetrics.Samples)?.TakeLast(64).ToArray()};
        var domesticActivity=snapshot.DomesticActivity is null?null:new {snapshot.DomesticActivity.ActiveProvider,snapshot.DomesticActivity.State,snapshot.DomesticActivity.NeedsInput,snapshot.DomesticActivity.TokensToday,providers=snapshot.DomesticActivity.Providers.ToDictionary(p=>p.Key,p=>new {p.Value.TokensToday,p.Value.LastActivity})};
        var calendar=Calendar(snapshot);
        var agenda=AgendaStore.Shared.Summary();
        var quotaDetails=Tab5Details.Quotas(snapshot);
        var quotaForecast=snapshot.Forecasts?.Where(k=>k.Key=="gemini"?snapshot.Quotas?.Antigravity!=null:
            quotaDetails.Any(q=>q.Id==k.Key&&q.Configured!=false&&!q.Stale&&(q.Primary!=null||q.Weekly!=null)))
            .ToDictionary(k=>k.Key,k=>k.Value);
        var weather=Tab5Weather(snapshot.Weather);
        var quotaTrend=snapshot.QuotaProviderSelection?.Contains("codex")==false?null:Tab5QuotaTrend.Snapshot();
        return (resource,codexTasks,claudeTasks)=>new {
            version=1, type="tab5_status", deviceId=id, session, sequence,
            data=new { aiDialogueVersion=1,geminiReplyVersion=1,geminiTransportVersion=1,geminiProjectVersion=1,geminiCatalogRevision,geminiFocus,imageBinary=1,imageChunkRetry=1,rpcBinary=1,rpcBulk=1,rpcOtaZlib=1,rpcOtaResume=1,rpcOtaBleRadioLease=1,snapshot.Time,snapshot.EpochUtc,epochMilliseconds=snapshot.CapturedAt.ToUnixTimeMilliseconds(),snapshot.UtcOffsetSeconds,snapshot.CapturedAt,
                snapshot.Codex,snapshot.Claude,snapshot.Gemini,
                pcInput,quotas,antigravityConfiguration,weather,stocks,systemMetrics,snapshot.Music,domesticActivity,
                snapshot.FollowApp,snapshot.RuntimeHealth,resource,assetIds,codexTasks,cloudActivity,claudeSession,claudeTasks,antigravitySession,ota,connectionHealth,
                calendar,agenda,quotaDetails,quotaTrend,quotaForecast }
        };
    }
    private static object? Tab5Weather(WeatherSnapshot? weather)
    {
        if (weather is null || weather.WeatherAttributions.Length == 0) return weather;
        // Keep ESP status unchanged. Omit the entire list if it exceeds the
        // frame allowance rather than publishing a misleading partial credit.
        var entries = weather.WeatherAttributions;
        if (entries.Length > 24 || JsonSerializer.SerializeToUtf8Bytes(entries, StatusJson).Length > 4096) return weather;
        var data = JsonSerializer.SerializeToNode(weather, StatusJson)!.AsObject();
        data["attributions"] = JsonSerializer.SerializeToNode(entries, StatusJson);
        return data;
    }

    // Preserve the two existing summary entries and only add the Google
    // subscription model-group observation when it is enabled.
    private sealed record QuotaSummaries(object? Claude,object? Codex,
        [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        object? Antigravity);
    private static object? SummaryQuota(ProviderQuotaSnapshot? quota,bool codex=false)=>quota is null?null:new {
        PrimaryPercent=!codex||Tab5Details.CodexHasFiveHour(quota.Plan)?quota.PrimaryPercent:null,quota.WeeklyPercent,quota.Stale};
    private static object Calendar(StatusSnapshot s) {
        var local=DateTimeOffset.FromUnixTimeSeconds(s.EpochUtc).UtcDateTime.AddSeconds(s.UtcOffsetSeconds);
        return Tab5Calendar.Snapshot(local);
    }
}
