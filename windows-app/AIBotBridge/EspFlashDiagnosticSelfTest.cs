using System.Text.Json;

namespace AIBotBridge;

// Fully synthetic, uses a temporary directory and injected runners only.
internal static class EspFlashDiagnosticSelfTest
{
    internal static async Task RunAsync(string? mockProcess = null)
    {
        var root = Path.Combine(Path.GetTempPath(), "aibot-esp-diagnostic-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var checks = new List<string>();
        void Check(bool condition, string label)
        {
            if (!condition) throw new InvalidOperationException("ESP diagnostic fixture failed: " + label);
            checks.Add(label);
        }
        string Log(string name) => Path.Combine(root, name + ".log");
        string[] Command(string baud, string marker = "synthetic-sensitive-backup-name") =>
            ["--chip", "esp8266", "--port", "COM987654", "--baud", baud, "read_flash", "0", "4194304", marker];
        string Read(string name) => File.ReadAllText(Log(name));
        try
        {
            var attempt = EspFlashDiagnostics.ForCommand(Command("115200"))!;
            var parser = new FlashOutputParser(attempt.Observe);
            parser.Feed("synthetic-sensitive-output\r294");
            parser.Feed("912 (7 %)\b262144 (6 %)\r");
            parser.Feed("99999999 (99 %)\r123456 (98 %)\r294912 (7 %) secret\n");
            parser.Finish();
            attempt.Failure(EspFlashDiagnostics.Category.nonzero_exit, 9, Log("progress"));
            var line = Read("progress");
            Check(line.Contains("phase=read_flash type=nonzero_exit exitCode=9 baud=115200 bytes=294912 percent=7"), "fixed progress across fragmented lines and noisy output");
            Check(!line.Contains("synthetic-sensitive") && !line.Contains("COM987654") && !line.Contains("secret") && !line.Contains("--chip"), "no raw sensitive output, argument, port or path");
            EspFlashDiagnostics.ForCommand(Command("unknown-rate"))!.Failure(EspFlashDiagnostics.Category.process_start, null, Log("unknown"));
            Check(Read("unknown").Contains("exitCode=unknown baud=unknown bytes=unknown percent=unknown"), "unknown values are not fabricated");
            var p4 = Command("115200"); p4[1] = "esp32p4";
            Check(EspFlashDiagnostics.ForCommand(p4) is null, "TAB5 excluded");
            var unsupported = Command("115200"); unsupported[6] = "other";
            Check(EspFlashDiagnostics.ForCommand(unsupported) is null, "unknown command excluded");
            File.WriteAllText(Log("bounded"), new string('x', EspFlashDiagnostics.MaximumBytes - 3));
            attempt.Failure(EspFlashDiagnostics.Category.nonzero_exit, 9, Log("bounded"));
            Check(new FileInfo(Log("bounded")).Length <= EspFlashDiagnostics.MaximumBytes &&
                Read("bounded").Contains("bytes=294912") && !Read("bounded").Contains("xxxx"), "bounded single local file retains fresh failure");
            // A diagnostic destination that is not writable must not throw.
            attempt.Failure(EspFlashDiagnostics.Category.process_start, null, root);
            Check(true, "unavailable log sink is best effort");

            var firmware = Path.Combine(root, "dummy.bin");
            File.WriteAllBytes(firmware, new byte[1024]);
            foreach (var scenario in new[] { "short", "hash" })
            {
                bool wrote = false;
                int writes = 0;
                var flasher = new FirmwareFlasher((args, _) =>
                {
                    if (args.Contains("image_info")) return Task.FromResult("");
                    if (args.Contains("flash_id")) return Task.FromResult("Detected flash size: 4MB");
                    if (args.Contains("read_flash"))
                    {
                        File.WriteAllBytes(args[^1], new byte[scenario == "short" ? 32 : 4194304]);
                        if (scenario == "hash") Directory.CreateDirectory(args[^1] + ".sha256");
                        return Task.FromResult("");
                    }
                    if (args.Contains("write_flash")) writes++;
                    return Task.FromResult("");
                }, _ => { }, diagnosticPath: Log(scenario));
                Exception? failure = null;
                try
                {
                    await flasher.ExecuteAsync("COM987654", firmware, Path.Combine(root, scenario),
                        false, () => wrote = true, CancellationToken.None, backupBefore: true);
                }
                catch (Exception ex) { failure = ex; }
                Check(failure is IOException or UnauthorizedAccessException && !wrote && writes == 0,
                    scenario + " backup failure still prevents any write");
                string expected = scenario == "short" ? "incomplete_backup" : "backup_io";
                Check(Read(scenario).Contains("phase=backup_validate type=" + expected + " exitCode=unknown baud=unknown bytes=unknown percent=unknown") &&
                    !Read(scenario).Contains(root) && !Read(scenario).Contains("COM987654"), scenario + " validation persisted only fixed category");
            }

            if (mockProcess is not null)
            {
                bool wrote = false;
                int attempts = 0, writes = 0;
                var flasher = new FirmwareFlasher(async (args, token) =>
                {
                    if (args.Contains("image_info")) return "";
                    if (args.Contains("flash_id")) return "Detected flash size: 4MB";
                    if (args.Contains("read_flash"))
                    {
                        attempts++;
                        return await FirmwareFlasher.RunProcessAsync(mockProcess, args, _ => { }, token,
                            TimeSpan.FromSeconds(4), Log("fallback"));
                    }
                    if (args.Contains("write_flash")) writes++;
                    return "";
                }, _ => { }, diagnosticPath: Log("fallback"));
                Exception? failure = null;
                try
                {
                    await flasher.ExecuteAsync("COM987654", firmware, Path.Combine(root, "fallback"),
                        false, () => wrote = true, CancellationToken.None, backupBefore: true);
                }
                catch (Exception ex) { failure = ex; }
                var entries = File.ReadAllLines(Log("fallback"));
                Check(failure is IOException && attempts == 2 && !wrote && writes == 0, "two synthetic failed reads retain original fallback and write gate");
                Check(entries.Length == 2 &&
                    entries[0].Contains("phase=read_flash type=nonzero_exit exitCode=7 baud=460800 bytes=8192 percent=0") &&
                    entries[1].Contains("phase=read_flash type=nonzero_exit exitCode=9 baud=115200 bytes=294912 percent=7"), "both failed rates persist ordered actual exit and progress");
                Check(entries.All(s => !s.Contains("synthetic-sensitive") && !s.Contains("COM987654") && !s.Contains(root)), "real mocked child output and argv not persisted");

                try
                {
                    await FirmwareFlasher.RunProcessAsync(mockProcess, Command("115200", "mock-idle"), _ => { },
                        CancellationToken.None, TimeSpan.FromSeconds(1), Log("idle"));
                    throw new InvalidOperationException("Expected idle failure");
                }
                catch (IOException) { }
                Check(Read("idle").Contains("phase=read_flash type=idle_timeout") && Read("idle").Contains("baud=115200 bytes=294912 percent=7"), "idle timeout records last progress");
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(6));
                try
                {
                    await FirmwareFlasher.RunProcessAsync(mockProcess, Command("115200", "mock-idle"),
                        s => { if(s == "294912 (7 %)") cts.Cancel(); }, cts.Token, TimeSpan.FromSeconds(4), Log("cancelled"));
                    throw new InvalidOperationException("Expected cancellation");
                }
                catch (OperationCanceledException) { }
                Check(Read("cancelled").Contains("phase=read_flash type=cancelled") && Read("cancelled").Contains("bytes=294912 percent=7"), "caller cancellation distinct from idle timeout");
                try
                {
                    await FirmwareFlasher.RunProcessAsync(Path.Combine(root,"missing-mock-process"), Command("115200"), _ => { }, default,
                        TimeSpan.FromSeconds(1), Log("start"));
                    throw new InvalidOperationException("Expected process start failure");
                }
                catch (System.ComponentModel.Win32Exception) { }
                Check(Read("start").Contains("phase=read_flash type=process_start exitCode=unknown baud=115200 bytes=unknown percent=unknown"), "failed process start records unknown exit");
            }
            Console.WriteLine(JsonSerializer.Serialize(new { suite = "esp8266-flash-diagnostics", passed = checks.Count, checks, mockChild = mockProcess is not null }));
        }
        finally { Directory.Delete(root, true); }
    }
}
