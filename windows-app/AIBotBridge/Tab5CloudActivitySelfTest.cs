using System.Text;
using System.Text.Json;

namespace AIBotBridge;

internal static class Tab5CloudActivitySelfTest
{
    internal static void Run()
    {
        Tab5NativeCloudSelfTest.Run();
        static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException("Cloud activity: " + message); }
        var now = DateTimeOffset.Parse("2026-12-03T02:00:00Z");
        Tab5CloudSummary? Parse(string json) => Tab5CloudActivity.Parse(Encoding.UTF8.GetBytes(json), now);
        var active = Parse("""
            {"tasks":[
              {"id":"task_1","title":"完成","status":"ready","updated_at":"2026-12-03T01:59:59Z","environment_label":"AI-bot"},
              {"id":"task_2","title":"云端\n开发","status":"pending","updated_at":"2026-12-03T01:50:00Z","environment_label":"AI-bot"},
              {"id":"task_3","title":"旧失败","status":"error","updated_at":"2026-12-03T01:00:00Z"}
            ],"cursor":null}
            """);
        Require(active is { Title: "云端 开发", Environment: "AI-bot", State: "pending" }, "active outranks completion");
        Require(Parse("""{"tasks":[{"id":"task_4","title":"完成","status":"applied","updated_at":"2026-12-03T01:59:59Z"}]}""")?.State == "completed", "applied is completed");
        Require(Parse("""{"tasks":[{"id":"task_5","title":"异常","status":"error","updated_at":"2026-12-03T01:59:59Z"}]}""")?.State == "error", "error preserved");
        Require(Parse("""{"tasks":[{"id":"task_6","title":"old","status":"ready","updated_at":"2026-12-03T01:00:00Z"}]}""") is null, "old terminal tasks excluded");
        Require(Parse("""{"tasks":[{"id":"task_7","title":"other","status":"running","updated_at":"2026-12-03T01:59:59Z"}]}""") is null, "unknown status not misrepresented");
        Require(Parse("""{"tasks":[]}""") is null, "empty list clears");
        try { Parse("""{"tasks":{}}"""); throw new InvalidOperationException("Malformed cloud catalog accepted"); }
        catch (JsonException) { }
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(active));
        Require(!doc.RootElement.TryGetProperty("Id", out _) && !doc.RootElement.TryGetProperty("id", out _), "cloud summary has no operation identity");
        var withProgress = Parse("""{"tasks":[{"id":"progress_fixture","title":"synthetic","status":"pending","updated_at":"2026-12-03T01:59:59Z","progress":"first\r\nsecond\u0001line"}]}""");
        Require(withProgress?.Progress == "first\nsecond line", "optional progress normalized without changing state");
        using (var progressWire = JsonDocument.Parse(JsonSerializer.Serialize(withProgress))) {
            Require(progressWire.RootElement.GetProperty("Progress").GetString() == withProgress!.Progress &&
                !progressWire.RootElement.TryGetProperty("id", out _), "progress grants no operation identity");
        }
        Require(!doc.RootElement.TryGetProperty("Progress", out _), "missing progress omitted from summary");
        long clock = 1; int reads = 0;
        byte[] activeFixture = JsonSerializer.SerializeToUtf8Bytes(new { tasks = new[] {
            new { id = "task_fixture", title = "synthetic cloud", status = "pending", updated_at = DateTimeOffset.UtcNow, progress = "synthetic\nprogress" }
        }});
        var monitor = new Tab5CloudActivity(() => throw new InvalidOperationException("Real CLI not allowed in fixture"),
            _ => Interlocked.Increment(ref reads) == 1 ? Task.FromResult(activeFixture) : Task.FromException<byte[]>(new IOException("fixture failure")), () => Interlocked.Read(ref clock));
        Require(monitor.Snapshot(true, CancellationToken.None) is null, "first sample is asynchronous");
        Require(SpinWait.SpinUntil(() => monitor.Snapshot(true, CancellationToken.None)?.State == "pending", 5000), "fresh active sample");
        Require(reads == 1, "polls are bounded");
        Require(monitor.Snapshot(true, CancellationToken.None)?.Progress == "synthetic\nprogress", "fresh progress available");
        Interlocked.Exchange(ref clock, 31_001);
        Require(SpinWait.SpinUntil(() => monitor.Snapshot(true, CancellationToken.None)?.State == "unknown", 5000), "failed poll does not claim activity");
        Require(monitor.Snapshot(true, CancellationToken.None)?.Progress == "synthetic\nprogress", "unknown copy preserves progress");
        Interlocked.Exchange(ref clock, 91_002);
        Require(monitor.Snapshot(true, CancellationToken.None) is null, "expired cloud record removed");
        Require(monitor.Snapshot(false, CancellationToken.None) is null, "activity disabled clears record");
        Console.WriteLine("Cloud activity parser and refresh self-tests passed.");
    }
}
