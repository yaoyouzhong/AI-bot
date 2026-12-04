using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace AIBotBridge;

// Read-only Work/Cloud summaries and recent assistant progress. Protobuf tags
// follow OpenAI codex rust-v0.175.0-alpha.27 cloud-client (MIT/Apache-2.0).
// No activation, Attach, mutation, reasoning/tool output, or credential files.
internal static class Tab5NativeCloud
{
    internal const int MaximumBytes = 256 * 1024, MaximumProgressBytes = 4096;
    private const string Origin = "https://codex-cloud-backend.chatgpt.com/oaiproto.codex_app_server_backend.ThreadService/";
    private static readonly HttpClient Client = new(new HttpClientHandler {
        AllowAutoRedirect = false, UseCookies = false, MaxResponseHeadersLength = 16
    }) { Timeout = Timeout.InfiniteTimeSpan };
    internal sealed record Row(string Id, string Title, string State, long UpdatedAt);
    internal sealed class AuthUnavailable() : IOException("Cloud account unavailable");
    private sealed class Credentials(string bearer, string account, string owner)
    {
        internal string Bearer { get; } = bearer;
        internal string Account { get; } = account;
        internal string Owner { get; } = owner;
        public override string ToString() => "Cloud credentials [redacted]";
    }

    internal static async Task<byte[]> ReadAsync(string executable, Action<string?> observeOwner, CancellationToken token)
    {
        Credentials credentials;
        try { credentials = await Authenticate(executable, token); }
        catch { observeOwner(null); throw; }
        observeOwner(credentials.Owner);
        try
        {
            // Updated descending, 20 rows, non-archived, all originators.
            byte[] payload = await Unary("ListThreads", [16, 20, 24, 2, 32, 2, 40, 0, 50, 0], credentials, token);
            var row = ParseThreads(payload, DateTimeOffset.UtcNow)
                .OrderByDescending(r => r.State == "pending").ThenByDescending(r => r.UpdatedAt).FirstOrDefault();
            if (row is null) return JsonSerializer.SerializeToUtf8Bytes(new { tasks = Array.Empty<object>() });
            if (row.State == "unknown")
            {
                try
                {
                    byte[] request = Proto.String(1, row.Id).Concat(new byte[] { 24, 1, 32, 2 }).ToArray();
                    string state = ParseTurn(await Unary("ListTurns", request, credentials, token));
                    row = row with { State = state };
                }
                // A fresh idle snapshot is still unknown if turn metadata is
                // unavailable. Never equate idle/interrupted with completion.
                catch (AuthUnavailable) { throw; }
                catch (Exception ex) when (ex is IOException or HttpRequestException or OperationCanceledException) { }
            }
            string? progress = await ReadProgressAsync(row.Id,
                (request, lifetime) => Unary("ListItems", request, credentials, lifetime), token);
            string status = row.State switch { "completed" => "ready", _ => row.State };
            var task = new Dictionary<string, object> {
                ["id"] = row.Id, ["title"] = row.Title, ["status"] = status,
                ["updated_at"] = DateTimeOffset.FromUnixTimeSeconds(row.UpdatedAt).ToString("O"),
                ["environment_label"] = "Codex Cloud"
            };
            if (progress is not null) task["progress"] = progress;
            return JsonSerializer.SerializeToUtf8Bytes(new { tasks = new[] { task } });
        }
        catch (AuthUnavailable) { observeOwner(null); throw; }
    }

