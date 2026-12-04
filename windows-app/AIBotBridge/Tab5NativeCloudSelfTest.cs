using System.Text;
using System.Text.Json;
namespace AIBotBridge;

internal static class Tab5NativeCloudSelfTest
{
    internal static void Run()
    {
        static void Require(bool value, string message) { if (!value) throw new InvalidOperationException("Native cloud: " + message); }
        static void Reject(Action action) { try { action(); } catch (IOException) { return; } throw new InvalidOperationException("Malformed native metadata accepted"); }
        var now = DateTimeOffset.FromUnixTimeSeconds(1796342400);
        byte[] list = Convert.FromBase64String("Cq8BCmpyJDAwMDAwMDAwLTAwMDAtNDAwMC04MDAwLTAwMDAwMDAwMDAwMYoBE+S6keerr+a1i+ivlQrmiafooYzqAQIiAIACxITI2AaqAR9wcml2YXRlIHByZXZpZXcgbXVzdCBub3QgZXNjYXBlCkFyJDAwMDAwMDAwLTAwMDAtNDAwMC04MDAwLTAwMDAwMDAwMDAwMooBDOepuumXsuS7u+WKoeoBAhIAgAKAhcjYBg==");
        var rows = Tab5NativeCloud.ParseThreads(list, now);
        Require(rows.Count == 2 && rows[0].State == "pending" && rows[1].State == "unknown", "real runtime status mapping");
        Require(rows[0].Title == "云端测试\n执行", "UTF-8 title");
        Require(!JsonSerializer.Serialize(rows).Contains("private preview"), "preview omitted from parsed model");
        Reject(() => Tab5NativeCloud.ParseThreads(Convert.FromBase64String("CtgBCmpyJDAwMDAwMDAwLTAwMDAtNDAwMC04MDAwLTAwMDAwMDAwMDAwMYoBE+S6keerr+a1i+ivlQrmiafooYzqAQIiAIACxITI2AaqAR9wcml2YXRlIHByZXZpZXcgbXVzdCBub3QgZXNjYXBlCmpyJDAwMDAwMDAwLTAwMDAtNDAwMC04MDAwLTAwMDAwMDAwMDAwMYoBE+S6keerr+a1i+ivlQrmiafooYzqAQIiAIACxITI2AaqAR9wcml2YXRlIHByZXZpZXcgbXVzdCBub3QgZXNjYXBl"), now));
        Reject(() => Tab5NativeCloud.ParseThreads(Convert.FromBase64String("Cj8KPXIkMDAwMDAwMDAtMDAwMC00MDAwLTgwMDAtMDAwMDAwMDAwMDAzigEDYmFk6gECIgCAAoCFyNgG6gECEgA="), now));
        Reject(() => Tab5NativeCloud.ParseThreads(list[..^1], now));
        Reject(() => Tab5NativeCloud.Proto.Read([128,128,128,128,128,128,128,128,128,2]));
        foreach (string code in new[] { "7", "16" })
        {
            try { Tab5NativeCloud.ValidateStatus(new[] { code }); throw new InvalidOperationException("Authentication error not classified"); }
            catch (Tab5NativeCloud.AuthUnavailable) { }
        }
        Tab5NativeCloud.ValidateStatus(new[] { "0" });
        Reject(() => Tab5NativeCloud.ValidateStatus(Array.Empty<string>()));
        Reject(() => Tab5NativeCloud.ValidateStatus(new[] { "0", "0" }));
        var states = new[] { "completed", "unknown", "error", "unknown" };
        var turns = new[] { "CioKKCIkMDAwMDAwMDAtMDAwMC00MDAwLTgwMDAtMDAwMDAwMDAwMDExQAE=", "CioKKCIkMDAwMDAwMDAtMDAwMC00MDAwLTgwMDAtMDAwMDAwMDAwMDExQAI=", "CioKKCIkMDAwMDAwMDAtMDAwMC00MDAwLTgwMDAtMDAwMDAwMDAwMDExQAM=", "CioKKCIkMDAwMDAwMDAtMDAwMC00MDAwLTgwMDAtMDAwMDAwMDAwMDExQAQ=" };
        for (int n = 0; n < states.Length; n++) Require(Tab5NativeCloud.ParseTurn(Convert.FromBase64String(turns[n])) == states[n], "turn metadata determines completion");
        byte[] frame = new byte[list.Length + 5]; list.CopyTo(frame, 5);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(frame.AsSpan(1, 4), (uint)list.Length);
        Require(Tab5NativeCloud.Unframe(frame).SequenceEqual(list), "bounded uncompressed unary frame");
        frame[0] = 1; Reject(() => Tab5NativeCloud.Unframe(frame)); frame[0] = 0;
        Reject(() => Tab5NativeCloud.Unframe(frame[..^1]));
        Reject(() => Tab5NativeCloud.Unframe(new byte[Tab5NativeCloud.MaximumBytes + 6]));
        byte[] active = Encoding.UTF8.GetBytes("{\"tasks\":[{\"id\":\"fixture\",\"title\":\"account scoped\",\"status\":\"pending\",\"updated_at\":\"" + DateTimeOffset.UtcNow.ToString("O") + "\"}]}");
        var pending = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var monitor = new Tab5CloudActivity(() => throw new InvalidOperationException("No live CLI in fixture"), _ => pending.Task, () => 1);
        monitor.Snapshot(true, CancellationToken.None);
        monitor.ObserveOwner("first-account", 0);
        pending.SetResult(active);
        Require(SpinWait.SpinUntil(() => monitor.Snapshot(true, CancellationToken.None) is not null, 5000), "scoped sample completes");
        monitor.ObserveOwner("second-account", 0);
        Require(monitor.Snapshot(true, CancellationToken.None) is null, "account switch immediately removes prior title");
        monitor.ObserveOwner(null, 0);
        Require(monitor.Snapshot(true, CancellationToken.None) is null, "logout removes title");
        Console.WriteLine("Native Work/Cloud protocol and account isolation self-tests passed.");
    }
}
