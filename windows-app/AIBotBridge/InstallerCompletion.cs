using System.Diagnostics;
using System.Runtime.InteropServices;

namespace AIBotBridge;

// Setup invokes this synchronously. Task submission alone is not evidence that
// the installed tray initialized or that the protected payload passed its guard.
internal static class InstallerCompletion
{
    internal static string ReadyName(Process process) => @"Local\AIBotBridge.Ready." + process.Id + "." + process.StartTime.ToUniversalTime().Ticks;

    internal static void Run(bool start)
    {
        try
        {
            AppProfileGuard.EnsureDesktopProfile();
            if (!BridgeElevation.IsAdministrator || !BridgeInstallation.IsMachineExecutable(Environment.ProcessPath))
                throw new UnauthorizedAccessException("installer_machine_entry_required");
            var installed = BridgeInstallation.Read(BridgeInstallation.MachineExecutable, BridgeElevation.Owner)
                ?? throw new IOException("installer_payload_unverified");
            using var registration = StartupRegistration.BeginInstallerRegistration();
            string? previous = StartupRegistration.InstalledExecutable();
            var prior = previous is null ? null : BridgeInstallation.Read(previous, BridgeElevation.Owner)
                ?? throw new IOException("installer_previous_payload_unverified");
            int port = prior?.HttpPort ?? installed.HttpPort ?? BridgeFirewall.DefaultHttpPort;
            if (int.TryParse(Environment.GetEnvironmentVariable("AIBOT_HTTP_PORT"), out int configured) && configured is > 0 and <= 65535)
                port = configured;
            using var firewall = BridgeFirewall.Prepare(previous, BridgeInstallation.MachineExecutable, port);
            BridgeInstallation.Configure();
            if (start) StartAndWait();
            firewall.Commit();
            registration.Commit();
            Console.WriteLine("INSTALLER_COMPLETION_OK");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("INSTALLER_COMPLETION_FAILED " + ex.GetType().Name + ": " + ex.Message);
            Environment.ExitCode = ex is StartupExitException failure ? failure.ExitCode : 1;
        }
    }

    private sealed class StartupExitException(int code) : IOException("installer_tray_exited: " + code) {
        internal int ExitCode { get; } = code == 0 ? 1 : code;
    }

    private static void StartAndWait()
    {
        DateTime began = DateTime.UtcNow;
        StartupRegistration.StartInstalled(BridgeInstallation.MachineExecutable);
        var timer = Stopwatch.StartNew();
        Process? child = null;
        try
        {
            while (timer.Elapsed < TimeSpan.FromSeconds(45))
            {
                foreach (var process in Process.GetProcessesByName("AIBotBridge"))
                {
                    bool keep = false;
                    try
                    {
                        if (process.Id == Environment.ProcessId || process.StartTime.ToUniversalTime() < began.AddSeconds(-1) ||
                            !BridgeInstallation.IsMachineExecutable(process.MainModule?.FileName) || BridgeElevation.ProcessSid(process) != BridgeElevation.Owner)
                            continue;
                        if (child is null) { child = process; keep = true; }
                        using var ready = EventWaitHandle.OpenExisting(ReadyName(process));
                        if (ready.WaitOne(0))
                        {
                            // Catch an immediate failure after the first message-loop turn.
                            if (process.WaitForExit(2000)) throw new StartupExitException(process.ExitCode);
                            if (!ready.WaitOne(0)) throw new IOException("installer_tray_exit_pending");
                            return;
                        }
                    }
                    catch (WaitHandleCannotBeOpenedException) { }
                    catch (InvalidOperationException) { }
                    finally { if (!keep) process.Dispose(); }
                }
                if (child?.HasExited == true) throw new StartupExitException(child.ExitCode);
                Thread.Sleep(100);
            }
            throw new TimeoutException("installer_tray_not_ready");
        }
        catch
        {
            if (child is not null && !child.HasExited)
            {
                BridgeLifetime.RequestExit();
                if (!child.WaitForExit(45000)) throw new IOException("installer_tray_exit_pending; recovery snapshot retained");
            }
            throw;
        }
        finally { child?.Dispose(); }
    }
}