    internal static IReadOnlyList<Row> ParseThreads(byte[] payload, DateTimeOffset now)
    {
        var rows = new List<Row>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (byte[] raw in Proto.Rows(payload, 20))
        {
            var fields = Proto.Read(raw);
            string id = Proto.Text(fields, 14), title = Proto.Text(fields, 17, optional: true);
            if (!Guid.TryParseExact(id, "D", out _) || !ids.Add(id)) throw new IOException("Invalid cloud identity");
            ulong ephemeral = Proto.Number(fields, 9, optional: true);
            if (ephemeral > 1) throw new IOException("Invalid ephemeral flag");
            if (ephemeral == 1) continue;
            ulong stamp = Proto.Number(fields, 32);
            if (stamp > long.MaxValue) throw new IOException("Invalid cloud timestamp");
            long updated = (long)stamp;
            if (updated <= 0 || updated > now.ToUnixTimeSeconds() + 300) continue;
            var statuses = Proto.Read(Proto.Bytes(fields, 29));
            var known = statuses.Where(f => f.Tag is >= 1 and <= 4).ToArray();
            if (statuses.Count != 1 || known.Length != 1 || known[0].Kind != 2) throw new IOException("Unsupported cloud state");
            string state = known[0].Tag switch { 4 => "pending", 3 => "error", _ => "unknown" };
            if (state != "pending" && now.ToUnixTimeSeconds() - updated > 900) continue;
            rows.Add(new(id, title, state, updated));
        }
        return rows;
    }

    internal static string ParseTurn(byte[] payload)
    {
        var rows = Proto.Rows(payload, 1);
        if (rows.Count == 0) return "unknown";
        var fields = Proto.Read(rows[0]);
        // Completion still comes only from turn metadata, never message phase or item timestamps.
        if (!Guid.TryParseExact(Proto.Text(fields, 4), "D", out _)) throw new IOException("Invalid cloud turn");
        return Proto.Number(fields, 8) switch { 1 => "completed", 3 => "error", _ => "unknown" };
    }

    internal sealed record ProgressMessage(string Key, string Text)
    {
        public override string ToString() => "Cloud progress [redacted]";
    }
    internal sealed record ProgressPage(IReadOnlyList<ProgressMessage> Messages, string? NextCursor);

    // Only the selected thread is read. No attachment, control binding, or
    // unbounded pagination; a progress failure must not erase valid metadata.
    internal static async Task<string?> ReadProgressAsync(string threadId,
        Func<byte[], CancellationToken, Task<byte[]>> fetch, CancellationToken token)
    {
        try
        {
            if (!Guid.TryParseExact(threadId, "D", out _)) throw new IOException("Invalid cloud selector");
            var messages = new List<ProgressMessage>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            string? cursor = null;
            for (int page = 0; page < 2; page++)
            {
                byte[] request = Proto.String(1, threadId)
                    .Concat(cursor is null ? [] : Proto.String(3, cursor))
                    .Concat(new byte[] { 32, 8, 40, 2 }).ToArray(); // limit=8, descending; no shared access
                var result = ParseProgressPage(await fetch(request, token));
                foreach (var message in result.Messages)
                    if (seen.Add(message.Key)) { messages.Add(message); if (messages.Count == 2) break; }
                if (messages.Count == 2 || result.NextCursor is null) break;
                cursor = result.NextCursor;
            }
            if (messages.Count == 0) return null;
            // Server rows arrive newest first. Give both messages room so a
            // long older message cannot hide the most recent update.
            int budget = (MaximumProgressBytes - (messages.Count - 1) * 2) / messages.Count;
            return CleanProgress(string.Join("\n\n", messages.AsEnumerable().Reverse()
                .Select(m => CleanProgress(m.Text, budget))));
        }
        catch (AuthUnavailable) { throw; }
        catch (Exception ex) when (ex is IOException or HttpRequestException or OperationCanceledException) { return null; }
    }

