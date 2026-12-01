using System.Buffers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace AIBotBridge;

internal sealed record LocalProviderUsage(long TokensToday, long LastActivity, string Model);
internal sealed class LocalUsageReader
{
    private const int MaxLineChars = 2_000_000;
    private sealed record Cache(ulong FileId, uint Volume, long Modified, long Length, long CompleteOffset, bool SkipOversizedLine,
        byte[] TailHash, Dictionary<string, LocalProviderUsage> Complete, Dictionary<string, LocalProviderUsage> Visible);
    private readonly Dictionary<string, Cache> _cache = new(StringComparer.OrdinalIgnoreCase);
    private DateTime _day;

    internal IReadOnlyDictionary<string, LocalProviderUsage> Capture(string claudeRoot, string codexRoot)
        => Capture(claudeRoot, codexRoot, DateTimeOffset.Now);

    internal IReadOnlyDictionary<string, LocalProviderUsage> Capture(string claudeRoot, string codexRoot, DateTimeOffset now)
    {
        var day = now.LocalDateTime.Date;
        if (_day != day) { _cache.Clear(); _day = day; }
        var totals = new Dictionary<string, LocalProviderUsage>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (root, codex) in new[] { (claudeRoot, false), (codexRoot, true) })
        {
            if (!Directory.Exists(root)) continue;
            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
            foreach (var file in new DirectoryInfo(root).EnumerateFiles("*.jsonl", options))
            {
                if (file.LastWriteTime < day) continue;
                var path = file.FullName;
                seen.Add(path);
                _cache.TryGetValue(path, out var cached);
                try
                {
                    using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    cached = ReadFile(stream, cached, codex, now);
                    _cache[path] = cached;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                if (cached is null) continue;
                foreach (var (provider, value) in cached.Visible)
                {
                    var old = totals.GetValueOrDefault(provider, new(0, 0, ""));
                    totals[provider] = new(old.TokensToday + value.TokensToday, Math.Max(old.LastActivity, value.LastActivity),
                        value.LastActivity >= old.LastActivity ? value.Model : old.Model);
                }
            }
        }
        foreach (var path in _cache.Keys.Where(path => !seen.Contains(path)).ToArray()) _cache.Remove(path);
        return totals;
    }

