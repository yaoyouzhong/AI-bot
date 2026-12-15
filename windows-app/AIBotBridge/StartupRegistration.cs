using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace AIBotBridge;

internal static class StartupRegistration
{
    private const string KeyPath=@"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName="AI-bot";
    // The tray serves live HTTP and USB requests. Task Scheduler's default (7)
    // lowers CPU, I/O and memory priority; 4 is ordinary interactive priority.
    private const int InteractivePriority=4;
    // Opt in only for the isolated permission trial. Existing installations
    // retain their trusted task until the installer registers a replacement.
#if AIBOT_USER_TRAY_TRIAL
    internal const int TrayRunLevel=0;
#else
    internal const int TrayRunLevel=1;
#endif
    internal static bool KnownLevel(int value)=>value==TrayRunLevel||value==1;
    private static string UserSid=>BridgeElevation.Owner;
    internal static string TaskName=>"AI-bot-Logon-"+UserSid;
    private static dynamic Connect(){dynamic service=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service",true)!)!;service.Connect();return service;}
    internal static dynamic? FindTask(dynamic folder)=>FindNamedTask(folder,TaskName);
    internal static dynamic? FindNamedTask(dynamic folder,string name){
        try{return folder.GetTask(name);}
        catch(Exception ex) when(ex is COMException or FileNotFoundException&&ex.HResult==unchecked((int)0x80070002)){return null;}
    }
    internal static bool Matches(dynamic task,string? executable=null){
        try{
            dynamic definition=task!.Definition;
            if(!(bool)task.Enabled||!LegacyClaudeAdminCleanup.SameSid((string)definition.Principal.UserId,UserSid)||
                (int)definition.Principal.LogonType!=3||!KnownLevel((int)definition.Principal.RunLevel)||
                (int)definition.Actions.Count!=1||(int)definition.Triggers.Count!=1||
                !LegacyClaudeAdminCleanup.TaskAclMatches((string)task.GetSecurityDescriptor(7),UserSid))return false;
            dynamic action=definition.Actions.Item(1),trigger=definition.Triggers.Item(1);
            string path=(string)action.Path;
            return (int)action.Type==0&&(int)trigger.Type==9&&LegacyClaudeAdminCleanup.SameSid((string)trigger.UserId,UserSid)&&
                string.IsNullOrEmpty((string)action.Arguments)&&BridgeInstallation.TrustedExecutable(path,UserSid)&&
                string.Equals((string)action.WorkingDirectory,Path.GetDirectoryName(path),StringComparison.OrdinalIgnoreCase)&&
                (executable is null||path.Equals(executable,StringComparison.OrdinalIgnoreCase));
        }catch(Exception ex) when(ex is COMException or UnauthorizedAccessException or ArgumentException or IdentityNotMappedException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException){return false;}
    }
    internal static bool IsEnabled{
        get{
            try{dynamic service=Connect();dynamic? task=FindTask(service.GetFolder("\\"));
                if(task is not null&&Matches(task))return (bool)task!.Definition.Triggers.Item(1).Enabled;
            }catch(Exception ex) when(ex is COMException or UnauthorizedAccessException){}
            try{using var key=Registry.CurrentUser.OpenSubKey(KeyPath);return key?.GetValue(ValueName) is string value&&value=="\""+Environment.ProcessPath+"\"";}
            catch(Exception ex) when(ex is UnauthorizedAccessException or System.Security.SecurityException or IOException){return false;}
        }
    }
    internal static void ConfigureInstalled(string executable){
        dynamic service=Connect();dynamic? task=FindTask(service.GetFolder("\\"));
        if(task is not null&&Matches(task,executable)&&(int)task!.Definition.Principal.RunLevel==TrayRunLevel&&(int)task!.Definition.Settings.Priority==InteractivePriority)return;
        // Preserve a deliberate disabled trigger while updating the product.
        bool enabled=task is null||!Matches(task)||(bool)task!.Definition.Triggers.Item(1).Enabled;
        Register(executable,enabled);
    }
    internal static string? InstalledExecutable(){
        dynamic service=Connect();dynamic? task=FindTask(service.GetFolder("\\"));
        return task is not null&&Matches(task)?(string)task!.Definition.Actions.Item(1).Path:null;
    }
    internal static bool IsOrdinaryTask(string executable){
        dynamic service=Connect();dynamic? task=FindTask(service.GetFolder("\\"));
        return task is not null&&Matches(task,executable)&&(int)task!.Definition.Principal.RunLevel==0;
    }
    internal static bool IsRunning(string executable){
        dynamic service=Connect();dynamic? task=FindTask(service.GetFolder("\\"));
        return task is not null&&Matches(task,executable)&&(int)task!.State==4;
    }
    internal static dynamic CreateDefinition(dynamic service,string executable,bool enabled){
        dynamic definition=service.NewTask(0);
        definition.RegistrationInfo.Description="AI-bot：当前用户登录后在托盘后台运行。";
        definition.Principal.UserId=UserSid;definition.Principal.LogonType=3;definition.Principal.RunLevel=TrayRunLevel;
        // Register disabled until its owner and DACL are independently verified.
        definition.Settings.Enabled=false;definition.Settings.AllowDemandStart=true;
        definition.Settings.Priority=InteractivePriority;
        definition.Settings.DisallowStartIfOnBatteries=false;definition.Settings.StopIfGoingOnBatteries=false;
        definition.Settings.ExecutionTimeLimit="PT0S";definition.Settings.MultipleInstances=2;
        definition.Settings.StartWhenAvailable=true;
        dynamic trigger=definition.Triggers.Create(9);trigger.UserId=UserSid;trigger.Enabled=enabled;trigger.Delay="PT5S";
        dynamic action=definition.Actions.Create(0);action.Path=executable;action.WorkingDirectory=Path.GetDirectoryName(executable);
        return definition;
    }
    private static void Register(string executable,bool enabled){
        if(!BridgeElevation.IsAdministrator||!BridgeInstallation.TrustedExecutable(executable,UserSid))throw new UnauthorizedAccessException("Protected administrator bridge required");
        dynamic service=Connect(),definition=CreateDefinition(service,executable,enabled);
        string security=$"O:BAG:SYD:P(A;;GA;;;SY)(A;;GA;;;BA)(A;;GRGX;;;{UserSid})";
        dynamic folder=service.GetFolder("\\");dynamic? task=null;
        try{
            task=folder.RegisterTaskDefinition(TaskName,definition,6|0x10,UserSid,null,3,security);
            // Updating an existing task can retain its previous descriptor.
            // Explicitly replace it before allowing logon or demand launch.
            task.SetSecurityDescriptor(security,0x10);
            if(!LegacyClaudeAdminCleanup.TaskAclMatches((string)task.GetSecurityDescriptor(7),UserSid))throw new IOException("Administrator startup ACL verification failed");
            task.Enabled=true;
            if(!Matches(task,executable)||(int)task.Definition.Principal.RunLevel!=TrayRunLevel||(bool)task.Definition.Triggers.Item(1).Enabled!=enabled||
                (int)task.Definition.Settings.Priority!=InteractivePriority)throw new IOException("Administrator startup verification failed");
        }catch{
            try{if(task is not null)task.Enabled=false;}catch(Exception ex) when(ex is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException){}
            throw;
        }
        using var key=Registry.CurrentUser.OpenSubKey(KeyPath,true);key?.DeleteValue(ValueName,false);
    }
    internal static void SetEnabled(bool enabled){
#if AIBOT_USER_TRAY_TRIAL
        if(!BridgeElevation.IsAdministrator){
            var pathNow=Environment.ProcessPath??throw new IOException("bridge_executable_unavailable");
            if(!IsOrdinaryTask(pathNow)||BridgeInstallation.Read(pathNow,UserSid) is null)
                throw new UnauthorizedAccessException("Expected registered bridge");
            try{
                if(BridgeElevation.Start(pathNow,["--elevated-tray",UserSid,enabled?"--enable-startup":"--disable-startup"],true,true)!=0)
                    throw new IOException("Startup registration failed");
            }catch(System.ComponentModel.Win32Exception ex){throw new IOException("Startup registration cancelled or unavailable",ex);}
            return;
        }
#endif
        dynamic service=Connect();dynamic? task=FindTask(service.GetFolder("\\"));
        string path=task is not null&&Matches(task)?(string)task!.Definition.Actions.Item(1).Path:BridgeInstallation.Configure();
        Register(path,enabled);
    }
    // Retain the exact trusted task XML and descriptor until setup has checked
    // registration and tray readiness. Preserve a disabled logon trigger too.
    internal sealed class InstallerRegistration : IDisposable {
        private readonly string? _xml, _security;
        private bool _committed;
        private readonly object? _run, _port;
        private readonly RegistryValueKind _runKind, _portKind;
        private const string PortKey=@"Software\AI-bot\Bridge";
        internal InstallerRegistration() {
            using(var run=Registry.CurrentUser.OpenSubKey(KeyPath)) {
                _run=run?.GetValue(ValueName,null,RegistryValueOptions.DoNotExpandEnvironmentNames);
                if(_run is not null)_runKind=run!.GetValueKind(ValueName);
            }
            using(var port=Registry.CurrentUser.OpenSubKey(PortKey)) {
                _port=port?.GetValue("HttpPort",null,RegistryValueOptions.DoNotExpandEnvironmentNames);
                if(_port is not null)_portKind=port!.GetValueKind("HttpPort");
            }
            dynamic service=Connect(), folder=service.GetFolder("\\");
            dynamic? task=FindTask(folder);
            if(task is null)return;
            if(!Matches(task))throw new IOException("Unrecognized startup retained");
            _xml=(string)task.Xml;_security=(string)task.GetSecurityDescriptor(7);
        }
        internal void Commit()=>_committed=true;
        public void Dispose() {
            if(_committed)return;
            dynamic service=Connect(), folder=service.GetFolder("\\");
            if(_xml is null) RemoveInstalled();
            else {
            dynamic restored=folder.RegisterTask(TaskName,_xml,6|0x10,UserSid,null,3,_security);
            restored.SetSecurityDescriptor(_security,0x10);
            // Verify the persisted registration, not the transient COM wrapper.
            dynamic? saved=FindTask(folder);
            if(saved is null)throw new IOException("installer_rollback_task_missing");
            if((string)saved.Xml!=_xml)throw new IOException("installer_rollback_task_xml_mismatch");
            if(!LegacyClaudeAdminCleanup.TaskAclMatches((string)saved.GetSecurityDescriptor(7),UserSid))
                throw new IOException("installer_rollback_task_acl_mismatch");
            }
            using(var run=Registry.CurrentUser.CreateSubKey(KeyPath)) {
                if(_run is null)run.DeleteValue(ValueName,false);else run.SetValue(ValueName,_run,_runKind);
            }
            using(var port=Registry.CurrentUser.CreateSubKey(PortKey)) {
                if(_port is null)port.DeleteValue("HttpPort",false);else port.SetValue("HttpPort",_port,_portKind);
            }
        }
    }
    internal static InstallerRegistration BeginInstallerRegistration()=>new();
    internal static void StartInstalled(string executable){
        dynamic service=Connect();dynamic? task=FindTask(service.GetFolder("\\"));
        if(task is null||!Matches(task,executable))throw new IOException("Administrator startup changed");
        task!.Run(null);
    }
    internal static void RemoveInstalled(){
        if(!BridgeElevation.IsAdministrator)throw new UnauthorizedAccessException();
        dynamic service=Connect(),folder=service.GetFolder("\\");dynamic? task=FindTask(folder);
        if(task is null)return;if(!Matches(task))throw new IOException("Unrecognized startup retained");folder.DeleteTask(TaskName,0);
    }
}
