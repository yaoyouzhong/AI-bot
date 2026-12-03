using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace AIBotBridge;

// Deliberately has no task ID or command binding. Cloud task IDs are not local
// desktop conversation IDs, and a cloud list response grants no mutation rights.
internal sealed record Tab5CloudSummary(string Title, string Environment, string State, long UpdatedAt);

internal sealed class Tab5CloudActivity
{
    private const int Limit = 20, MaximumBytes = 256 * 1024;
    private readonly object _gate = new();
    private readonly Func<string> _executable;
    private readonly Func<CancellationToken, Task<byte[]>>? _readFixture;
    private readonly Func<long> _clock;
    private long _next, _sampledAt, _generation;
    private bool _enabled, _running, _failed;
    private Tab5CloudSummary? _last;

    internal Tab5CloudActivity(Func<string> executable, Func<CancellationToken, Task<byte[]>>? readFixture = null, Func<long>? clock = null)
    {
        _executable = executable; _readFixture = readFixture; _clock = clock ?? (() => Environment.TickCount64);
    }

    // Never block the status publisher or run a live command from a fixture.
    internal Tab5CloudSummary? Snapshot(bool enabled, CancellationToken lifetime)
    {
        lock (_gate)
        {
            if (!enabled || lifetime.IsCancellationRequested)
            {
                if (_enabled) { _generation++; _last = null; _enabled = false; _next = 0; }
                return null;
            }
            _enabled = true;
            long now = _clock();
            if (!_running && now >= _next)
            {
                _running = true;
                _next = now + 30_000;
                long generation = _generation;
                _ = Task.Run(async () =>
                {
                    bool success = false;
                    Tab5CloudSummary? value = null;
                    try { value = Parse(await (_readFixture?.Invoke(lifetime) ?? ReadAsync(lifetime)), DateTimeOffset.UtcNow); success = true; }
                    catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException or
                        UnauthorizedAccessException or System.ComponentModel.Win32Exception or
                        System.Runtime.InteropServices.COMException or OperationCanceledException or NotSupportedException) { }
                    finally
                    {
                        lock (_gate)
                        {
                            _running = false;
                            if (_enabled && generation == _generation && !lifetime.IsCancellationRequested)
                            {
                                _failed = !success;
                                if (success) { _last = value; _sampledAt = _clock(); }
                            }
                        }
                    }
                });
            }
            if (_last is null || now - _sampledAt > 90_000) return null;
            return _failed || now - _sampledAt > 45_000 ? _last with { State = "unknown" } : _last;
        }
    }

    internal static Tab5CloudSummary? Parse(byte[] json, DateTimeOffset now)
    {
        if (json.Length > MaximumBytes) throw new IOException("Cloud list too large");
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 16 });
        if (doc.RootElement.ValueKind != JsonValueKind.Object ||
            !doc.RootElement.TryGetProperty("tasks", out var tasks) || tasks.ValueKind != JsonValueKind.Array ||
            tasks.GetArrayLength() > Limit) throw new JsonException("Invalid cloud task list");
        var candidates = new List<Tab5CloudSummary>();
        foreach (var task in tasks.EnumerateArray())
        {
            if (task.ValueKind != JsonValueKind.Object) throw new JsonException("Invalid cloud task");
            string S(string key) => task.TryGetProperty(key, out var val) && val.ValueKind == JsonValueKind.String ? val.GetString()! : "";
            if (S("id").Length is 0 or > 512 ||
                !DateTimeOffset.TryParse(S("updated_at"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var updated) ||
                updated > now.AddMinutes(5)) continue;
            string state = S("status") switch {
                "pending" => "pending", // CLI combines queued and in-progress; do not claim exact running/waiting.
                "ready" or "applied" => "completed", "error" => "error", _ => ""
            };
            if (state.Length == 0 || state != "pending" && now - updated > TimeSpan.FromMinutes(15)) continue;
            string title = Clean(S("title"), 60), environment = Clean(S("environment_label"), 32);
            if (title.Length == 0) title = "Codex 云端任务";
            candidates.Add(new(title, environment, state, updated.ToUnixTimeSeconds()));
        }
        return candidates.OrderByDescending(t => t.State == "pending").ThenByDescending(t => t.UpdatedAt).FirstOrDefault();
    }

    private static string Clean(string value, int count) =>
        string.Concat(value.EnumerateRunes().Take(count).Select(r => Rune.IsControl(r) ? " " : r.ToString())).Trim();

    private async Task<byte[]> ReadAsync(CancellationToken lifetime)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        deadline.CancelAfter(TimeSpan.FromSeconds(12));
        var token = deadline.Token;
        var start = new ProcessStartInfo(_executable()) {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (string arg in new[] { "cloud", "list", "--json", "--limit", "20" }) start.ArgumentList.Add(arg);
        using var child = Process.Start(start) ?? throw new IOException("Cloud CLI unavailable");
        child.StandardInput.Close();
        try
        {
            // No stderr content retained, no shell, no credential retrieval.
            var drain = child.StandardError.BaseStream.CopyToAsync(Stream.Null, token);
            using var output = new MemoryStream();
            byte[] buffer = new byte[8192];
            while (true)
            {
                int count = await child.StandardOutput.BaseStream.ReadAsync(buffer, token);
                if (count == 0) break;
                if (output.Length + count > MaximumBytes) throw new IOException("Cloud list too large");
                output.Write(buffer, 0, count);
            }
            await child.WaitForExitAsync(token);
            await drain;
            if (child.ExitCode != 0) throw new IOException("Cloud CLI unavailable");
            return output.ToArray();
        }
        finally
        {
            try { if (!child.HasExited) child.Kill(entireProcessTree: true); }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
    }
}
