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

    // Only fixed terminal forms from the bundled esptool 4.9.1 are recognized.
    // Neither the exception text nor variable serial/flash data goes to disk.
    internal enum Reason
    {
        unknown, serial_access, serial_exception, disk_permission, disk_full, disk_path, no_data, stream_stopped, packet_stopped,
        invalid_packet_head, invalid_slip_escape, corrupt_packet, read_length, invalid_digest,
        digest_mismatch, chip_stopped, response_mismatch, read_idle_after_progress,
        read_idle_no_progress, operation_timeout
    }

    private static bool Match(string value, string pattern) =>
        Regex.IsMatch(value, pattern, RegexOptions.CultureInvariant);

    internal static Reason? TerminalReason(string line)
    {
        // A terminal error may contain variable hex values, filenames and OS
        // error text. Recognize the stable syntax, discard every variable.
        const string fatal = "A fatal error occurred: ";
        const string serial = "A serial exception error occurred: ";
        if (line.StartsWith(serial, StringComparison.Ordinal))
        {
            var value = line[serial.Length..];
            if (value.Contains("Access is denied", StringComparison.OrdinalIgnoreCase) ||
                value.Contains("Permission denied", StringComparison.OrdinalIgnoreCase) ||
                value.StartsWith("could not open port", StringComparison.OrdinalIgnoreCase))
                return Reason.serial_access;
            return Reason.serial_exception; // not proof of a rate-recoverable condition
        }
        // Python file errors from the pinned executable are also recognized
        // by stable prefix only, without persisting any file path.
        if (line.StartsWith("PermissionError: [Errno 13] Permission denied", StringComparison.Ordinal))
            return Reason.disk_permission;
        if (line.StartsWith("OSError: [Errno 28] No space left on device", StringComparison.Ordinal))
            return Reason.disk_full;
        if (line.StartsWith("FileNotFoundError: [Errno 2] No such file or directory", StringComparison.Ordinal))
            return Reason.disk_path;
        if (!line.StartsWith(fatal, StringComparison.Ordinal)) return null;
        var text = line[fatal.Length..];
        return text switch
        {
            "No serial data received." => Reason.no_data,
            "Serial data stream stopped: Possible serial noise or corruption." => Reason.stream_stopped,
            "The chip stopped responding." => Reason.chip_stopped,
            "Response doesn't match request" => Reason.response_mismatch,
            "Read more than expected" => Reason.read_length,
            _ when Match(text, @"\APacket content transfer stopped \(received [0-9]+ bytes\)\z") => Reason.packet_stopped,
            _ when Match(text, @"\AInvalid head of packet \(0x[0-9a-fA-F]+\): Possible serial noise or corruption\.\z") => Reason.invalid_packet_head,
            _ when Match(text, @"\AInvalid SLIP escape \(0xdb, 0x[0-9a-fA-F]+\)\z") => Reason.invalid_slip_escape,
            _ when Match(text, @"\ACorrupt data, expected 0x[0-9a-fA-F]+ bytes but received 0x[0-9a-fA-F]+ bytes\z") => Reason.corrupt_packet,
            _ when Match(text, @"\AExpected digest, got: [0-9a-fA-F]*\z") => Reason.invalid_digest,
            _ when Match(text, @"\ADigest mismatch: expected [0-9a-fA-F]{32}, got [0-9a-fA-F]{32}\z") => Reason.digest_mismatch,
            _ => Reason.unknown
        };
    }

    internal static bool Recoverable(Reason reason) => reason is Reason.no_data or Reason.stream_stopped or
        Reason.packet_stopped or Reason.invalid_packet_head or Reason.invalid_slip_escape or Reason.corrupt_packet or
        Reason.read_length or Reason.invalid_digest or Reason.digest_mismatch or Reason.chip_stopped or
        Reason.response_mismatch or Reason.read_idle_after_progress;

    private static string Description(Reason reason) => reason switch
    {
        Reason.serial_access => "Serial access/open failed",
        Reason.serial_exception => "Unclassified serial exception",
        Reason.disk_permission => "Local file permission denied",
        Reason.disk_full => "Local filesystem full",
        Reason.disk_path => "Local file path not found",
        Reason.no_data => "No serial data received",
        Reason.stream_stopped => "Serial data stream stopped",
        Reason.packet_stopped => "Packet content transfer stopped",
        Reason.invalid_packet_head => "Invalid packet head",
        Reason.invalid_slip_escape => "Invalid SLIP escape",
        Reason.corrupt_packet => "Corrupt read packet",
        Reason.read_length => "Unexpected read length",
        Reason.invalid_digest => "Invalid read digest frame",
        Reason.digest_mismatch => "Read digest mismatch",
        Reason.chip_stopped => "Chip stopped responding",
        Reason.response_mismatch => "Response does not match request",
        Reason.read_idle_after_progress => "Read idle after confirmed progress",
        Reason.read_idle_no_progress => "Read idle without confirmed progress",
        Reason.operation_timeout => "Operation deadline elapsed",
        _ => "Unclassified tool failure"
    };

    internal sealed class Attempt(Stage stage, int? baud, long? length)
    {
        private long? _bytes;
        private int? _percent;
        private Reason? _terminal;
        private readonly object _gate = new();

        internal void Observe(string line)
        {
            if (TerminalReason(line) is {} recognized)
            {
                lock (_gate)
                {
                    // A second different terminal reason is ambiguous. Stop
                    // rather than granting a retry based on a single line.
                    if (_terminal is null) _terminal = recognized;
                    else if (_terminal != recognized) _terminal = Reason.unknown;
                }
            }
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

        internal Reason FailureReason(Category category, int? exitCode)
        {
            lock (_gate)
            {
                if (category == Category.nonzero_exit)
                {
                    // 4.9.1's FatalError exit is 2. Other exits (including
                    // pySerial access errors) cannot create a retry.
                    if (exitCode == 2) return _terminal ?? Reason.unknown;
                    return _terminal is {} reason && !Recoverable(reason) ? reason : Reason.unknown;
                }
                if (category == Category.idle_timeout)
                {
                    if (_terminal is not null) return Reason.unknown;
                    return stage == Stage.read_flash && _bytes is > 0 ?
                        Reason.read_idle_after_progress : Reason.read_idle_no_progress;
                }
                return category == Category.timeout ? Reason.operation_timeout : Reason.unknown;
            }
        }

        internal bool IsReadOnly => stage is Stage.flash_id or Stage.read_flash;

        internal void Failure(Category category, int? exitCode, string? destination = null)
        {
            long? bytes;
            int? percent;
            lock (_gate) { bytes = _bytes; percent = _percent; }
            Write(stage, category, exitCode, baud, bytes, percent, FailureReason(category, exitCode), destination);
        }
    }

    internal static Attempt? ForCommand(string[] args)
    {
        if (args.Length < 3 || args[0] != "--chip" || args[1] != "esp8266") return null;
        if (args[2] == "image_info") return new(Stage.image_info, null, null);
        if (args.Length < 7 || args[2] != "--port" || args[4] != "--baud") return null;
        int? baud = args[5] switch { "460800" => 460800, "230400" => 230400, "115200" => 115200, _ => null };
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
        => Write(stage, category, null, null, null, null, Reason.unknown, destination);

    private static string Number(long? number) => number?.ToString(CultureInfo.InvariantCulture) ?? "unknown";

    private static void Write(Stage stage, Category category, int? exitCode, int? baud, long? bytes, int? percent, Reason reason, string? destination)
    {
        // Diagnostics must never rescue a failed operation or replace its exception.
        try
        {
            var path = destination ?? Path.Combine(AppPaths.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "AI-bot", "diagnostics", "esp8266-flash.log");
            var record = Encoding.UTF8.GetBytes(FormattableString.Invariant(
                $"{DateTimeOffset.UtcNow:O} phase={stage} type={category} exitCode={Number(exitCode)} baud={Number(baud)} bytes={Number(bytes)} percent={Number(percent)} reason={reason} detail=\"{Description(reason)}\"\n"));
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