    internal static ProgressPage ParseProgressPage(byte[] payload)
    {
        var page = Proto.Read(payload);
        string cursor = Proto.Text(page, 2, optional: true);
        if (Encoding.UTF8.GetByteCount(cursor) > 1024) throw new IOException("Cloud cursor too large");
        var messages = new List<ProgressMessage>();
        foreach (byte[] raw in Proto.Rows(payload, 8))
        {
            var entry = Proto.Read(raw);
            var item = Proto.Read(Proto.Bytes(entry, 2));
            var variants = item.Where(f => f.Tag is >= 1 and <= 19).ToArray();
            if (variants.Length > 1 || variants.Any(f => f.Kind != 2) ||
                variants.Length != 0 && item.Count != 1) throw new IOException("Ambiguous cloud item");
            if (variants.Length == 0 || variants[0].Tag != 3) continue; // do not parse other item identities or content
            string turn = Proto.Text(entry, 1, optional: true);
            if (turn.Length != 0 && !Guid.TryParseExact(turn, "D", out _)) throw new IOException("Invalid progress turn");
            var agent = Proto.Read(variants[0].Data);
            string id = Proto.Text(agent, 2);
            if (id.Length == 0 || Encoding.UTF8.GetByteCount(id) > 512) throw new IOException("Invalid progress identity");
            string? text = CleanProgress(Proto.Text(agent, 6));
            if (text is not null) messages.Add(new(id, text));
        }
        return new(messages, cursor.Length == 0 ? null : cursor);
    }

    internal static string? CleanProgress(string value, int maximumBytes = MaximumProgressBytes)
    {
        string normalized = value.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        string clean = string.Concat(normalized.EnumerateRunes().Select(r =>
            Rune.IsControl(r) && r.Value is not (9 or 10) ? " " : r.ToString())).Trim();
        if (clean.Length == 0) return null;
        if (Encoding.UTF8.GetByteCount(clean) <= maximumBytes) return clean;
        var result = new StringBuilder(); int count = 0;
        foreach (var rune in clean.EnumerateRunes())
        {
            if (count + rune.Utf8SequenceLength > maximumBytes - 3) break;
            result.Append(rune.ToString()); count += rune.Utf8SequenceLength;
        }
        return result.ToString().TrimEnd() + "\u2026";
    }

