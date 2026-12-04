using System.Text;
using System.Text.Json;

namespace AIBotBridge;

internal static class Tab5CloudActivitySelfTest
{
    internal static void Run()
    {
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
        Require(active is { Title: "云端 开发", Environment: "Codex Cloud · AI-bot", State: "pending" }, "active outranks completion");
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
        using (var progressWire = JsonDocument.Parse(JsonSerializer.Serialize(withProgress))) {
            Require(!progressWire.RootElement.TryGetProperty("Progress", out _) &&
                !progressWire.RootElement.TryGetProperty("progress", out _), "unsupported progress is never forwarded");
        }
        Tab5CloudCli.Owner? Owner(string json) {
            using var response = JsonDocument.Parse(json);
            return Tab5CloudCli.ParseOwner(response.RootElement);
        }
        var owner = Owner("""{"account":{"type":"chatgpt"},"userId":"fake-user","workspaceRouting":{"chatgptAccountId":"fake-workspace"}}""");
        Require(owner is not null, "public account and workspace metadata accepted");
        Require(Owner("""{"account":{"type":"chatgpt"},"userId":"fake-user"}""") is null, "older client without workspace identity unavailable");
        Require(Owner("""{"account":{"type":"chatgpt"},"workspaceRouting":{"chatgptAccountId":"fake-workspace"}}""") is null, "older client without user identity unavailable");
        Require(Owner("""{"account":{"type":"apiKey"},"userId":"fake-user","workspaceRouting":{"chatgptAccountId":"fake-workspace"}}""") is null, "API-only account unavailable");
        var scopedCalls = new List<string>();
        string? observed = null;
        byte[] ReadScoped(params Tab5CloudCli.Owner?[] owners) {
            var queue = new Queue<Tab5CloudCli.Owner?>(owners);
            return Tab5CloudCli.ReadScopedAsync(() => { scopedCalls.Add("owner"); return Task.FromResult(queue.Dequeue()); },
                () => { scopedCalls.Add("list"); return Task.FromResult(Encoding.UTF8.GetBytes("{\"tasks\":[]}")); },
                value => observed = value).GetAwaiter().GetResult();
        }
        Require(ReadScoped(owner, owner).Length > 0 && scopedCalls.SequenceEqual(new[] {"owner","list","owner"}) && observed is not null, "verified read order");
        void Reject(params Tab5CloudCli.Owner?[] owners) {
            scopedCalls.Clear();
            try { ReadScoped(owners); throw new InvalidOperationException("Unverified owner accepted"); }
            catch (IOException) { Require(observed is null, "failure purges previous owner"); }
        }
        Reject((Tab5CloudCli.Owner?)null);
        Require(scopedCalls.SequenceEqual(new[] {"owner"}), "old CLI never queries cloud list without account identity");
        Reject(owner, new Tab5CloudCli.Owner("fake-user", "another-workspace"));
        Reject(owner, new Tab5CloudCli.Owner("another-user", "fake-workspace"));
        Reject(owner, null);
        try {
            Tab5CloudCli.ReadScopedAsync(() => Task.FromResult(owner),
                () => Task.FromException<byte[]>(new IOException("Unsupported cloud command")),
                value => observed = value).GetAwaiter().GetResult();
            throw new InvalidOperationException("Unsupported cloud CLI accepted");
        } catch (IOException) { Require(observed is null, "unsupported command clears prior summary owner"); }

        long clock = 1; int reads = 0;
        byte[] activeFixture = JsonSerializer.SerializeToUtf8Bytes(new { tasks = new[] {
            new { id = "task_fixture", title = "synthetic cloud", status = "pending", updated_at = DateTimeOffset.UtcNow, progress = "synthetic\nprogress" }
        }});
        var monitor = new Tab5CloudActivity(() => throw new InvalidOperationException("Real CLI not allowed in fixture"),
            _ => Interlocked.Increment(ref reads) == 1 ? Task.FromResult(activeFixture) : Task.FromException<byte[]>(new IOException("fixture failure")), () => Interlocked.Read(ref clock));
        Require(monitor.Snapshot(true, CancellationToken.None) is null, "first sample is asynchronous");
        Require(SpinWait.SpinUntil(() => monitor.Snapshot(true, CancellationToken.None)?.State == "pending", 5000), "fresh active sample");
        Require(reads == 1, "polls are bounded");
        Interlocked.Exchange(ref clock, 31_001);
        Require(monitor.Snapshot(true, CancellationToken.None) is null, "prior account cleared during revalidation");
        Require(SpinWait.SpinUntil(() => Volatile.Read(ref reads) >= 2, 5000), "refresh attempted");
        Require(monitor.Snapshot(true, CancellationToken.None) is null, "failed poll does not expose prior title or claim activity");
        Interlocked.Exchange(ref clock, 91_002);
        Require(monitor.Snapshot(true, CancellationToken.None) is null, "expired cloud record removed");
        Require(monitor.Snapshot(false, CancellationToken.None) is null, "activity disabled clears record");
        Console.WriteLine("Cloud activity parser and refresh self-tests passed.");
    }
}
