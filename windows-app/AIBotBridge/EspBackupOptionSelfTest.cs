using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace AIBotBridge;

// Only an in-process synthetic runner; never enumerate devices or execute esptool.
internal static class EspBackupOptionSelfTest
{
    internal static async Task RunAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "aibot-esp-backup-option-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var results = new List<object>();
        try
        {
            const int capacity = 256 * 1024;
            string firmware = Path.Combine(root, "firmware.bin");
            var image = new byte[2048]; image[0] = 0xe9;
            File.WriteAllBytes(firmware, image);
            var expected = new FlashUsbDevice("COM7", @"USBFIXTURE_A", "Fixture display");
            var replacement = new FlashUsbDevice("COM7", @"USBFIXTURE_B", "Different display");
            foreach (var (name, backup, backupOnly, current, fail, succeeded, written, commands) in new[]
            {
                ("direct", false, false, false, "", true, true, "image_info,flash_id,write_flash,verify_flash"),
                ("with-backup", true, false, false, "", true, true, "image_info,flash_id,read_flash,write_flash,verify_flash"),
                ("backup-only-unchecked", false, true, false, "", true, false, "flash_id,read_flash"),
                ("backup-short", true, false, false, "short", false, false, "image_info,flash_id,read_flash"),
                ("backup-read-failed", true, false, false, "read-error", false, false, "image_info,flash_id,read_flash"),
                ("backup-230400", true, false, false, "fast-middle", true, true, "image_info,flash_id,read_flash,read_flash,write_flash,verify_flash"),
                ("backup-115200", true, false, false, "fast-slow", true, true, "image_info,flash_id,read_flash,read_flash,read_flash,write_flash,verify_flash"),
                ("backup-all-fail", true, false, false, "fast-fail", false, false, "image_info,flash_id,read_flash,read_flash,read_flash"),
                ("backup-unknown-exit2", true, false, false, "unknown-exit", false, false, "image_info,flash_id,read_flash"),
                ("backup-permission", true, false, false, "permission", false, false, "image_info,flash_id,read_flash"),
                ("backup-disk-error", true, false, false, "disk-error", false, false, "image_info,flash_id,read_flash"),
                ("backup-unavailable-directory", true, false, false, "directory-file", false, false, "image_info,flash_id"),
                ("backup-identity-retry", true, false, false, "identity-retry", false, false, "image_info,flash_id,read_flash"),
                ("backup-cancel-retry", true, false, false, "cancel-retry", false, false, "image_info,flash_id,read_flash"),
                ("backup-hash-failed", true, false, false, "hash-error", false, false, "image_info,flash_id,read_flash"),
                ("backup-cancelled", true, false, false, "cancel-read", false, false, "image_info,flash_id,read_flash"),
                ("direct-cancelled", false, false, false, "cancel-id", false, false, "image_info,flash_id"),
                ("checked-cancelled-after-current", true, false, true, "cancel-current", false, false, "image_info,flash_id,read_flash,verify_flash"),
                ("direct-cancelled-after-current", false, false, true, "cancel-current", false, false, "image_info,flash_id,verify_flash"),
                ("direct-current", false, false, true, "", true, true, "image_info,flash_id,verify_flash,write_flash,verify_flash"),
                ("checked-current", true, false, true, "", true, true, "image_info,flash_id,read_flash,verify_flash,write_flash,verify_flash"),
                ("direct-current-mismatch", false, false, true, "current-mismatch", false, false, "image_info,flash_id,verify_flash"),
                ("checked-current-mismatch", true, false, true, "current-mismatch", false, false, "image_info,flash_id,read_flash,verify_flash"),
                ("direct-identity-changed", false, false, false, "identity-changed", false, false, "image_info,flash_id"),
                ("checked-identity-changed", true, false, false, "identity-changed", false, false, "image_info,flash_id,read_flash"),
                ("direct-invalid-image", false, false, false, "image-error", false, false, "image_info"),
                ("direct-unknown-capacity", false, false, false, "capacity-unknown", false, false, "image_info,flash_id"),
                ("direct-too-large", false, false, false, "too-large", false, false, "image_info,flash_id"),
                ("direct-write-failed", false, false, false, "write-error", false, true, "image_info,flash_id,write_flash"),
                ("direct-verify-failed", false, false, false, "verify-error", false, true, "image_info,flash_id,write_flash,verify_flash"),
                ("checked-verify-failed", true, false, false, "verify-error", false, true, "image_info,flash_id,read_flash,write_flash,verify_flash"),
                ("direct-verify-identity-changed", false, false, false, "verify-identity", false, true, "image_info,flash_id,write_flash"),
                ("direct-fallback", false, false, false, "fallback", true, true, "image_info,flash_id,flash_id,write_flash,verify_flash")
            })
            {
                string backupDirectory = Path.Combine(root, name);
                string selectedFirmware = firmware;
                if (fail == "too-large")
                {
                    selectedFirmware = Path.Combine(root, "large.bin");
                    File.WriteAllBytes(selectedFirmware, new byte[capacity + 1]);
                }
                string? sentinel = null;
                if (backup || backupOnly)
                {
                    if (fail == "directory-file") File.WriteAllText(backupDirectory, "not a directory");
                    else
                    {
                        Directory.CreateDirectory(backupDirectory);
                        sentinel = Path.Combine(backupDirectory, "old-backup.bin");
                        File.WriteAllText(sentinel, "prior backup unchanged");
                    }
                }
                using var cancel = new CancellationTokenSource();
                var readTargets = new List<string>(); var readRates = new List<string>();
                var executed = new List<string>(); var stages = new List<string>();
                var verifyCount = 0; var writeCallbackCount = 0; var writeAttempts = 0;
                bool identityChanged = false, callbackSeen = false;
                string? backupPath = null;
                Exception? error = null;
                var flasher = new FirmwareFlasher((args, token) =>
                {
                    token.ThrowIfCancellationRequested();
                    // Same physical-device gate as RunUsbAsync, without live discovery.
                    FlashDeviceSelection.RequireSame(expected, [identityChanged ? replacement : expected]);
                    string command = args.Single(arg => arg is "image_info" or "flash_id" or "read_flash" or "write_flash" or "verify_flash");
                    executed.Add(command);
                    bool writeOrPostVerify = command == "write_flash" || (command == "verify_flash" && callbackSeen);
                    if (writeOrPostVerify) Check(!token.CanBeCanceled, name + ": writes/verification must be non-cancellable");
                    else Check(token == cancel.Token, name + ": preparation must be cancellable");
                    if (command == "image_info" && fail == "image-error") throw new IOException("synthetic invalid image");
                    if (command == "flash_id")
                    {
                        if (fail == "fallback" && executed.Count(c => c == "flash_id") == 1) throw new EspToolFailure(EspFlashDiagnostics.Reason.stream_stopped, true, "synthetic read-only baud retry");
                        if (fail == "cancel-id") cancel.Cancel();
                        if (fail == "identity-changed" && !backup) identityChanged = true;
                        if (fail == "capacity-unknown") return Task.FromResult("Unknown");
                        return Task.FromResult("Detected flash size: 256 KB");
                    }
                    if (fail == "fallback" && command != "image_info")
                        Check(args[Array.IndexOf(args, "--baud") + 1] == "230400", "fallback baud not retained");
                    if (command == "read_flash")
                    {
                        Check(args[^3] == "0" && int.Parse(args[^2], CultureInfo.InvariantCulture) == capacity, name + ": full device backup required");
                        var readRate = args[Array.IndexOf(args, "--baud") + 1];
                        Check(readTargets.All(p => !File.Exists(p) && !Directory.Exists(Path.GetDirectoryName(p))), name + ": old failed attempt must be removed before retry");
                        Check(!readTargets.Contains(args[^1]) && Path.GetExtension(args[^1]) == ".partial" && Path.GetDirectoryName(Path.GetDirectoryName(args[^1])) == backupDirectory, name + ": attempt must be independently staged locally");
                        readTargets.Add(args[^1]); readRates.Add(readRate);
                        Check(new FileInfo(args[^1]).Length == 0, name + ": attempt begins empty");
                        if (fail is "fast-middle" or "fast-slow" or "fast-fail" or "identity-retry" or "cancel-retry")
                        {
                            bool failThis = fail == "fast-fail" || fail == "fast-slow" && readRate != "115200" ||
                                fail is not "fast-slow" && readRate == "460800";
                            if (failThis)
                            {
                                File.WriteAllBytes(args[^1], new byte[capacity / 4]);
                                if (fail == "identity-retry") identityChanged = true;
                                if (fail == "cancel-retry") cancel.Cancel();
                                // The pipeline must propagate caller cancellation rather than retry.
                                token.ThrowIfCancellationRequested();
                                throw new EspToolFailure(EspFlashDiagnostics.Reason.packet_stopped, true, "synthetic transport interruption");
                            }
                        }
                        if (fail == "unknown-exit") throw new EspToolFailure(EspFlashDiagnostics.Reason.unknown, true, "synthetic unknown exit");
                        if (fail == "permission") throw new EspToolFailure(EspFlashDiagnostics.Reason.serial_access, true, "synthetic access failure");
                        if (fail == "read-error" || fail == "disk-error") throw new IOException("synthetic read/file failure");
                        File.WriteAllBytes(args[^1], new byte[fail == "short" ? capacity - 1 : capacity]);
                        if (fail == "hash-error") Directory.CreateDirectory(args[^1] + ".sha256");
                        if (fail == "cancel-read") cancel.Cancel();
                        if (fail == "identity-changed") identityChanged = true;
                    }
                    if (command == "write_flash")
                    {
                        Check(callbackSeen, name + ": writing callback missing");
                        Check(args[^2] == "0x0" && args[^1] == selectedFirmware, name + ": wrong write target or image");
                        Check(!backup || Directory.GetFiles(backupDirectory, "*.sha256").Length == 1, name + ": must hash backup before writing");
                        if (fail is "fast-middle" or "fast-slow") Check(args[Array.IndexOf(args, "--baud") + 1] == readRates[^1], name + ": write uses last successful read rate");
                        ++writeAttempts;
                        if (fail == "write-error") throw new IOException("synthetic write failure");
                        if (fail == "verify-identity") identityChanged = true;
                    }
                    if (command == "verify_flash")
                    {
                        Check(args[^2] == "0x0" && args[^1] == selectedFirmware, name + ": wrong verify target or image");
                        ++verifyCount;
                        if (!callbackSeen && fail == "current-mismatch") throw new IOException("synthetic current firmware mismatch");
                        if (!callbackSeen && fail == "cancel-current") cancel.Cancel();
                        if (callbackSeen && fail == "verify-error") throw new IOException("synthetic verify failure");
                    }
                    return Task.FromResult("OK");
                }, _ => { }, stage => stages.Add(stage.Code));
                try
                {
                    backupPath = await flasher.ExecuteAsync(expected.Port, selectedFirmware, backupDirectory, backupOnly,
                        () => { ++writeCallbackCount; callbackSeen = true; }, cancel.Token, current, backupBefore: backup);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException) { error = ex; }

                if (sentinel is not null)
                {
                    Check(File.ReadAllText(sentinel) == "prior backup unchanged", name + ": prior backup preserved");
                    Check(!Directory.EnumerateDirectories(backupDirectory).Any(), name + ": no owned staging leftovers");
                    bool validBackupCreated = (succeeded || fail is "cancel-current" or "current-mismatch" or "identity-changed" or "verify-error") && backup || succeeded && backupOnly;
                    Check(Directory.GetFiles(backupDirectory,"*.sha256").Length == (validBackupCreated ? 1 : 0), name + ": only verified completed backup kept");
                }
                if (fail == "fast-middle") Check(readRates.SequenceEqual(new[]{"460800","230400"}), name + ": intermediate rate");
                if (fail is "fast-slow" or "fast-fail") Check(readRates.SequenceEqual(new[]{"460800","230400","115200"}), name + ": bounded three rates");
                if (fail is "read-error" or "unknown-exit" or "permission" or "disk-error" or "cancel-retry" or "identity-retry")
                    Check(readRates.SequenceEqual(new[]{"460800"}), name + ": no unsupported retry");
                Check((error is null) == succeeded, name + ": unexpected result " + error?.Message);
                Check(writeAttempts == (written ? 1 : 0), name + ": wrong write count");
                Check(writeCallbackCount <= 1 && (!backupOnly || writeCallbackCount == 0), name + ": invalid writing callback");
                Check(executed.SequenceEqual(commands.Split(',')), name + ": actual commands " + string.Join(",", executed));
                if (fail.StartsWith("cancel", StringComparison.Ordinal))
                    Check(error is OperationCanceledException, name + ": cancellation swallowed");
                if (!backup && !backupOnly)
                {
                    Check(backupPath is null && !Directory.Exists(backupDirectory), name + ": no-backup must not create or return a backup");
                    Check(!stages.Contains("backup_size"), name + ": no-backup must not report backup stage");
                }
                if (succeeded && (backup || backupOnly))
                {
                    Check(backupPath is not null && new FileInfo(backupPath).Length == capacity, name + ": missing complete backup");
                    using var input = File.OpenRead(backupPath!);
                    var hash = Convert.ToHexString(SHA256.HashData(input)).ToLowerInvariant();
                    Check(File.ReadAllText(backupPath! + ".sha256") == hash + "  " + Path.GetFileName(backupPath) + "\n", name + ": bad checksum sidecar");
                }
                Check(succeeded && !backupOnly ? verifyCount == (current ? 2 : 1) : true, name + ": verified success missing");
                results.Add(new { name, passed = true, commands = executed, stages, wrote = writeAttempts != 0, successful = succeeded, backupReturned = backupPath is not null, error = error?.GetType().Name, readRates });
            }
            Console.WriteLine(JsonSerializer.Serialize(new { status = "pass", source = "FirmwareFlasher.ExecuteAsync + FlashDeviceSelection.RequireSame", synthetic = true, tests = results.Count, results }));
        }
        finally { Directory.Delete(root, true); }

        static void Check(bool condition, string reason) { if (!condition) throw new InvalidOperationException(reason); }
    }
}
