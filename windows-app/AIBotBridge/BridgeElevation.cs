using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace AIBotBridge;

// Registration uses the protected installation. No separate privileged broker.
internal static class BridgeElevation
{
    internal static string Owner=>WindowsIdentity.GetCurrent().User?.Value??throw new IOException("bridge_owner_unavailable");
    internal static bool IsAdministrator {get{using var user=WindowsIdentity.GetCurrent();return new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator);}}
    internal static string? ProcessSid(Process process){
        if(!OpenProcessToken(process.Handle,8,out var token))throw new Win32Exception(Marshal.GetLastWin32Error());
        using(token)using(var identity=new WindowsIdentity(token.DangerousGetHandle()))return identity.User?.Value;
    }
    internal static bool MayInstallOnLaunch(string? sourceVersion,string? installedVersion)=>
        Version.TryParse(sourceVersion,out var source)&&Version.TryParse(installedVersion,out var installed)&&source>installed;

    internal static bool EnsureTray(){
        AppProfileGuard.EnsureDesktopProfile();
        string[] arguments=Environment.GetCommandLineArgs().Skip(1).ToArray();
        if(arguments.Length>=2&&arguments[0]=="--elevated-tray")arguments=arguments.Skip(2).ToArray();
        string current=Environment.ProcessPath??throw new IOException("bridge_executable_unavailable");
        string? installed=StartupRegistration.InstalledExecutable();
        bool administrator=IsAdministrator;
        bool currentIsInstalled=string.Equals(current,installed,StringComparison.OrdinalIgnoreCase);
#if AIBOT_USER_TRAY_TRIAL
        // Never let an unrecognized or legacy registration fall through to
        // the elevated tray path after a trial installation or failed migration.
        if(!AcceptOrdinaryRegistration(BridgeInstallation.IsMachineExecutable(current),currentIsInstalled,
            currentIsInstalled&&StartupRegistration.IsOrdinaryTask(current)))
            throw new UnauthorizedAccessException("ordinary_registration_required");
        {
            var verifiedTray=BridgeInstallation.Read(current,Owner);
            if(verifiedTray is null||!BridgeInstallation.IsCurrentPayload(verifiedTray))
                throw new IOException("bridge_installed_payload_unverified");
            if(administrator){
                // Never submit the same task again from an elevated instance it just launched.
                if(arguments.Length!=0||StartupRegistration.IsRunning(current))
                    throw new UnauthorizedAccessException("ordinary_tray_required");
                StartupRegistration.StartInstalled(current);
                return false;
            }
            if(Environment.GetEnvironmentVariable("AIBOT_HTTP_PORT") is null&&verifiedTray.HttpPort is {} userPort)
                Environment.SetEnvironmentVariable("AIBOT_HTTP_PORT",userPort.ToString(System.Globalization.CultureInfo.InvariantCulture));
            return true;
        }
#else
        if(installed is not null&&(!BridgeInstallation.IsMachineExecutable(current)||currentIsInstalled)&&(!administrator||!currentIsInstalled)&&
            (currentIsInstalled||BridgeInstallation.IsMachineExecutable(installed)||!MayInstallOnLaunch(FileVersionInfo.GetVersionInfo(typeof(BridgeElevation).Assembly.Location).FileVersion,
                FileVersionInfo.GetVersionInfo(Path.ChangeExtension(installed,".dll")).FileVersion))) {
            if(BridgeInstallation.Read(installed,Owner) is null)throw new IOException("bridge_installed_payload_unverified");
            if(arguments.Length==0)StartupRegistration.StartInstalled(installed);
            else if(administrator)Start(installed,arguments,false);
            else Start(installed,new[]{"--elevated-tray",Owner}.Concat(arguments),true);
            return false;
        }
        if(administrator){
            if(arguments.Length==0&&!BridgeInstallation.TrustedExecutable(current,Owner)){
                BridgeUpgrade.InstallAndStart();return false;
            }
            // A task launched just after upgrade already has its protected payload and registration.
            if (currentIsInstalled
                && BridgeInstallation.Read(current, Owner) is {} verified && BridgeInstallation.IsCurrentPayload(verified))
            {
                if (Environment.GetEnvironmentVariable("AIBOT_HTTP_PORT") is null && verified.HttpPort is {} configuredPort)
                    Environment.SetEnvironmentVariable("AIBOT_HTTP_PORT", configuredPort.ToString(System.Globalization.CultureInfo.InvariantCulture));
                _ = LegacyClaudeAdminCleanup.Remove();
                return true;
            }
            string path=BridgeInstallation.Configure();
            if(string.Equals(path,Environment.ProcessPath,StringComparison.OrdinalIgnoreCase)){
                if(Environment.GetEnvironmentVariable("AIBOT_HTTP_PORT") is null&&BridgeInstallation.Read(path,Owner)?.HttpPort is {} port)
                    Environment.SetEnvironmentVariable("AIBOT_HTTP_PORT",port.ToString(System.Globalization.CultureInfo.InvariantCulture));
                return true;
            }
            if(arguments.Length==0)StartupRegistration.StartInstalled(path);
            else Start(path,arguments,false);
            return false;
        }
        var elevatedArgs=new List<string>{"--elevated-tray",Owner};elevatedArgs.AddRange(arguments);
        Start(current,elevatedArgs,true);
        return false;
#endif
    }
#if AIBOT_USER_TRAY_TRIAL
    internal static bool AcceptOrdinaryRegistration(bool machine,bool registered,bool limited) =>
        machine && registered && limited;
#endif
    internal static int Start(string path,IEnumerable<string> arguments,bool elevate,bool wait=false){
        var info=new ProcessStartInfo(path){UseShellExecute=true,WindowStyle=ProcessWindowStyle.Hidden,WorkingDirectory=Path.GetDirectoryName(path)};
        if(elevate)info.Verb="runas";
        foreach(string argument in arguments)info.ArgumentList.Add(argument);
        using var child=Process.Start(info)??throw new IOException("bridge_start_failed");
        if(wait){child.WaitForExit();return child.ExitCode;}return 0;
    }
    [DllImport("advapi32.dll",SetLastError=true)]private static extern bool OpenProcessToken(IntPtr process,uint rights,out SafeAccessTokenHandle token);
}
