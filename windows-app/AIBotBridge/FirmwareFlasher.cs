using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;

namespace AIBotBridge;

// Uses Espressif's unmodified executable in a pinned archive subset; no Python is needed.
internal sealed class FirmwareFlasher
{
    internal const string ToolVersion = "4.9.1";
    internal const string ToolUrl = "https://github.com/espressif/esptool/releases/download/v4.9.1/esptool-v4.9.1-windows-amd64.zip";
    internal const string ToolHash = "1ae3e2fae3d23719956a9f0cd649dccd7e9bf524e073f613e1d7a189b509c25e";
    internal static string CacheDirectory => Path.Combine(AppPaths.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AI-bot", "flash-tools");
    internal static string BackupDirectory => Path.Combine(AppPaths.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AI-bot", "device-backups");
    internal delegate Task<string> Runner(string[] arguments, CancellationToken cancellation);
    internal delegate Task<string> ToolRunner(string executable, string[] arguments, CancellationToken cancellation);
    private readonly Runner _run;
    private readonly Action<string> _stage;
    private readonly Action<FirmwareStage>? _present;
    private readonly string? _diagnosticPath;
    private void Report(string code,string diagnostic,params object?[] arguments) { _stage(diagnostic); _present?.Invoke(new(code,arguments)); }

    internal FirmwareFlasher(Runner run, Action<string> stage, Action<FirmwareStage>? present = null, string? diagnosticPath = null) { _run = run; _stage = stage; _present = present; _diagnosticPath = diagnosticPath; }

    internal sealed record ToolInstall(string Executable, string Directory) : IDisposable
    {
        public void Dispose() => CleanupTemporaryDirectory(Directory, "run-");
    }

    internal static void CleanupTemporaryDirectory(string directory, string prefix)
    {
        var full = Path.GetFullPath(directory);
        var root = Path.GetFullPath(CacheDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase) ||
            !Path.GetFileName(full).StartsWith(prefix, StringComparison.Ordinal))
            throw new IOException("临时目录超出清理范围。");
        if (Directory.Exists(full)) Directory.Delete(full, true);
    }

    internal static async Task<ToolInstall> PrepareToolAsync(Action<string> report, CancellationToken cancellation, Action<FirmwareStage>? present = null)
    {
        Directory.CreateDirectory(CacheDirectory);
        var archive = Path.Combine(AppContext.BaseDirectory, "flash-tools", "esptool-" + ToolVersion + ".zip");
        report("正在准备…"); present?.Invoke(new("prepare"));
        if (!File.Exists(archive)) throw new IOException("安装文件不完整，请重新安装完整版刷机工具。");
        if (!await Task.Run(() => MatchesHash(archive, ToolHash), cancellation))
            throw new IOException("安装文件校验失败，请重新安装完整版刷机工具。");
        // Fresh extraction from the verified archive also prevents reuse of a modified executable.
        var stage = Path.Combine(CacheDirectory, "run-" + Guid.NewGuid().ToString("N"));
        try
        {
            await Task.Run(() => ZipFile.ExtractToDirectory(archive, stage), cancellation);
            return new ToolInstall(Directory.GetFiles(stage, "esptool.exe", SearchOption.AllDirectories).Single(), stage);
        }
        catch { CleanupTemporaryDirectory(stage, "run-"); throw; }
    }

    internal static bool MatchesHash(string path, string expected)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).Equals(expected, StringComparison.OrdinalIgnoreCase);
    }

    internal static string PrepareFirmware(string selected, string workDirectory)
    {
        Directory.CreateDirectory(workDirectory);
        var target = Path.Combine(workDirectory, "firmware.bin");
        if (Path.GetExtension(selected).Equals(".zip", StringComparison.OrdinalIgnoreCase))
        {
            using var zip = ZipFile.OpenRead(selected);
            var entry = zip.GetEntry("firmware.bin") ?? throw new IOException("请选择 AI-bot 固件材料包，里面应有顶层 firmware.bin。");
            if (entry.Length is < 1024 or > 4 * 1024 * 1024) throw new IOException("固件大小异常。");
            entry.ExtractToFile(target);
        }
        else File.Copy(selected, target);
        using var input = File.OpenRead(target);
        if (input.Length is < 1024 or > 4 * 1024 * 1024 || input.ReadByte() != 0xE9)
            throw new IOException("不是有效的 ESP8266 固件文件。请选择本项目的固件包或 firmware.bin。");
        return target;
    }

    internal static async Task<(string? Backup, bool BridgeResumed)> RunUsbAsync(FlashUsbDevice device, string? package, bool bridgeRunning,
        bool requireCurrentFirmware, Action<string> stage, ToolRunner run, Action writing, Action<string> log,
        CancellationToken token, Action<FirmwareStage>? present = null, bool backupBefore = true, string? backupDirectory = null)
    {
        bool backupOnly = package is null;
        var selectedBackupDirectory = backupOnly || backupBefore ? NormalizeLocalBackupDirectory(backupDirectory ?? BackupDirectory) : BackupDirectory;
        using var bridge = new Mutex(false, @"Local\AIBotBridge.Instance." + WindowsIdentity.GetCurrent().User!.Value);
        FlashUsbLease? lease = null;
        bool ownsBridge = false, touchedDevice = false, writeStarted = false, succeeded = false;
        var work = Path.Combine(CacheDirectory, "firmware-" + Guid.NewGuid().ToString("N"));
        try {
            string firmware = backupOnly ? "" : PrepareFirmware(package!, work);
            using var tool = await PrepareToolAsync(stage, token, present);
            // The modal runs on the resident bridge's mutex-owning thread.
            if (!bridgeRunning) {
                try { ownsBridge = bridge.WaitOne(0); }
                catch (AbandonedMutexException) { ownsBridge = true; }
            }
            if (!ownsBridge) {
                stage("正在连接设备…"); present?.Invoke(new("connect"));
                lease = await FlashUsbLease.AcquireAsync(token);
            }
            var flasher = new FirmwareFlasher(async (args, cancellation) => {
                FlashDeviceSelection.RequireSame(device, await Task.Run(FlashDeviceDiscovery.Read, cancellation));
                if (args.Contains("--port")) touchedDevice = true;
                return await run(tool.Executable, args, cancellation);
            }, stage, present);
            string? backup = await flasher.ExecuteAsync(device.Port, firmware, selectedBackupDirectory, backupOnly,
                () => { writeStarted = true; writing(); }, token, requireCurrentFirmware, backupBefore);
            if (!backupOnly && !BridgeSettings.Load().SaveEditable(new Dictionary<string, string> {
                ["display_mode"] = "auto", ["display_cycle_enabled"] = "1"
            }, out var error)) throw new IOException("固件已写入并校验，但恢复自动轮播失败：" + error);
            succeeded = true;
            return (backup, lease is not null);
        } finally {
            if (touchedDevice && !writeStarted && !succeeded) {
                // A cancelled read may skip esptool's normal RTS reset.
                try {
                    await Task.Run(() => {
                        FlashDeviceSelection.RequireSame(device, FlashDeviceDiscovery.Read());
                        using var serial = new System.IO.Ports.SerialPort(device.Port, 460800) { DtrEnable = false, RtsEnable = false };
                        serial.Open(); serial.RtsEnable = true; Thread.Sleep(100); serial.RtsEnable = false;
                    });
                    log("已复位小屏，正在恢复连接。");
                } catch (Exception ex) { log("自动复位未完成，请拔下 USB 后重新插入：" + ex.Message); }
            }
            if (ownsBridge) bridge.ReleaseMutex();
            try {
                await FinishEspUsbRecoveryAsync(lease is null ? null : () => lease.ReleaseAsync(succeeded && !backupOnly), succeeded, backupOnly, log);
            } finally {
                lease?.Dispose();
                try { CleanupTemporaryDirectory(work, "firmware-"); }
                catch (IOException ex) { log("临时文件清理未完成：" + ex.Message); }
            }
        }
    }

    // A lost USB/automatic-cycle acknowledgement cannot undo a firmware
    // write that has already passed verification. The caller still observes
    // the actual new handshake (or reports connection unconfirmed). Every
    // other release failure preserves the existing exception boundary.
    internal static async Task FinishEspUsbRecoveryAsync(Func<Task>? release, bool succeeded, bool backupOnly, Action<string> log)
    {
        if (release is null) return;
        try { await release(); }
        catch (Exception ex)
        {
            if (!succeeded || backupOnly) throw new IOException("USB 恢复未确认，请检查桥接中的设备连接。", ex);
            // Fixed warning contains no raw pipe/device/setting details.
            try { log("固件写入校验已通过，但 USB 恢复和自动轮播恢复尚未确认。"); } catch { }
        }
    }

    internal async Task<string?> ExecuteAsync(string port, string firmware, string backupDirectory,
        bool backupOnly, Action writing, CancellationToken cancellation, bool requireCurrentFirmware = false, bool backupBefore = true)
    {
        if (!Regex.IsMatch(port, @"^COM[1-9][0-9]*$", RegexOptions.IgnoreCase)) throw new IOException("请选择有效的 COM 端口。");
        if (backupOnly || backupBefore) backupDirectory = NormalizeLocalBackupDirectory(backupDirectory);
        string[] rates = ["460800", "230400", "115200"];
        int rateIndex = 0;
        string[] Command(params string[] args) => ["--chip", "esp8266", "--port", port, "--baud", rates[rateIndex], .. args];
        void Retry(FirmwareStage presentation, string stage)
        {
            ++rateIndex;
            _stage("正在以 " + rates[rateIndex] + " bps 重试，" + stage);
            _present?.Invoke(new("retry_rate", rates[rateIndex], presentation));
        }
        async Task<string> ReadWithFallback(string stage, FirmwareStage presentation, params string[] args)
        {
            _stage(stage); _present?.Invoke(presentation);
            while (true)
            {
                cancellation.ThrowIfCancellationRequested();
                try { return await _run(Command(args), cancellation); }
                catch (EspToolFailure ex) when (ex.CanRetryRead && rateIndex + 1 < rates.Length && !cancellation.IsCancellationRequested)
                {
                    // Only positively recognized transport failures from a
                    // read-only operation, never generic IO or identity errors.
                    Retry(presentation, stage);
                }
            }
        }
        if (!backupOnly)
        {
            Report("firmware","正在检查固件…");
            await _run(["--chip", "esp8266", "image_info", firmware], cancellation);
        }
        var info = await ReadWithFallback("正在检查设备…", new("device"), "flash_id");
        var capacity = ParseFlashSize(info);
        if (!backupOnly && new FileInfo(firmware).Length > capacity) throw new IOException("固件超过设备存储容量，已停止。");
        string? backup = null;
        if (backupOnly || backupBefore)
        {
            string stage = $"正在备份（{capacity / 1048576.0:0.#} MB），请保持连接…";
            FirmwareStage presentation = new("backup_size", (capacity / 1048576.0).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture));
            _stage(stage); _present?.Invoke(presentation);
            while (true)
            {
                cancellation.ThrowIfCancellationRequested();
                try
                {
                    backup = await BackupAttemptAsync(port, backupDirectory, capacity,
                        target => _run(Command("read_flash", "0", capacity.ToString(System.Globalization.CultureInfo.InvariantCulture), target), cancellation),
                        cancellation);
                    break;
                }
                catch (EspToolFailure ex) when (ex.CanRetryRead && rateIndex + 1 < rates.Length && !cancellation.IsCancellationRequested)
                {
                    // The previous attempt has already removed its staging
                    // file; the next read starts at offset zero into a new one.
                    Retry(presentation, stage);
                }
            }
        }
        if (backupOnly) return backup ?? throw new IOException("备份未完成。");
        cancellation.ThrowIfCancellationRequested();
        if (requireCurrentFirmware)
        {
            Report("current","正在确认与设备当前固件一致…");
            await _run(Command("verify_flash", "0x0", firmware), cancellation);
        }
        cancellation.ThrowIfCancellationRequested();
        writing();
        Report("write","正在刷机，请勿拔线…");
        await _run(Command("write_flash", "0x0", firmware), CancellationToken.None);
        Report("verify","即将完成，请保持连接…");
        await _run(Command("verify_flash", "0x0", firmware), CancellationToken.None);
        return backup;
    }

    // The application only accepts a local destination. Preserve the default for
    // unchanged callers and never redirect an unavailable chosen folder.
    internal static string NormalizeLocalBackupDirectory(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Path.IsPathFullyQualified(directory))
            throw new IOException("请选择有效的本地备份目录。");
        string full = Path.GetFullPath(directory);
        if (OperatingSystem.IsWindows())
        {
            string root = Path.GetPathRoot(full) ?? "";
            if (root.Length != 3 || root[1] != ':' ||
                new DriveInfo(root).DriveType is not (DriveType.Fixed or DriveType.Removable or DriveType.Ram))
                throw new IOException("请选择本地磁盘上的备份目录。");
            // Do not follow a network junction or other redirected path.
            for (DirectoryInfo? parent = new(full); parent is not null; parent = parent.Parent)
                if (parent.Exists && parent.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    throw new IOException("备份目录不得经过重定向或链接。");
        }
        return full;
    }

    private async Task<string> BackupAttemptAsync(string port, string backupDirectory, long capacity,
        Func<string, Task<string>> read, CancellationToken cancellation)
    {
        string stageDirectory;
        try
        {
            Directory.CreateDirectory(backupDirectory);
            backupDirectory = NormalizeLocalBackupDirectory(backupDirectory);
            // Create only a new private work directory under the chosen local
            // destination. Never reuse a target from a failed read.
            stageDirectory = Path.Combine(backupDirectory, ".aibot-esp-" + Guid.NewGuid().ToString("N") + ".partial");
            if (Directory.Exists(stageDirectory) || File.Exists(stageDirectory)) throw new IOException("备份临时目录冲突。");
            Directory.CreateDirectory(stageDirectory);
        }
        catch
        {
            EspFlashDiagnostics.BackupFailure(EspFlashDiagnostics.Stage.backup_prepare, EspFlashDiagnostics.Category.backup_io, _diagnosticPath);
            throw;
        }
        string partial = Path.Combine(stageDirectory, "firmware.partial");
        string partialHash = partial + ".sha256";
        var backup = Path.Combine(backupDirectory, $"backup-{port}-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.bin");
        bool movedHash = false;
        try
        {
            // A successful directory creation alone is not proof the volume
            // is writable. Probe this exact fresh staging file, before reading.
            try
            {
                cancellation.ThrowIfCancellationRequested();
                using (new FileStream(partial, FileMode.CreateNew, FileAccess.Write)) { }
            }
            catch (OperationCanceledException)
            {
                EspFlashDiagnostics.BackupFailure(EspFlashDiagnostics.Stage.backup_prepare, EspFlashDiagnostics.Category.cancelled, _diagnosticPath);
                throw;
            }
            catch
            {
                EspFlashDiagnostics.BackupFailure(EspFlashDiagnostics.Stage.backup_prepare, EspFlashDiagnostics.Category.backup_io, _diagnosticPath);
                throw;
            }
            // Pinned esptool 4.9.1's read_flash validates the returned device
            // digest and expected length before returning and writing the file.
            await read(partial);
            var category = EspFlashDiagnostics.Category.backup_io;
            try
            {
                cancellation.ThrowIfCancellationRequested();
                if (!File.Exists(partial) || new FileInfo(partial).Length != capacity ||
                    File.GetAttributes(partial).HasFlag(FileAttributes.ReparsePoint))
                {
                    category = EspFlashDiagnostics.Category.incomplete_backup;
                    throw new IOException("备份不完整，已停止，未写入新固件。请重试备份。");
                }
                string digest;
                using (var input = File.OpenRead(partial))
                    digest = Convert.ToHexString(SHA256.HashData(input)).ToLowerInvariant();
                cancellation.ThrowIfCancellationRequested();
                // Do not overwrite any previously published backup or checksum.
                using (var hash = new FileStream(partialHash, FileMode.CreateNew, FileAccess.Write))
                using (var writer = new StreamWriter(hash, new UTF8Encoding(false)))
                    await writer.WriteAsync((digest + "  " + Path.GetFileName(backup) + "\n").AsMemory(), cancellation);
                cancellation.ThrowIfCancellationRequested();
                // Publish the sidecar then the BIN, so the BIN is never visible
                // as a completed backup without a checksum. Roll back only the
                // exact sidecar this attempt created if the final move fails.
                File.Move(partialHash, backup + ".sha256");
                movedHash = true;
                File.Move(partial, backup);
                movedHash = false;
            }
            catch (OperationCanceledException)
            {
                EspFlashDiagnostics.BackupFailure(EspFlashDiagnostics.Stage.backup_validate, EspFlashDiagnostics.Category.cancelled, _diagnosticPath);
                throw;
            }
            catch
            {
                EspFlashDiagnostics.BackupFailure(EspFlashDiagnostics.Stage.backup_validate, category, _diagnosticPath);
                throw;
            }
            return backup;
        }
        finally
        {
            // Scope deletion to this attempt only. No recursive cleanup or
            // deletion of old backups. If cleanup fails, no subsequent write
            // or fallback is permitted.
            try
            {
                if (movedHash) File.Delete(backup + ".sha256");
                foreach (var path in new[] { partial, partialHash })
                {
                    if (File.Exists(path)) File.Delete(path);
                    else if (Directory.Exists(path)) Directory.Delete(path, false);
                }
                Directory.Delete(stageDirectory, false);
            }
            catch
            {
                EspFlashDiagnostics.BackupFailure(EspFlashDiagnostics.Stage.backup_validate, EspFlashDiagnostics.Category.backup_io, _diagnosticPath);
                throw new IOException("备份临时文件清理失败，已停止。请检查备份目录。");
            }
        }
    }

    internal static long ParseFlashSize(string output)
    {
        var match = Regex.Match(output, @"Detected flash size:\s*(\d+)\s*(KB|MB)", RegexOptions.IgnoreCase);
        if (!match.Success) throw new IOException("未能确认 Flash 容量，已停止；请检查设备连接和型号。");
        var size = long.Parse(match.Groups[1].Value) * (match.Groups[2].Value.Equals("MB", StringComparison.OrdinalIgnoreCase) ? 1024 * 1024 : 1024);
        if (size is < 256 * 1024 or > 16 * 1024 * 1024) throw new IOException("不支持的 Flash 容量。");
        return size;
    }

    internal static async Task<string> RunProcessAsync(string executable, string[] arguments, Action<string> log, CancellationToken cancellation, TimeSpan? readIdleTimeout = null, string? diagnosticPath = null)
    {
        var diagnostic = EspFlashDiagnostics.ForCommand(arguments);
        // Preserve the existing process/idle timeout windows; this change is
        // only about which positively observed failures may retry at a lower rate.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        var idleLimit = arguments.Contains("read_flash") ? readIdleTimeout ?? TimeSpan.FromSeconds(30) : readIdleTimeout;
        timeout.CancelAfter(idleLimit ?? TimeSpan.FromMinutes(15));
        using var process = new Process { StartInfo = new ProcessStartInfo(executable) {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        }};
        foreach (var arg in arguments) process.StartInfo.ArgumentList.Add(arg);
        var result = new StringBuilder();
        var sync = new object();
        void Line(string line) {
            if (idleLimit is { } idle) timeout.CancelAfter(idle);
            lock (sync) { if (result.Length > 2_000_000) result.Clear(); result.AppendLine(line); }
            diagnostic?.Observe(line);
            log(line);
        }
        int? ExitCodeIfAvailable()
        {
            try { return process.HasExited ? process.ExitCode : null; }
            catch { return null; }
        }
        try { process.Start(); }
        catch
        {
            diagnostic?.Failure(EspFlashDiagnostics.Category.process_start, null, diagnosticPath);
            throw;
        }
        // esptool read_flash flushes progress followed by backspaces, not newlines.
        // Read chunks so progress reaches the UI before the full backup completes.
        var stdout = ReadOutputAsync(process.StandardOutput, Line);
        var stderr = ReadOutputAsync(process.StandardError, Line);
        try { await process.WaitForExitAsync(timeout.Token); await Task.WhenAll(stdout, stderr); cancellation.ThrowIfCancellationRequested(); }
        catch (OperationCanceledException)
        {
            var category = cancellation.IsCancellationRequested ? EspFlashDiagnostics.Category.cancelled :
                idleLimit is not null ? EspFlashDiagnostics.Category.idle_timeout : EspFlashDiagnostics.Category.timeout;
            try
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync();
                await Task.WhenAll(stdout, stderr);
            }
            finally
            {
                if (diagnostic is not null)
                    diagnostic.Failure(category, ExitCodeIfAvailable(), diagnosticPath);
            }
            if (!cancellation.IsCancellationRequested)
            {
                var reason = diagnostic?.FailureReason(category, ExitCodeIfAvailable()) ?? EspFlashDiagnostics.Reason.unknown;
                string message = category == EspFlashDiagnostics.Category.idle_timeout
                    ? "备份读取长时间没有新进度，已停止本次读取，未写入固件。"
                    : "操作超时。请检查连接；如已开始写入，请重新刷写，不要全片擦除。";
                if (diagnostic?.IsReadOnly == true) throw new EspToolFailure(reason, true, message);
                throw new IOException(message);
            }
            throw;
        }
        catch
        {
            if (diagnostic is not null) diagnostic.Failure(EspFlashDiagnostics.Category.process_io, ExitCodeIfAvailable(), diagnosticPath);
            throw;
        }
        if (process.ExitCode != 0)
        {
            diagnostic?.Failure(EspFlashDiagnostics.Category.nonzero_exit, process.ExitCode, diagnosticPath);
            var reason = diagnostic?.FailureReason(EspFlashDiagnostics.Category.nonzero_exit, process.ExitCode) ?? EspFlashDiagnostics.Reason.unknown;
            const string message = "刷机工具执行失败。请查看下方详细记录；检查数据线、端口占用与设备型号后重试。";
            if (diagnostic?.IsReadOnly == true) throw new EspToolFailure(reason, true, message);
            throw new IOException(message);
        }
        return result.ToString();
    }

    private static async Task ReadOutputAsync(StreamReader reader, Action<string> line)
    {
        var parser = new FlashOutputParser(line);
        var buffer = new char[4096];
        int count;
        while ((count = await reader.ReadAsync(buffer.AsMemory())) > 0)
            parser.Feed(buffer.AsSpan(0, count));
        parser.Finish();
    }
}

// Only this typed failure, emitted by the pinned tool result classifier,
// may enable a single next lower read speed. Ordinary IO errors fail closed.
internal sealed class EspToolFailure(EspFlashDiagnostics.Reason reason, bool readOnly, string message) : IOException(message)
{
    internal EspFlashDiagnostics.Reason Reason => reason;
    internal bool CanRetryRead => readOnly && EspFlashDiagnostics.Recoverable(reason);
}

internal sealed class FlashOutputParser(Action<string> line)
{
    private readonly StringBuilder _pending = new();
    internal void Feed(ReadOnlySpan<char> text)
    {
        foreach (var value in text)
        {
            if (value is '\b' or '\r' or '\n') Finish();
            else { _pending.Append(value); if (_pending.Length >= 8192) Finish(); }
        }
    }
    internal void Finish()
    {
        if (_pending.Length == 0) return;
        line(_pending.ToString()); _pending.Clear();
    }
}