    internal static byte[] Unframe(byte[] data)
    {
        if (data.Length < 5 || data.Length > MaximumBytes + 5 || data[0] != 0 ||
            System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(1, 4)) != data.Length - 5)
            throw new IOException("Invalid cloud frame");
        return data[5..];
    }

    internal static void ValidateStatus(IEnumerable<string> values)
    {
        var codes = values.ToArray();
        if (codes.Contains("16") || codes.Contains("7")) throw new AuthUnavailable();
        if (codes.Length != 1 || codes[0] != "0") throw new IOException("Cloud RPC unavailable");
    }

    private static async Task<byte[]> Unary(string method, byte[] payload, Credentials credentials, CancellationToken token)
    {
        if (method is not ("ListThreads" or "ListTurns" or "ListItems")) throw new IOException("Read-only cloud method required");
        using var request = new HttpRequestMessage(HttpMethod.Post, Origin + method) {
            Version = HttpVersion.Version20, VersionPolicy = HttpVersionPolicy.RequestVersionExact
        };
        byte[] framed = new byte[5 + payload.Length];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(framed.AsSpan(1, 4), (uint)payload.Length);
        payload.CopyTo(framed, 5);
        request.Content = new ByteArrayContent(framed);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/grpc");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credentials.Bearer);
        request.Headers.Add("ChatGPT-Account-Id", credentials.Account);
        request.Headers.TE.Add(new TransferCodingWithQualityHeaderValue("trailers"));
        request.Headers.Add("grpc-accept-encoding", "identity");
        using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) throw new AuthUnavailable();
        if (response.Headers.TryGetValues("grpc-status", out var initialCodes) &&
            initialCodes.Any(c => c is "16" or "7")) throw new AuthUnavailable();
        if (response.StatusCode != HttpStatusCode.OK || response.Version.Major != 2 ||
            response.Content.Headers.ContentType?.MediaType is not ("application/grpc" or "application/grpc+proto"))
            throw new IOException("Cloud transport unavailable");
        await using var stream = await response.Content.ReadAsStreamAsync(token);
        using var output = new MemoryStream();
        byte[] buffer = new byte[8192];
        for (int count; (count = await stream.ReadAsync(buffer, token)) != 0;)
        {
            if (output.Length + count > MaximumBytes + 5) throw new IOException("Cloud response too large");
            output.Write(buffer, 0, count);
        }
        var codes = response.Headers.TryGetValues("grpc-status", out var headers) ? headers.ToList() : [];
        if (response.TrailingHeaders.TryGetValues("grpc-status", out var trailers)) codes.AddRange(trailers);
        ValidateStatus(codes);
        return Unframe(output.ToArray());
    }

    private static async Task<Credentials> Authenticate(string executable, CancellationToken token)
    {
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string arg in new[] { "app-server", "--listen", "stdio://" }) start.ArgumentList.Add(arg);
        using var child = Process.Start(start) ?? throw new AuthUnavailable();
        var reader = new Lines(child.StandardOutput.BaseStream);
        var drain = child.StandardError.BaseStream.CopyToAsync(Stream.Null, token);
        try
        {
            async Task<JsonElement> Call(int id, string method, object parameters)
            {
                await child.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new { id, method, @params = parameters }).AsMemory(), token);
                await child.StandardInput.FlushAsync(token);
                for (int n = 0; n < 64; n++)
                {
                    using var doc = JsonDocument.Parse(await reader.Read(token), new JsonDocumentOptions { MaxDepth = 16 });
                    var root = doc.RootElement;
                    if (root.TryGetProperty("method", out _)) {
                        if (root.TryGetProperty("id", out _)) throw new AuthUnavailable(); // no answering requests
                        continue;
                    }
                    if (root.TryGetProperty("id", out var rid) && rid.TryGetInt32(out int number) && number == id)
                    {
                        if (!root.TryGetProperty("result", out var result) || root.TryGetProperty("error", out _)) throw new AuthUnavailable();
                        return result.Clone();
                    }
                }
                throw new AuthUnavailable();
            }
            await Call(1, "initialize", new { clientInfo = new { name = "aibot_cloud_metadata", version = "1" } });
            await child.StandardInput.WriteLineAsync("{\"method\":\"initialized\"}".AsMemory(), token);
            await child.StandardInput.FlushAsync(token);
            var before = await Call(2, "account/read", new { refreshToken = false });
            var auth = await Call(3, "getAuthStatus", new { includeToken = true, refreshToken = false });
            var after = await Call(4, "account/read", new { refreshToken = false });
            static string Owner(JsonElement root)
            {
                if (root.GetProperty("account").GetProperty("type").GetString() != "chatgpt") throw new AuthUnavailable();
                string user = root.GetProperty("userId").GetString() ?? "";
                string account = root.GetProperty("workspaceRouting").GetProperty("chatgptAccountId").GetString() ?? "";
                if (user.Length is 0 or > 256 || !Safe(account, 128)) throw new AuthUnavailable();
                return user + "/" + account;
            }
            string owner = Owner(before);
            if (owner != Owner(after) || auth.GetProperty("authMethod").GetString() != "chatgpt") throw new AuthUnavailable();
            string bearer = auth.GetProperty("authToken").GetString() ?? "";
            if (!Safe(bearer, 20_000, dot: true)) throw new AuthUnavailable();
            string accountId = after.GetProperty("workspaceRouting").GetProperty("chatgptAccountId").GetString()!;
            return new(bearer, accountId, owner);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or FormatException) { throw new AuthUnavailable(); }
        finally
        {
            child.StandardInput.Close();
            try { if (!child.HasExited) child.Kill(entireProcessTree: true); }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            try { await drain; } catch (OperationCanceledException) { }
        }
    }
    private static bool Safe(string value, int maximum, bool dot = false) =>
        value.Length is > 0 && value.Length <= maximum && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' || dot && c == '.');

    private sealed class Lines(Stream stream)
    {
        private readonly List<byte> _buffer = [];
        internal async Task<byte[]> Read(CancellationToken token)
        {
            byte[] chunk = new byte[4096];
            for (int reads = 0; reads < 256; reads++)
            {
                int end = _buffer.IndexOf(10);
                if (end >= 0) { byte[] line = _buffer.Take(end).ToArray(); _buffer.RemoveRange(0, end + 1); return line; }
                int count = await stream.ReadAsync(chunk, token);
                if (count == 0 || _buffer.Count + count > 64 * 1024) throw new AuthUnavailable();
                _buffer.AddRange(chunk.AsSpan(0, count).ToArray());
            }
            throw new AuthUnavailable();
        }
    }

    internal static class Proto
    {
        internal sealed record Field(int Tag, int Kind, ulong Value, byte[] Data);
        internal static List<Field> Read(byte[] data)
        {
            if (data.Length > MaximumBytes) throw new IOException("Cloud message too large");
            int offset = 0;
            ulong Varint()
            {
                ulong value = 0;
                for (int shift = 0; shift <= 63; shift += 7)
                {
                    if (offset >= data.Length) throw new IOException("Truncated cloud field");
                    byte b = data[offset++];
                    if (shift == 63 && b > 1) throw new IOException("Invalid cloud number");
                    value |= (ulong)(b & 127) << shift;
                    if (b < 128) return value;
                }
                throw new IOException("Invalid cloud number");
            }
            var result = new List<Field>();
            while (offset < data.Length)
            {
                if (result.Count >= 2048) throw new IOException("Too many cloud fields");
                ulong key = Varint();
                if (key >> 3 is 0 or > 0x1fffffff) throw new IOException("Invalid cloud tag");
                int tag = (int)(key >> 3), kind = (int)(key & 7);
                if (kind == 0) { result.Add(new(tag, kind, Varint(), [])); continue; }
                ulong length = kind switch { 1 => 8, 2 => Varint(), 5 => 4, _ => throw new IOException("Unsupported cloud field") };
                if (length > (ulong)(data.Length - offset)) throw new IOException("Truncated cloud field");
                byte[] bytes = data.AsSpan(offset, (int)length).ToArray(); offset += (int)length;
                result.Add(new(tag, kind, 0, bytes));
            }
            return result;
        }
        private static Field? One(List<Field> fields, int tag, int kind, bool optional)
        {
            var found = fields.Where(f => f.Tag == tag).ToArray();
            if (found.Length == 0 && optional) return null;
            if (found.Length != 1 || found[0].Kind != kind) throw new IOException("Ambiguous cloud field");
            return found[0];
        }
        internal static byte[] Bytes(List<Field> fields, int tag) => One(fields, tag, 2, false)!.Data;
        internal static ulong Number(List<Field> fields, int tag, bool optional = false) => One(fields, tag, 0, optional)?.Value ?? 0;
        internal static string Text(List<Field> fields, int tag, bool optional = false)
        {
            try { return new UTF8Encoding(false, true).GetString(One(fields, tag, 2, optional)?.Data ?? []); }
            catch (DecoderFallbackException) { throw new IOException("Invalid cloud text"); }
        }
        internal static List<byte[]> Rows(byte[] payload, int limit)
        {
            var fields = Read(Bytes(Read(payload), 1));
            if (fields.Any(f => f.Tag == 1 && f.Kind != 2)) throw new IOException("Invalid cloud rows");
            var rows = fields.Where(f => f.Tag == 1).Select(f => f.Data).ToList();
            if (rows.Count > limit) throw new IOException("Too many cloud rows");
            return rows;
        }
        internal static byte[] String(int tag, string value)
        {
            byte[] text = Encoding.UTF8.GetBytes(value);
            if (tag is not (1 or 3) || text.Length > (tag == 1 ? 127 : 1024)) throw new IOException("Invalid cloud selector");
            var output = new List<byte> { (byte)((tag << 3) | 2) };
            uint length = (uint)text.Length;
            do { output.Add((byte)((length & 127) | (length > 127 ? 128U : 0))); length >>= 7; } while (length != 0);
            output.AddRange(text); return output.ToArray();
        }
    }
}
