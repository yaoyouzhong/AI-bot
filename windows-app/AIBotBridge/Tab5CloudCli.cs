using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Runtime.InteropServices;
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

    internal static async Task<byte[]> ReadAsync(string executable, Action<string?> observeOwner, CancellationToken token)
    {
        try
        {
            token.ThrowIfCancellationRequested();
            if (!Path.IsPathFullyQualified(executable) || new[] { "HOME", "CODEX_HOME" }.Any(name =>
                Environment.GetEnvironmentVariable(name) is { Length: > 0 } value && !Path.IsPathFullyQualified(value)))
                throw new IOException("Cloud CLI requires absolute paths");
            using var capture = new CaptureDirectory();
            var data = await ReadScopedAsync(() => ReadOwnerAsync(executable, capture, token),
                () => ReadListAsync(executable, capture, token), observeOwner);
            token.ThrowIfCancellationRequested();
            return data;
        }
        catch { observeOwner(null); throw; }
    }

    // No child inherits the bridge CWD. The exclusive directory is restricted
    // before launching anything; never inspect logs or remove other directories.
    private sealed class CaptureDirectory : IDisposable
    {
        internal string Path { get; }
        private bool active;
        internal CaptureDirectory()
        {
            var directory = OperatingSystem.IsWindows() ? CreateWindowsDirectory() : Directory.CreateTempSubdirectory("aibot-cloud-");
            Path = directory.FullName;
            try
            {
                if ((directory.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Invalid cloud capture directory");
                if (OperatingSystem.IsWindows())
                {
                    using var identity = WindowsIdentity.GetCurrent();
                    var sid = identity.User ?? throw new IOException("Cloud capture owner unavailable");
                    var acl = directory.GetAccessControl(AccessControlSections.Access);
                    if (!acl.AreAccessRulesProtected) throw new IOException("Cloud capture ACL unavailable");
                    var rules = acl.GetAccessRules(true, true, typeof(SecurityIdentifier));
                    if (rules.Count == 0) throw new IOException("Cloud capture ACL unavailable");
                    foreach (FileSystemAccessRule rule in rules)
                        if (rule.IsInherited || !rule.IdentityReference.Equals(sid))
                            throw new IOException("Cloud capture ACL unavailable");
                }
                else
                {
                    File.SetUnixFileMode(Path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                }
                // In Rust 0.174.0 append_error_log silently ignores open failures.
                // A directory at this exact relative filename prevents that append
                // without redirecting through symlinks or touching existing logs.
                Directory.CreateDirectory(System.IO.Path.Combine(Path, "error.log"));
            }
            catch { Directory.Delete(Path, recursive: true); throw; }
        }
        // Creation and DACL installation are one operation; no inherited-ACL
        // window in a nonstandard/shared TEMP. CREATE_DIRECTORY fails if it exists.
        [System.Runtime.Versioning.SupportedOSPlatform("windows")]
        private static DirectoryInfo CreateWindowsDirectory()
        {
            using var identity = WindowsIdentity.GetCurrent();
            var sid = identity.User ?? throw new IOException("Cloud capture owner unavailable");
            var acl = new DirectorySecurity();
            acl.SetOwner(sid);
            acl.SetAccessRuleProtection(true, false);
            acl.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None, AccessControlType.Allow));
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "aibot-cloud-" + Guid.NewGuid().ToString("N"));
            byte[] descriptor = acl.GetSecurityDescriptorBinaryForm();
            var pin = GCHandle.Alloc(descriptor, GCHandleType.Pinned);
            try
            {
                var attributes = new SecurityAttributes { Length = Marshal.SizeOf<SecurityAttributes>(),
                    Descriptor = pin.AddrOfPinnedObject(), InheritHandle = 0 };
                if (!CreateDirectoryW(path, ref attributes))
                    throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "Cloud capture directory unavailable");
                return new DirectoryInfo(path);
            }
            finally { pin.Free(); }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SecurityAttributes
        {
            internal int Length;
            internal IntPtr Descriptor;
            internal int InheritHandle;
        }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CreateDirectoryW(string path, ref SecurityAttributes attributes);

        internal Process Start(string executable, CancellationToken token, params string[] args)
        {
            token.ThrowIfCancellationRequested();
            if (active) throw new IOException("Previous cloud CLI still running");
            if (Path.Any(char.IsControl)) throw new IOException("Invalid cloud capture path");
            string quoted = "\"" + Path.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
            var start = new ProcessStartInfo(executable) { WorkingDirectory = Path, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
            // Public process-only overrides; keep normal HOME/CODEX_HOME and auth.
            foreach (string arg in new[] { "-c", "sqlite_home=" + quoted, "-c", "log_dir=" + quoted }.Concat(args))
                start.ArgumentList.Add(arg);
            var child = Process.Start(start) ?? throw new IOException("Cloud CLI unavailable");
            active = true;
            return child;
        }
        internal async Task StopAsync(Process child)
        {
            // Let the official stdio server close after EOF if possible; a
            // canceled or unresponsive process must still be terminated.
            try { child.StandardInput.Close(); } catch (Exception ex) when (ex is IOException or InvalidOperationException) { }
            if (!child.HasExited)
            {
                using var grace = new CancellationTokenSource(TimeSpan.FromMilliseconds(150));
                try { await child.WaitForExitAsync(grace.Token); } catch (OperationCanceledException) { }
            }
            if (!child.HasExited)
            {
                try { child.Kill(entireProcessTree: true); }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException or NotSupportedException)
                { if (!child.HasExited) throw new IOException("Cloud CLI did not stop"); }
            }
            // Cleanup must not reuse the canceled sampling deadline.
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await child.WaitForExitAsync(cleanup.Token);
            active = false;
        }
        public void Dispose()
        {
            // Never remove a working directory while a known child may still be
            // writing. Unexpected failures/crash may leave a restricted directory.
            if (active) throw new IOException("Cloud capture cleanup incomplete");
            Directory.Delete(Path, recursive: true);
        }
    }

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

    // Redirected Windows pipes can be backed by synchronous handles. Interrupt the
    // process on cancellation even if a pending read/write cannot observe the token.
    private static void Interrupt(Process child)
    {
        try { if (!child.HasExited) child.Kill(entireProcessTree: true); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException or NotSupportedException) { }
    }

    private static async Task<Owner?> ReadOwnerAsync(string path, CaptureDirectory capture, CancellationToken token)
    {
        using var child = capture.Start(path, token, "app-server", "--listen", "stdio://");
        using var watchdog = token.Register(() => Interrupt(child));
        using var drainCancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        Task drain = Task.CompletedTask;
        try
        {
            drain = child.StandardError.BaseStream.CopyToAsync(Stream.Null, drainCancellation.Token);
            var reader = new Lines(child.StandardOutput.BaseStream);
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
        finally
        {
            try { await capture.StopAsync(child); }
            finally
            {
                drainCancellation.Cancel();
                try { await drain; } catch (Exception ex) when (ex is IOException or OperationCanceledException) { }
            }
        }
    }

    private static async Task<byte[]> ReadListAsync(string path, CaptureDirectory capture, CancellationToken token)
    {
        using var child = capture.Start(path, token, "cloud", "list", "--json", "--limit", "20");
        using var watchdog = token.Register(() => Interrupt(child));
        using var drainCancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        Task drain = Task.CompletedTask;
        try
        {
            child.StandardInput.Close();
            drain = child.StandardError.BaseStream.CopyToAsync(Stream.Null, drainCancellation.Token);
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
        finally
        {
            try { await capture.StopAsync(child); }
            finally
            {
                drainCancellation.Cancel();
                try { await drain; } catch (Exception ex) when (ex is IOException or OperationCanceledException) { }
            }
        }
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
