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
        var clock = Stopwatch.StartNew();
        long last = 0;
        void Timing(string stage)
        {
            long elapsed = clock.ElapsedMilliseconds;
            Console.WriteLine($"INSTALLER_COMPLETION_TIMING stage={stage} elapsedMs={elapsed} durationMs={elapsed - last} utc={DateTime.UtcNow:O}");
            last = elapsed;
        }
        try
        {
            AppProfileGuard.EnsureDesktopProfile();
            if (!BridgeElevation.IsAdministrator || !BridgeInstallation.IsMachineExecutable(Environment.ProcessPath))
                throw new UnauthorizedAccessException("installer_machine_entry_required");
            // Hold the existing installation gate across the complete trusted
            // registration transaction, not only the inner Configure call.
            using var gate = BridgeUpgrade.LockInstallation();
            Timing("identity_and_gate_checked");
            var installed = BridgeInstallation.Read(BridgeInstallation.MachineExecutable, BridgeElevation.Owner)
                ?? throw new IOException("installer_payload_unverified");
            Timing("machine_inventory_verified");
            using var registration = StartupRegistration.BeginInstallerRegistration();
            string? previous = StartupRegistration.InstalledExecutable();
            Timing("registration_snapshot");
            bool sameMachine = BridgeInstallation.IsMachineExecutable(previous);
            // For the ordinary overwrite, "previous" now names the very same
            // protected files just verified above (not the backed-up old bytes).
            // The final Configure scan still checks every file/ACL/hash and
            // compares its identity to this initial scan before registration.
            var prior = sameMachine ? installed : previous is null ? null : BridgeInstallation.Read(previous, BridgeElevation.Owner)
                ?? throw new IOException("installer_previous_payload_unverified");
            Timing(sameMachine ? "same_machine_inventory_reused" : "previous_inventory_checked");
            int port = prior?.HttpPort ?? installed.HttpPort ?? BridgeFirewall.DefaultHttpPort;
            if (int.TryParse(Environment.GetEnvironmentVariable("AIBOT_HTTP_PORT"), out int configured) && configured is > 0 and <= 65535)
                port = configured;
            using var firewall = BridgeFirewall.Prepare(previous, BridgeInstallation.MachineExecutable, port);
            Timing("firewall_prepared");
            if (sameMachine)
            {
                if (!string.Equals(StartupRegistration.InstalledExecutable(), previous, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("installer_registration_changed");
                BridgeInstallation.Configure(previous, prior, expectedMachine: installed, timing: Timing);
            }
            else BridgeInstallation.Configure();
            Timing("configured_and_verified");
            if (start)
            {
                try { StartAndWait(Timing); }
                catch (Exception failure)
                {
                    // A subsequent firewall/task rollback exception must never hide the first failure.
                    Console.Error.WriteLine($"INSTALLER_TRAY_FAILED {failure.GetType().Name}: {failure.Message}");
                    throw;
                }
            }
            firewall.Commit();
            registration.Commit();
            Timing("registration_committed");
            Console.WriteLine("INSTALLER_COMPLETION_OK");
        }
        catch (Exception ex)
        {
            Timing("failed");
            Console.Error.WriteLine("INSTALLER_COMPLETION_FAILED " + ex.GetType().Name + ": " + ex.Message);
            Environment.ExitCode = ex is StartupExitException failure ? failure.ExitCode : 1;
        }
    }

    private sealed class StartupExitException(int code) : IOException("installer_tray_exited: " + code) {
        internal int ExitCode { get; } = code == 0 ? 1 : code;
    }

    private static void StartAndWait(Action<string> timing)
    {
        DateTime began = DateTime.UtcNow;
        StartupRegistration.StartInstalled(BridgeInstallation.MachineExecutable);
        timing("task_started");
        var timer = Stopwatch.StartNew();
        Process? child = null;
        bool readyEventObserved = false;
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
                        if (child is null)
                        {
                            child = process;
                            keep = true;
                            timing("tray_process_observed");
                        }
                        using var ready = EventWaitHandle.OpenExisting(ReadyName(process));
                        if (!readyEventObserved)
                        {
                            readyEventObserved = true;
                            timing("tray_ready_event_opened");
                        }
                        if (ready.WaitOne(0))
                        {
                            timing("tray_ready_observed");
                            // Catch an immediate failure after the first message-loop turn.
                            if (process.WaitForExit(2000)) throw new StartupExitException(process.ExitCode);
                            if (!ready.WaitOne(0)) throw new IOException("installer_tray_exit_pending");
                            timing("tray_survival_confirmed");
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
