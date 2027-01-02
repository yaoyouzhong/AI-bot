using System.Text.Json;

namespace AIBotBridge.MigratedWeather;

// One active scope. Only parsed values are persisted, never request headers or response bodies.
internal sealed class WeatherParts
{
    internal sealed record Entry(DateTimeOffset At, JsonElement Value);
    public Dictionary<string,Entry> Items { get; init; } = new();
    public Dictionary<string,DateTimeOffset> Retry { get; init; } = new();
    public WeatherRefreshSchedule.Query? Scope { get; set; }
    public DateTimeOffset Next { get; set; }
    internal bool Dirty { get; private set; }
    private readonly object _sync = new();
    private static string FilePath(string root) => Path.Combine(root, "qweather-parts-v2.json");

    internal static WeatherParts Load(string root)
    {
        try {
            var file = new FileInfo(FilePath(root));
            if (file.Exists && file.Length < 512_000 &&
                JsonSerializer.Deserialize<WeatherParts>(File.ReadAllBytes(file.FullName)) is
                    { Items: not null, Retry: not null, Scope: not null } cache &&
                cache.Items.Keys.All(k=>k is "current" or "daily" or "hourly" or "air") &&
                cache.Items.Values.All(e => e is not null)) return cache;
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return new();
    }

    internal void Invalidate(string root)
    {
        Dirty=true;
        Save(root);
    }

    internal void Save(string root)
    {
        if (!Dirty) return;
        WeatherStorage.Write(FilePath(root), this);
        Dirty = false;
    }

    internal async Task<(T Value,bool Stale)> Read<T>(string part, int minutes, DateTimeOffset now,
        Func<Task<T>> fetch, Func<T,bool> valid, bool allowStale = false) where T : class
    {
        T? old = null;
        lock (_sync) {
            if (Items.TryGetValue(part, out var item) && item.At <= now && now - item.At < TimeSpan.FromDays(2)) {
                try {
                    if (item.Value.Deserialize<T>() is T parsed && valid(parsed)) {
                        old = parsed;
                        if (now - item.At < TimeSpan.FromMinutes(minutes)) {
                            Schedule(item.At.AddMinutes(minutes));
                            return (parsed, false);
                        }
                    }
                } catch (Exception ex) when (ex is JsonException or NullReferenceException or FormatException) { }
            }
            if (Retry.TryGetValue(part, out var retry) && retry > now && retry <= now.AddMinutes(5)) {
                Schedule(retry);
                if (allowStale && old != null) return (old, true);
                throw new InvalidOperationException("Weather retry pending");
            }
        }
        try {
            var value = await fetch();
            if (!valid(value)) throw new InvalidDataException("Invalid weather component");
            lock (_sync) {
                Items[part] = new(now, JsonSerializer.SerializeToElement(value));
                Retry.Remove(part);
                Schedule(now.AddMinutes(minutes));
                Dirty = true;
            }
            return (value, false);
        } catch (OperationCanceledException ex) when (ex is not TaskCanceledException || ex.InnerException is not TimeoutException) {
            throw;
        } catch {
            lock (_sync) {
                Retry[part] = now.AddMinutes(5);
                Schedule(Retry[part]);
                Dirty = true;
            }
            if (allowStale && old != null) return (old, true);
            throw;
        }
    }

    private void Schedule(DateTimeOffset at)
    {
        if (at < Next) Next = at;
    }
}

internal static class WeatherStorage
{
    internal static void Write<T>(string path, T value)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(value));
            File.Move(temp, path, true);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) {
            System.Diagnostics.Trace.WriteLine("Weather cache write failed: " + ex.GetType().Name);
        } finally {
            try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}

// Only fixed endpoint and trigger names may be written. Group by local request start date.
internal static class WeatherUsage
{
    internal sealed record Count(string Day,string Endpoint,string Trigger,int Started,int Succeeded);
    internal static void Record(string root,DateTimeOffset at,string endpoint,string trigger,bool success)
    {
        var day = at.ToLocalTime().ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);
        var path = Path.Combine(root,"qweather-usage.json");
        using var mutex = new Mutex(false, @"Local\AIBotBridge.WeatherUsage");
        try { if (!mutex.WaitOne(1500)) return; } catch (AbandonedMutexException) { }
        try {
            List<Count> rows = [];
            try {
                var file = new FileInfo(path);
                if (file.Exists && file.Length < 512_000)
                    rows = JsonSerializer.Deserialize<List<Count>>(File.ReadAllBytes(path)) ?? [];
            } catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
            rows.RemoveAll(r => r == null || !DateOnly.TryParseExact(r.Day,"yyyy-MM-dd",out var d) ||
                d < DateOnly.FromDateTime(at.LocalDateTime).AddDays(-29) || string.CompareOrdinal(r.Day,day)>0);
            int i = rows.FindIndex(r => r.Day==day && r.Endpoint==endpoint && r.Trigger==trigger);
            if (i<0) { i=rows.Count; rows.Add(new(day,endpoint,trigger,0,0)); }
            var row=rows[i];
            rows[i]=success ? row with { Succeeded=row.Succeeded+1 } : row with { Started=row.Started+1 };
            WeatherStorage.Write(path,rows);
        } finally { mutex.ReleaseMutex(); }
    }
}