    private static Cache ReadFile(FileStream stream, Cache? prior, bool codex, DateTimeOffset now)
    {
        long length = stream.Length;
        bool identified = GetFileInformationByHandle(stream.SafeFileHandle, out var info);
        ulong id = ((ulong)info.IndexHigh << 32) | info.IndexLow;
        bool sameFile = identified && id != 0 && prior?.FileId == id && prior.Volume == info.Volume;
        if (sameFile && prior!.Length == length && prior.Modified == info.LastWrite) return prior;

        // A writer may truncate and regrow the same file between samples.
        bool append = sameFile && length > prior!.Length && prior.CompleteOffset >= 0
            && ReadTailHash(stream, prior.Length).AsSpan().SequenceEqual(prior.TailHash);
        long offset = append ? prior!.CompleteOffset : 0;
        var complete = append ? new Dictionary<string, LocalProviderUsage>(prior!.Complete) : new();
        var visible = complete;
        bool skipOversized = append && prior!.SkipOversizedLine;
        stream.Position = offset;
        if (offset == 0 && HasWideBom(stream))
        {
            // StreamReader also supported UTF-16/32 logs. Keep that compatibility path.
            using var reader = new StreamReader(stream, leaveOpen: true);
            string? line;
            while ((line = reader.ReadLine()) != null) ParseLine(line, codex, now, complete);
            offset = -1;
        }
        else
        {
            var buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
            var line = new ArrayBufferWriter<byte>();
            bool oversized = skipOversized;
            try
            {
                long position = offset;
                while (position < length)
                {
                    int count = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, length - position));
                    if (count == 0) throw new EndOfStreamException();
                    var bytes = buffer.AsSpan(0, count);
                    while (!bytes.IsEmpty)
                    {
                        int end = bytes.IndexOfAny((byte)'\n', (byte)'\r');
                        var part = end < 0 ? bytes : bytes[..end];
                        oversized |= part.Length > MaxLineChars * 3 - line.WrittenCount;
                        if (!oversized)
                        {
                            if (end >= 0 && line.WrittenCount == 0) ParseUtf8(part, codex, now, complete);
                            else line.Write(part);
                        }
                        if (end < 0) { position += bytes.Length; break; }
                        if (!oversized && line.WrittenCount > 0) ParseUtf8(line.WrittenSpan, codex, now, complete);
                        line.ResetWrittenCount();
                        oversized = false;
                        position += end + 1;
                        offset = position;
                        bytes = bytes[(end + 1)..];
                    }
                }
                // A complete JSON object without a newline remains visible. Re-read
                // just this provisional line on append, so it can never count twice.
                skipOversized = oversized;
                if (oversized) offset = length;
                if (!oversized && line.WrittenCount > 0)
                {
                    visible = new(complete);
                    ParseUtf8(line.WrittenSpan, codex, now, visible);
                }
            }
            finally { ArrayPool<byte>.Shared.Return(buffer, clearArray: true); }
        }
        return new(id, info.Volume, info.LastWrite, length, offset, skipOversized, ReadTailHash(stream, length), complete, visible);
    }

    private static byte[] ReadTailHash(FileStream stream, long length)
    {
        Span<byte> data = stackalloc byte[(int)Math.Min(128, length)];
        stream.Position = length - data.Length;
        stream.ReadExactly(data);
        return SHA256.HashData(data);
    }

    private static bool HasWideBom(FileStream stream)
    {
        Span<byte> prefix = stackalloc byte[4];
        int count = stream.ReadAtLeast(prefix, prefix.Length, throwOnEndOfStream: false);
        stream.Position = 0;
        return prefix[..count] is [0xff, 0xfe, ..] or [0xfe, 0xff, ..] or [0, 0, 0xfe, 0xff];
    }

    private static void ParseUtf8(ReadOnlySpan<byte> bytes, bool codex, DateTimeOffset now, Dictionary<string, LocalProviderUsage> values)
    {
        if (bytes.IndexOf(codex ? "token_count"u8 : "usage"u8) < 0) return;
        if (bytes.StartsWith(Encoding.UTF8.Preamble)) bytes = bytes[Encoding.UTF8.Preamble.Length..];
        ParseLine(Encoding.UTF8.GetString(bytes), codex, now, values);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct FileInformation
    {
        internal uint Attributes;
        internal long Created, LastAccess, LastWrite;
        internal uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }
    [DllImport("kernel32.dll")]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out FileInformation information);

    internal static Dictionary<string, LocalProviderUsage> Parse(IEnumerable<string> lines, bool codex, DateTimeOffset now)
    {
        var result = new Dictionary<string, LocalProviderUsage>();
        foreach (var line in lines) ParseLine(line, codex, now, result);
        return result;
    }

    private static void ParseLine(string line, bool codex, DateTimeOffset now, Dictionary<string, LocalProviderUsage> result)
    {
        if (line.Length > MaxLineChars || !line.Contains(codex ? "token_count" : "usage", StringComparison.Ordinal)) return;
        try
        {
            using var doc = JsonDocument.Parse(line); var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return;
            if (!DateTimeOffset.TryParse(Text(root,"timestamp"), out var time) || time.LocalDateTime.Date != now.LocalDateTime.Date || time > now.AddMinutes(1)) return;
            if (codex)
            {
                if (!root.TryGetProperty("payload",out var payload) || Text(payload,"type") != "token_count" || !payload.TryGetProperty("info",out var info) || info.ValueKind != JsonValueKind.Object || !info.TryGetProperty("total_token_usage",out var usage)) return;
                var old=result.GetValueOrDefault("codex",new(0,0,""));
                result["codex"] = new(Math.Max(old.TokensToday,Number(usage,"total_tokens")),Math.Max(old.LastActivity,time.ToUnixTimeSeconds()),"");
                return;
            }
            if (!root.TryGetProperty("message",out var message) || message.ValueKind != JsonValueKind.Object || !message.TryGetProperty("usage",out var data)) return;
            var model=Text(message,"model") ?? ""; var provider=Provider(model); if(provider.Length==0)return;
            long tokens=Number(data,"input_tokens")+Number(data,"output_tokens")+Number(data,"cache_creation_input_tokens")+Number(data,"cache_read_input_tokens");
            var previous=result.GetValueOrDefault(provider,new(0,0,""));
            result[provider]=new(previous.TokensToday+tokens,Math.Max(previous.LastActivity,time.ToUnixTimeSeconds()),time.ToUnixTimeSeconds()>=previous.LastActivity?model:previous.Model);
        }
        catch (JsonException) { }
    }
    internal static string Provider(string model)
    {
        var m=model.ToLowerInvariant().Split('/').Last();
        if(m.StartsWith("claude-"))return "claude";
        if(m.StartsWith("qwen"))return "alibaba";
        if(m.StartsWith("mimo")||m.Contains("xiaomi"))return "xiaomi";
        if(m.StartsWith("kimi")||m.StartsWith("moonshot")||m=="k3")return "kimi";
        if(m.StartsWith("minimax")||m.StartsWith("abab"))return "minimax";
        if(m.StartsWith("deepseek"))return "deepseek";
        return "";
    }
    private static string? Text(JsonElement value,string key)=>value.ValueKind==JsonValueKind.Object&&value.TryGetProperty(key,out var v)&&v.ValueKind==JsonValueKind.String?v.GetString():null;
    private static long Number(JsonElement value,string key)=>value.ValueKind==JsonValueKind.Object&&value.TryGetProperty(key,out var v)&&v.ValueKind==JsonValueKind.Number&&v.TryGetInt64(out var number)?Math.Max(0,number):0;
}
