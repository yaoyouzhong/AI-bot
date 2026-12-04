using System.Diagnostics;
using System.Text.Json;

namespace AIBotBridge;

// Public experimental CLI only. Account identity is in-memory metadata, never a credential
// or a wire field. Older/unavailable CLIs fail closed without affecting local sessions.
internal static class Tab5CloudCli
{
    private const int MaximumBytes = 256 * 1024;
    internal sealed record Owner(string User, string Workspace);

    internal static Owner? ParseOwner(JsonElement result)
    {
        static string? Field(JsonElement root, string key) =>
            root.ValueKind == JsonValueKind.Object && root.TryGetProperty(key, out var v) &&
            v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 and <= 512 } s &&
            !string.IsNullOrWhiteSpace(s) ? s : null;
        if (result.ValueKind != JsonValueKind.Object ||
            !result.TryGetProperty("account", out var account) || Field(account, "type") != "chatgpt" ||
            !result.TryGetProperty("workspaceRouting", out var routing) ||
            Field(result, "userId") is not string user || Field(routing, "chatgptAccountId") is not string workspace)
            return null;
        return new Owner(user, workspace);
    }

    internal static Task<byte[]> ReadAsync(string executable, Action<string?> observeOwner, CancellationToken token) =>
        ReadScopedAsync(() => ReadOwnerAsync(executable, token), () => ReadListAsync(executable, token), observeOwner);

    internal static async Task<byte[]> ReadScopedAsync(Func<Task<Owner?>> readOwner, Func<Task<byte[]>> readList, Action<string?> observeOwner)
    {
        try
        {
            var before = await readOwner() ?? throw new IOException("Cloud account unavailable");
            // Length prefix avoids concatenation collisions; no identity leaves the monitor.
            observeOwner(before.User.Length + ":" + before.User + before.Workspace);
            var list = await readList();
            var after = await readOwner();
            if (before != after) throw new IOException("Cloud account changed");
            return list;
        }
        catch { observeOwner(null); throw; }
    }

    private static Process Start(string path, params string[] args)
    {
        var start = new ProcessStartInfo(path) { UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string arg in args) start.ArgumentList.Add(arg);
        return Process.Start(start) ?? throw new IOException("Cloud CLI unavailable");
    }

    private static void Stop(Process child)
    {
        try { if (!child.HasExited) child.Kill(entireProcessTree: true); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }

    private static async Task<Owner?> ReadOwnerAsync(string path, CancellationToken token)
    {
        using var child = Start(path, "app-server", "--listen", "stdio://");
        var drain = child.StandardError.BaseStream.CopyToAsync(Stream.Null, token);
        var reader = new Lines(child.StandardOutput.BaseStream);
        try
        {
            async Task Send(object value)
            {
                await child.StandardInput.WriteLineAsync(JsonSerializer.Serialize(value).AsMemory(), token);
                await child.StandardInput.FlushAsync(token);
            }
            async Task<JsonElement> Call(int id, string method, object parameters)
            {
                await Send(new { id, method, @params = parameters });
                for (int n = 0; n < 64; n++)
                {
                    using var doc = JsonDocument.Parse(await reader.Read(token), new JsonDocumentOptions { MaxDepth = 16 });
                    var root = doc.RootElement;
                    if (root.ValueKind != JsonValueKind.Object) throw new IOException("Invalid account response");
                    if (root.TryGetProperty("method", out _))
                    {
                        if (root.TryGetProperty("id", out _)) throw new IOException("Unexpected server request");
                        continue;
                    }
                    if (root.TryGetProperty("id", out var rid) && rid.ValueKind == JsonValueKind.Number && rid.TryGetInt32(out int number) && number == id)
                    {
                        if (!root.TryGetProperty("result", out var result) || root.TryGetProperty("error", out _))
                            throw new IOException("Cloud account unavailable");
                        return result.Clone();
                    }
                }
                throw new IOException("Cloud account unavailable");
            }
            await Call(1, "initialize", new { clientInfo = new { name = "aibot_cloud_metadata", version = "1" },
                capabilities = new { experimentalApi = true } });
            await Send(new { method = "initialized" });
            return ParseOwner(await Call(2, "account/read", new { refreshToken = false }));
        }
        finally { Stop(child); try { await drain; } catch (Exception ex) when (ex is IOException or OperationCanceledException) { } }
    }

    private static async Task<byte[]> ReadListAsync(string path, CancellationToken token)
    {
        using var child = Start(path, "cloud", "list", "--json", "--limit", "20");
        child.StandardInput.Close();
        var drain = child.StandardError.BaseStream.CopyToAsync(Stream.Null, token);
        try
        {
            using var output = new MemoryStream();
            byte[] buffer = new byte[8192];
            while (true)
            {
                int count = await child.StandardOutput.BaseStream.ReadAsync(buffer, token);
                if (count == 0) break;
                if (output.Length + count > MaximumBytes) throw new IOException("Cloud list too large");
                output.Write(buffer, 0, count);
            }
            await child.WaitForExitAsync(token);
            if (child.ExitCode != 0) throw new IOException("Cloud CLI unavailable");
            return output.ToArray();
        }
        finally { Stop(child); try { await drain; } catch (Exception ex) when (ex is IOException or OperationCanceledException) { } }
    }

    private sealed class Lines(Stream stream)
    {
        private readonly List<byte> buffer = [];
        internal async Task<byte[]> Read(CancellationToken token)
        {
            byte[] chunk = new byte[4096];
            for (int reads = 0; reads < 256; reads++)
            {
                int end = buffer.IndexOf(10);
                if (end >= 0) { byte[] line = buffer.Take(end).ToArray(); buffer.RemoveRange(0, end + 1); return line; }
                int count = await stream.ReadAsync(chunk, token);
                if (count == 0 || buffer.Count + count > 64 * 1024) throw new IOException("Invalid account response");
                buffer.AddRange(chunk.AsSpan(0, count).ToArray());
            }
            throw new IOException("Invalid account response");
        }
    }
}
