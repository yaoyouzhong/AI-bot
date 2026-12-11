using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace AIBotBridge;

// Only the two setup methods are emitted. Never request history, resume, invoke a model,
// offer a terminal/filesystem/MCP service, approve a request, or route remote input.
internal enum AntigravitySessionState
{
    Idle, Connecting, Connected, MissingExecutable, MissingWorkspace,
    LoginRequired, Incompatible, Unavailable, Disconnected
}

internal static class AntigravityAcp
{
    internal const int MaxFrame = 65536;
    internal const int MaxNotifications = 64;
    internal static string InitializeRequest => JsonSerializer.Serialize(new {
        jsonrpc = "2.0", id = 0, method = "initialize",
        @params = new { protocolVersion = 1, clientCapabilities = new { },
            clientInfo = new { name = "ai-bot", title = "AI-bot", version = "1" } }
    });
    internal static string NewRequest(string directory) => JsonSerializer.Serialize(new {
        jsonrpc = "2.0", id = 1, method = "session/new",
        @params = new { cwd = directory, mcpServers = Array.Empty<object>() }
    });

    private static bool Text(JsonElement value, string name, string expected) =>
        value.TryGetProperty(name, out var item) && item.ValueKind == JsonValueKind.String &&
        item.GetString() == expected;
    private static bool Integer(JsonElement value, string name, int expected) =>
        value.TryGetProperty(name, out var item) && item.ValueKind == JsonValueKind.Number &&
        item.TryGetInt32(out int result) && result == expected;
    private static bool Object(JsonElement value, string name, out JsonElement item) =>
        value.TryGetProperty(name, out item) && item.ValueKind == JsonValueKind.Object;

    internal static async Task<string> ReadFrameAsync(TextReader input, CancellationToken token)
    {
        var text = new StringBuilder();
        var buffer = new char[1];
        while (await input.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false) != 0)
        {
            token.ThrowIfCancellationRequested();
            if (buffer[0] == '\n')
            {
                var frame = text.ToString();
                if (Encoding.UTF8.GetByteCount(frame) > MaxFrame) throw new InvalidDataException();
                return frame;
            }
            if (text.Length == MaxFrame) throw new InvalidDataException();
            text.Append(buffer[0]);
        }
        throw new EndOfStreamException();
    }

    private static async Task<(AntigravitySessionState State, JsonElement Result)> ReplyAsync(
        TextReader input, int id, CancellationToken token)
    {
        for (int i = 0; i < MaxNotifications; i++)
        {
            using var doc = JsonDocument.Parse(await ReadFrameAsync(input, token).ConfigureAwait(false));
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !Text(root, "jsonrpc", "2.0"))
                return (AntigravitySessionState.Incompatible, default);
            // Notifications are ignored; a server request is not accepted or answered.
            if (root.TryGetProperty("method", out var method))
            {
                if (method.ValueKind != JsonValueKind.String || root.TryGetProperty("id", out _))
                    return (AntigravitySessionState.Incompatible, default);
                continue;
            }
            if (!Integer(root, "id", id))
                return (AntigravitySessionState.Incompatible, default);
            if (Object(root, "error", out var error))
                return (Integer(error, "code", -32000) ? AntigravitySessionState.LoginRequired :
                    Integer(error, "code", -32601) ? AntigravitySessionState.Incompatible :
                    AntigravitySessionState.Unavailable, default);
            return Object(root, "result", out var result) ?
                (AntigravitySessionState.Connected, result.Clone()) :
                (AntigravitySessionState.Incompatible, default);
        }
        return (AntigravitySessionState.Incompatible, default);
    }

    internal static async Task<AntigravitySessionState> ConnectAsync(TextReader input, TextWriter output,
        string directory, CancellationToken token)
    {
        try
        {
            await output.WriteLineAsync(InitializeRequest.AsMemory(), token).ConfigureAwait(false);
            await output.FlushAsync(token).ConfigureAwait(false);
            var init = await ReplyAsync(input, 0, token).ConfigureAwait(false);
            if (init.State != AntigravitySessionState.Connected) return init.State;
            if (!Integer(init.Result, "protocolVersion", 1) ||
                !Object(init.Result, "agentInfo", out var agent) ||
                !(Text(agent, "title", "Antigravity ACP Server") ||
                  Text(agent, "name", "Antigravity ACP Server") ||
                  Text(agent, "name", "antigravity-acp-server")))
                return AntigravitySessionState.Incompatible;

            await output.WriteLineAsync(NewRequest(directory).AsMemory(), token).ConfigureAwait(false);
            await output.FlushAsync(token).ConfigureAwait(false);
            var session = await ReplyAsync(input, 1, token).ConfigureAwait(false);
            if (session.State != AntigravitySessionState.Connected) return session.State;
            // Confirm existence, not work or model state. Discard raw session identifier.
            if (!session.Result.TryGetProperty("sessionId", out var sid) || sid.ValueKind != JsonValueKind.String ||
                sid.GetString() is not { Length: > 0 and <= 1024 } value || string.IsNullOrWhiteSpace(value))
                return AntigravitySessionState.Incompatible;
            return AntigravitySessionState.Connected;
        }
        catch (JsonException) { return AntigravitySessionState.Incompatible; }
        catch (InvalidDataException) { return AntigravitySessionState.Incompatible; }
        catch (Exception ex) when(ex is IOException or OperationCanceledException or ObjectDisposedException)
        { return AntigravitySessionState.Unavailable; }
    }

    internal static async Task ObserveAsync(TextReader input, CancellationToken token)
    {
        // Do not expose any unsolicited output. Stop if the agent requests client capabilities.
        while (!token.IsCancellationRequested)
        {
            using var doc = JsonDocument.Parse(await ReadFrameAsync(input, token).ConfigureAwait(false));
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !Text(root, "jsonrpc", "2.0") ||
                !root.TryGetProperty("method", out var m) || m.ValueKind != JsonValueKind.String ||
                root.TryGetProperty("id", out _)) return;
        }
    }
}

