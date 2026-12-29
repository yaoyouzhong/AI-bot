using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AIBotBridge;

internal static class DeviceStatusFrame
{
    internal const int MaximumLineBytes = 6144;

    // ESP8266 has the same heap budget on Wi-Fi as on USB. Keep LAN labels
    // and incremental metric samples, but never send views it cannot render.
    internal static JsonObject CreateLan(StatusSnapshot snapshot)
    {
        var data = JsonSerializer.SerializeToNode(snapshot, JsonDefaults.Options)!.AsObject();
        RemoveUnusedViews(data);
        return data;
    }

    private static void RemoveUnusedViews(JsonObject data)
    {
        data.Remove("runtimeHealth");
        if(data["gemini"] is JsonObject gemini){
            foreach(var key in gemini.Select(p=>p.Key).Where(k=>k is not ("state" or "completionActive")).ToArray())gemini.Remove(key);
        }else data.Remove("gemini");
        if(data["weather"] is JsonObject weather) {
            weather.Remove("hourly");weather.Remove("daily");
            weather.Remove("hourlyStale");weather.Remove("dailyStale");
        }
    }

    internal static JsonObject Create(StatusSnapshot snapshot)
    {
        var data = CreateLan(snapshot);
        // Keep desktop/mirror snapshots complete. USB omits additional metadata;
        // full Chinese stock/music labels are carried in binary resources.
        data.Remove("capturedAt"); data.Remove("time"); data.Remove("musicPlaying");
        // Fast metrics frames carry the incremental tail; the heartbeat remains small.
        if(data["systemMetrics"] is JsonObject metrics) metrics.Remove("samples");
        if (data["domesticActivity"] is JsonObject activity) activity.Remove("providers");
        // The Google observation is already a bounded, allowlisted snapshot.
        // Unlike legacy provider objects, its source/status and sample time
        // describe whether the displayed remaining values belong to agy usage.
        // Keep them while removing null optional fields from the USB projection.
        var antigravity = (data["quotas"] as JsonObject)?["antigravity"] as JsonObject;
        if (antigravity is not null)
        {
            ((JsonObject)data["quotas"]!).Remove("antigravity");
            RemoveNullFields(antigravity);
        }
        Prune(data);
        if (antigravity is not null)
            ((JsonObject)data["quotas"]!)["antigravity"] = antigravity;
        // Firmware treats missing optional quota fields exactly like null. Keep real values, including zero.
        if(data["domesticQuotas"] is JsonObject domestic)
            foreach(var quota in domestic.Select(p=>p.Value).OfType<JsonObject>())
                foreach(var key in quota.Where(p=>p.Value is null).Select(p=>p.Key).ToArray()) quota.Remove(key);
        if (data["stocks"]?["quotes"] is JsonArray quotes)
        {
            while (quotes.Count > 20) quotes.RemoveAt(quotes.Count - 1);
            foreach (var quote in quotes.OfType<JsonObject>()) { quote.Remove("name"); quote.Remove("symbol"); }
        }
        if (data["music"] is JsonObject music) {
            music.Remove("album");
            music.Remove("artworkWidth");music.Remove("artworkHeight");
            if(snapshot.Music?.TimelineAvailable==false){music["durationSeconds"]=0;music["elapsedSeconds"]=0;}
        }
        var frame = new JsonObject { ["version"] = 1, ["type"] = "status", ["data"] = data };
        if (antigravity is not null && LineBytes(frame) > MaximumLineBytes)
        {
            // Missing and null are equivalent for optional ESP8266 fields.
            // Only on the new combined quota path, reclaim those bytes before
            // enforcing the unchanged line limit; keep zero and false intact.
            RemoveNullFields(data);
            // These durations are used by desktop/TAB5 only. The ESP8266
            // legacy quota readers consume reset dates and percentages, not
            // window lengths; do not evict any actual rendered quota values.
            if(data["quotas"] is JsonObject providers)
                foreach(var id in new[]{"claude","codex"})
                    if(providers[id] is JsonObject quota)
                    {
                        quota.Remove("primaryWindowSeconds"); quota.Remove("weeklyWindowSeconds");
                    }
            if(data["domesticQuotas"] is JsonObject extra)
                foreach(var quota in extra.Select(p=>p.Value).OfType<JsonObject>())
                {
                    quota.Remove("primaryWindowSeconds"); quota.Remove("weeklyWindowSeconds"); quota.Remove("planWindowSeconds"); quota.Remove("planExpiresAt");
                }
        }
        if (antigravity is not null && LineBytes(frame) > MaximumLineBytes)
        {
            // These desktop observations have no corresponding ESP renderer.
            foreach(var id in new[]{"claude","codex"})
                if(data[id] is JsonObject tool) { tool.Remove("ageSeconds"); tool.Remove("completionAt"); }
            if(data["weather"] is JsonObject weather)
                foreach(var key in new[]{"dateCenterX","pressureHpa","pressureKind","pressureChange3hHpa","pm25Index","pm25Standard","locationStatus","airQualityStandard","airQualityLabel"})
                    weather.Remove(key);
            // Group display names are deterministic from these IDs on ESP;
            // the full names remain in LAN/TAB5/desktop snapshots.
            if(antigravity["groups"] is JsonArray groups)
                foreach(var group in groups.OfType<JsonObject>()) group.Remove("name");
        }
        if (LineBytes(frame) > MaximumLineBytes)
            throw new InvalidOperationException("Device status exceeds the 6144-byte wire limit; no truncated JSON was sent.");
        return frame;
    }

    private static int LineBytes(JsonObject frame) => Encoding.UTF8.GetByteCount("@AIBOT " + frame.ToJsonString(JsonDefaults.Options));

    private static void RemoveNullFields(JsonNode? node)
    {
        if (node is JsonArray array) { foreach(var element in array) RemoveNullFields(element); return; }
        if (node is not JsonObject obj) return;
        foreach(var pair in obj.ToArray())
            if(pair.Value is null) obj.Remove(pair.Key); else RemoveNullFields(pair.Value);
    }

    private static void Prune(JsonNode? node)
    {
        if (node is JsonArray array) { foreach (var item in array) Prune(item); return; }
        if (node is not JsonObject obj) return;
        obj.Remove("source"); obj.Remove("provider");
        // System updatedAt is deliberately retained for duplicate graph-sample suppression.
        if (!obj.ContainsKey("cpuPercent")) obj.Remove("updatedAt");
        foreach (var key in obj.Select(pair => pair.Key).ToArray())
        {
            int limit = key switch { "plan" => 24, "city" => 32, "condition" => 16,
                "title" or "artist" => 48, "code" or "price" or "changePercent" => 20, _ => 0 };
            if (limit > 0 && obj[key] is JsonValue value && value.TryGetValue<string>(out var text))
                obj[key] = string.Concat(text.EnumerateRunes().Take(limit).Select(rune => rune.ToString()));
            else Prune(obj[key]);
        }
    }
}
