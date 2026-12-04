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

        // Fixed independent ListItems fixtures contain assistant text, user
        // content, reasoning, command output and a future unknown item.
        static byte[] Decode(string value) => Convert.FromBase64String(value);
        const string thread = "00000000-0000-4000-8000-000000000001";
        byte[] mixed = Decode("Cu8CCj8KJDAwMDAwMDAwLTAwMDAtNDAwMC04MDAwLTAwMDAwMDAwMDAxMRIXGhUSA25ldzIKbmV3ZXIKbGluZSICEAEKNwokMDAwMDAwMDAtMDAwMC00MDAwLTgwMDAtMDAwMDAwMDAwMDExEg8KDTILdXNlciBzZWNyZXQKPAokMDAwMDAwMDAtMDAwMC00MDAwLTgwMDAtMDAwMDAwMDAwMDExEhQyEgoQcmVhc29uaW5nIHNlY3JldAo6CiQwMDAwMDAwMC0wMDAwLTQwMDAtODAwMC0wMDAwMDAwMDAwMTESEjoQCg5jb21tYW5kIHNlY3JldAo8CiQwMDAwMDAwMC0wMDAwLTQwMDAtODAwMC0wMDAwMDAwMDAwMTESFKIBERoPMg1mdXR1cmUgc2VjcmV0CjsKJDAwMDAwMDAwLTAwMDAtNDAwMC04MDAwLTAwMDAwMDAwMDAxMRITGhESA29sZDIKb2xkZXIKbGluZQ=="), first = Decode("CrICCj8KJDAwMDAwMDAwLTAwMDAtNDAwMC04MDAwLTAwMDAwMDAwMDAxMRIXGhUSA25ldzIKbmV3ZXIKbGluZSICEAEKNwokMDAwMDAwMDAtMDAwMC00MDAwLTgwMDAtMDAwMDAwMDAwMDExEg8KDTILdXNlciBzZWNyZXQKPAokMDAwMDAwMDAtMDAwMC00MDAwLTgwMDAtMDAwMDAwMDAwMDExEhQyEgoQcmVhc29uaW5nIHNlY3JldAo6CiQwMDAwMDAwMC0wMDAwLTQwMDAtODAwMC0wMDAwMDAwMDAwMTESEjoQCg5jb21tYW5kIHNlY3JldAo8CiQwMDAwMDAwMC0wMDAwLTQwMDAtODAwMC0wMDAwMDAwMDAwMTESFKIBERoPMg1mdXR1cmUgc2VjcmV0EgRuZXh0"), second = Decode("CscBCj8KJDAwMDAwMDAwLTAwMDAtNDAwMC04MDAwLTAwMDAwMDAwMDAxMRIXGhUSA25ldzIKbmV3ZXIKbGluZSICEAEKOwokMDAwMDAwMDAtMDAwMC00MDAwLTgwMDAtMDAwMDAwMDAwMDExEhMaERIDb2xkMgpvbGRlcgpsaW5lCkcKJDAwMDAwMDAwLTAwMDAtNDAwMC04MDAwLTAwMDAwMDAwMDAxMRIfGh0SBXRoaXJkMhRtdXN0IG5vdCBiZSBzZWxlY3RlZBIKc3RpbGwtbW9yZQ==");
        string? Progress(Func<byte[], CancellationToken, Task<byte[]>> fetch) =>
            Tab5NativeCloud.ReadProgressAsync(thread, fetch, CancellationToken.None).GetAwaiter().GetResult();
        int calls = 0;
        var text = Progress((request, _) => {
            calls++; var fields = Tab5NativeCloud.Proto.Read(request);
            Require(Tab5NativeCloud.Proto.Text(fields, 1) == thread &&
                Tab5NativeCloud.Proto.Number(fields, 4) == 8 && Tab5NativeCloud.Proto.Number(fields, 5) == 2 &&
                fields.All(f => f.Tag is not (2 or 6)), "bounded default-access history request");
            return Task.FromResult(mixed);
        });
        Require(calls == 1 && text == "older\nline\n\nnewer\nline", "only latest assistant text in chronological order");
        Require(text?.Contains("secret") == false, "user/reasoning/tool/future payloads excluded");

        Require(Progress((_, _) => Task.FromResult(Decode("CksKBRIDCgH/CgUSAzIB/woGEgSiAQH/CggKAf8SAzoB/wopEicaJRIMd2l0aG91dC10dXJuMhVyZWFkYWJsZSB3aXRob3V0IHR1cm4="))) == "readable without turn",
            "non-agent identity/content ignored and absent agent turn allowed");
        Require(Progress((_, _) => Task.FromResult(Decode("CikKJwoAEiMaIRIKZW1wdHktdHVybjITZW1wdHkgdHVybiBhY2NlcHRlZA=="))) == "empty turn accepted",
            "empty optional agent turn accepted");
        Require(Progress((_, _) => Task.FromResult(Decode("Co8BChESDxoNEgRzYW1lMgVuZXdlcgo3CiQwMDAwMDAwMC0wMDAwLTQwMDAtODAwMC0wMDAwMDAwMDAwMTESDxoNEgRzYW1lMgVvbGRlcgpBCiQwMDAwMDAwMC0wMDAwLTQwMDAtODAwMC0wMDAwMDAwMDAwMTESGRoXEgVvdGhlcjIOb2xkZXIgZGlzdGluY3Q="))) == "older distinct\n\nnewer",
            "agent identity deduplicates across optional turn presence");
        foreach (var malformed in new[] { "CikKJwoKbm90LWEtdXVpZBIZGhcSCGJhZC10dXJuMgttdXN0IHJlamVjdA==" })
            Reject(() => Tab5NativeCloud.ParseProgressPage(Decode(malformed)));
        // Newer envelopes must not poison the remaining independent history rows.
        Require(Progress((_, _) => Task.FromResult(Decode("CrcBCg8SDToB/6IBB2lnbm9yZWQKJxIlGhoSBW1peGVkIgIIATINZG8gbm90IGV4cG9zZaIBBmZ1dHVyZQonEiUaGxIGbWl4ZWQyIgIIATINZG8gbm90IGV4cG9zZToGb3BhcXVlCiISIKIBHRobEgZoaWRkZW4iAggBMg1kbyBub3QgZXhwb3NlCgQSAhgBCigSJhokEgpjb21tZW50YXJ5IgIIATISdmlzaWJsZSBjb21tZW50YXJ5"))) == "visible commentary",
            "unknown or ambiguous item envelopes skipped; later valid commentary retained");
        Require(Progress((_, _) => Task.FromResult(Decode("Co0BCg8SDToB/6IBB2lnbm9yZWQKJxIlGhoSBW1peGVkIgIIATINZG8gbm90IGV4cG9zZaIBBmZ1dHVyZQonEiUaGxIGbWl4ZWQyIgIIATINZG8gbm90IGV4cG9zZToGb3BhcXVlCiISIKIBHRobEgZoaWRkZW4iAggBMg1kbyBub3QgZXhwb3NlCgQSAhgB"))) is null,
            "ambiguous-only page contributes no visible text");
        Require(Tab5NativeCloud.ParseProgressPage(Decode("Ch0KGxIZGhQSBWtub3duMgttdXN0IHJlamVjdKIBAA==")).Messages.Count == 0, "ambiguous row never contributes text");
        Require(Tab5NativeCloud.ParseProgressPage(Decode("CgkKBxIFOgCiAQA=")).Messages.Count == 0, "ambiguous row never contributes text");
        Require(Tab5NativeCloud.ParseProgressPage(Decode("CkwKSgokMDAwMDAwMDAtMDAwMC00MDAwLTgwMDAtMDAwMDAwMDAwMDExEiIaDhIDYmFkMgd2aXNpYmxlOhAKDmNvbW1hbmQgc2VjcmV0")).Messages.Count == 0, "ambiguous row never contributes text");
        Reject(() => Tab5NativeCloud.ParseProgressPage(new byte[Tab5NativeCloud.MaximumBytes + 1]));

        calls = 0;
        text = Progress((request, _) => {
            var fields = Tab5NativeCloud.Proto.Read(request);
            Require(Tab5NativeCloud.Proto.Text(fields, 3, optional: true) == (calls == 0 ? "" : "next"), "cursor stays internal");
            return Task.FromResult(calls++ == 0 ? first : second);
        });
        Require(calls == 2 && text == "older\nline\n\nnewer\nline", "two-page maximum and overlap deduplication");
        calls = 0;
        Require(Progress((_, _) => { calls++; return Task.FromResult(Decode("CgASBG5leHQ=")); }) is null &&
            calls == 2, "cursor-only pages stop after the second request");
        Require(Tab5NativeCloud.Proto.String(3, new string('x', 200)).SequenceEqual(
            new byte[] {26,200,1}.Concat(Enumerable.Repeat((byte)'x', 200))), "opaque cursor length uses protobuf varint");
        Require(Progress((_, _) => Task.FromResult(Decode("CgA="))) is null, "empty progress omitted");
        calls = 0;
        Require(Progress((_, _) => ++calls == 1 ? Task.FromResult(first) :
            Task.FromException<byte[]>(new IOException("synthetic transport"))) is null, "optional progress failure omitted");
        Require(calls == 2, "ordinary failure not retried");
        try { Progress((_, _) => Task.FromException<byte[]>(new Tab5NativeCloud.AuthUnavailable()));
            throw new InvalidOperationException("Progress authentication failure swallowed"); }
        catch (Tab5NativeCloud.AuthUnavailable) { }
        using (var canceled = new CancellationTokenSource()) {
            canceled.Cancel();
            Require(Tab5NativeCloud.ReadProgressAsync(thread, (_, token) => Task.FromCanceled<byte[]>(token), canceled.Token)
                .GetAwaiter().GetResult() is null, "shared deadline ends optional progress");
        }
        foreach (var malformed in new[] { "CjEKLwokMDAwMDAwMDAtMDAwMC00MDAwLTgwMDAtMDAwMDAwMDAwMDExEgcaBRIDYmFk", "CjQKMgokMDAwMDAwMDAtMDAwMC00MDAwLTgwMDAtMDAwMDAwMDAwMDExEgoaCBIDYmFkMgH/", "CjsKOQokMDAwMDAwMDAtMDAwMC00MDAwLTgwMDAtMDAwMDAwMDAwMDExEhEaDxIDYmFkMgNvbmUyA3R3bw==", "CowDCioKJDAwMDAwMDAwLTAwMDAtNDAwMC04MDAwLTAwMDAwMDAwMDAxMRICCgAKKgokMDAwMDAwMDAtMDAwMC00MDAwLTgwMDAtMDAwMDAwMDAwMDExEgIKAAoqCiQwMDAwMDAwMC0wMDAwLTQwMDAtODAwMC0wMDAwMDAwMDAwMTESAgoACioKJDAwMDAwMDAwLTAwMDAtNDAwMC04MDAwLTAwMDAwMDAwMDAxMRICCgAKKgokMDAwMDAwMDAtMDAwMC00MDAwLTgwMDAtMDAwMDAwMDAwMDExEgIKAAoqCiQwMDAwMDAwMC0wMDAwLTQwMDAtODAwMC0wMDAwMDAwMDAwMTESAgoACioKJDAwMDAwMDAwLTAwMDAtNDAwMC04MDAwLTAwMDAwMDAwMDAxMRICCgAKKgokMDAwMDAwMDAtMDAwMC00MDAwLTgwMDAtMDAwMDAwMDAwMDExEgIKAAoqCiQwMDAwMDAwMC0wMDAwLTQwMDAtODAwMC0wMDAwMDAwMDAwMTESAgoA" })
            Reject(() => Tab5NativeCloud.ParseProgressPage(Decode(malformed)));
        Reject(() => Tab5NativeCloud.ParseProgressPage(new byte[] {10,0,18,129,8}.Concat(new byte[1025]).ToArray()));
        Require(Tab5NativeCloud.CleanProgress("\u0001first\r\nsecond\rthird\tline") == "first\nsecond\nthird\tline", "newlines survive control cleanup");
        Require(Tab5NativeCloud.CleanProgress("\u0000 \r\n") is null, "blank progress omitted");
        string bounded = Tab5NativeCloud.CleanProgress(new string('\u4e91', 1500))!;
        Require(Encoding.UTF8.GetByteCount(bounded) <= 4096 && bounded.EndsWith("\u2026") && !bounded.Contains('\ufffd'),
            "UTF-8 truncation is bounded and visible");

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