internal sealed class AntigravityAcpConnection : IDisposable
{
    private readonly CancellationTokenSource lifetime = new();
    private Process? process;
    private volatile AntigravitySessionState state = AntigravitySessionState.Idle;
    private bool disposed;
    internal AntigravitySessionState State
    {
        get
        {
            if (state == AntigravitySessionState.Connected)
            {
                try { if (process?.HasExited != false) return AntigravitySessionState.Disconnected; }
                catch (InvalidOperationException) { return AntigravitySessionState.Disconnected; }
            }
            return state;
        }
    }

    internal static bool ValidExecutable(string executable) =>
        Path.IsPathFullyQualified(executable) && !executable.StartsWith("\\\\", StringComparison.Ordinal) &&
        Path.GetFileName(executable).Equals("agy.exe", StringComparison.OrdinalIgnoreCase) && File.Exists(executable);

    internal async Task OpenAsync(string executable, string directory)
    {
        if (state != AntigravitySessionState.Idle || disposed) return;
        if (!ValidExecutable(executable)) { state = AntigravitySessionState.MissingExecutable; return; }
        if (!Path.IsPathFullyQualified(directory) || !Directory.Exists(directory))
        { state = AntigravitySessionState.MissingWorkspace; return; }
        state = AntigravitySessionState.Connecting;
        try
        {
            var start = new ProcessStartInfo(executable) {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = directory,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = new UTF8Encoding(false, true)
            };
            start.ArgumentList.Add("acp");
            start.Environment["AGY_CLI_DISABLE_AUTO_UPDATE"] = "true";
            var child = Process.Start(start) ?? throw new IOException();
            process = child;
            // Discard diagnostics without reading or logging text.
            _ = DiscardAsync(child.StandardError.BaseStream, lifetime.Token);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            deadline.CancelAfter(TimeSpan.FromSeconds(12));
            var result = await AntigravityAcp.ConnectAsync(child.StandardOutput, child.StandardInput, directory, deadline.Token).ConfigureAwait(false);
            if (disposed) return;
            state = result;
            if (result == AntigravitySessionState.Connected)
                _ = ObserveChildAsync(child);
            else Stop();
        }
        catch (Exception ex) when(ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception or
            UnauthorizedAccessException or ArgumentException or DecoderFallbackException)
        { state = AntigravitySessionState.Unavailable; Stop(); }
    }
    private static async Task DiscardAsync(Stream stream, CancellationToken token)
    {
        try { await stream.CopyToAsync(Stream.Null, token).ConfigureAwait(false); }
        catch (Exception ex) when(ex is IOException or OperationCanceledException or ObjectDisposedException) { }
    }
    private async Task ObserveChildAsync(Process child)
    {
        try { await AntigravityAcp.ObserveAsync(child.StandardOutput, lifetime.Token).ConfigureAwait(false); }
        catch (Exception ex) when(ex is IOException or JsonException or OperationCanceledException or ObjectDisposedException or DecoderFallbackException) {}
        if (!disposed)
        {
            state = AntigravitySessionState.Disconnected;
            Stop();
        }
    }
    private void Stop()
    {
        var child = Interlocked.Exchange(ref process, null);
        if (child is null) return;
        try { if (!child.HasExited) child.Kill(entireProcessTree: true); }
        catch (Exception ex) when(ex is InvalidOperationException or System.ComponentModel.Win32Exception) {}
        child.Dispose();
    }
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        lifetime.Cancel();
        Stop();
        // Async observers may still be reading this token; no subprocess survives this panel.
        state = AntigravitySessionState.Disconnected;
    }
}
