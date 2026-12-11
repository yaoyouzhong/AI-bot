using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace AIBotBridge;

// Local, bounded failure telemetry for ESP8266 only. No command lines,
// identities, tool output, paths, exception messages or backup data reach the sink.
internal static class EspFlashDiagnostics
{
    internal const int MaximumBytes = 64 * 1024;
    private static readonly object Gate = new();
    private static readonly Regex ReadProgress = new(@"^\s*([0-9]{1,8})\s*\(\s*([0-9]{1,3})\s*%\)\s*$", RegexOptions.CultureInvariant);
    internal enum Stage { image_info, flash_id, read_flash, write_flash, verify_flash, backup_prepare, backup_validate }
    internal enum Category { process_start, process_io, nonzero_exit, idle_timeout, timeout, cancelled, backup_io, incomplete_backup }

    internal sealed class Attempt(Stage stage, int? baud, long? length)
    {
        private long? _bytes;
        private int? _percent;
        private readonly object _gate = new();

        internal void Observe(string line)
        {
            if (stage != Stage.read_flash || length is null) return;
            var match = ReadProgress.Match(line);
            if (!match.Success ||
                !long.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var bytes) ||
                !int.TryParse(match.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var percent) ||
                bytes > length.Value || percent > 100 ||
                Math.Abs(bytes * 100 - percent * length.Value) > length.Value) return;
            lock (_gate)
            {
                // A delayed stdout/stderr record must not roll progress back.
                if (_bytes is null || bytes >= _bytes) { _bytes = bytes; _percent = percent; }
            }
        }

        internal void Failure(Category category, int? exitCode, string? destination = null)
        {
            long? bytes;
            int? percent;
            lock (_gate) { bytes = _bytes; percent = _percent; }
            Write(stage, category, exitCode, baud, bytes, percent, destination);
        }
    }

    internal static Attempt? ForCommand(string[] args)
    {
        if (args.Length < 3 || args[0] != "--chip" || args[1] != "esp8266") return null;
        if (args[2] == "image_info") return new(Stage.image_info, null, null);
        if (args.Length < 7 || args[2] != "--port" || args[4] != "--baud") return null;
        int? baud = args[5] switch { "460800" => 460800, "115200" => 115200, _ => null };
        Stage? stage = args[6] switch {
            "flash_id" => Stage.flash_id, "read_flash" => Stage.read_flash,
            "write_flash" => Stage.write_flash, "verify_flash" => Stage.verify_flash, _ => null
        };
        if (stage is null) return null;
        long? length = null;
        if (stage == Stage.read_flash && args.Length == 10 && args[7] == "0" &&
            long.TryParse(args[8], NumberStyles.None, CultureInfo.InvariantCulture, out var capacity) &&
            capacity is >= 256 * 1024 and <= 16 * 1024 * 1024) length = capacity;
        return new(stage.Value, baud, length);
    }

    internal static void BackupFailure(Stage stage, Category category, string? destination)
        => Write(stage, category, null, null, null, null, destination);

    private static string Number(long? number) => number?.ToString(CultureInfo.InvariantCulture) ?? "unknown";

    private static void Write(Stage stage, Category category, int? exitCode, int? baud, long? bytes, int? percent, string? destination)
    {
        // Diagnostics must never rescue a failed operation or replace its exception.
        try
        {
            var path = destination ?? Path.Combine(AppPaths.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "AI-bot", "diagnostics", "esp8266-flash.log");
            var record = Encoding.UTF8.GetBytes(FormattableString.Invariant(
                $"{DateTimeOffset.UtcNow:O} phase={stage} type={category} exitCode={Number(exitCode)} baud={Number(baud)} bytes={Number(bytes)} percent={Number(percent)}\n"));
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                // One current file only; enforce the cap before every append.
                using var file = new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read);
                if (file.Length + record.Length > MaximumBytes) file.SetLength(0);
                file.Seek(0, SeekOrigin.End);
                file.Write(record);
            }
        }
        catch { /* Best effort only; no change to the original flash failure. */ }
    }
}
