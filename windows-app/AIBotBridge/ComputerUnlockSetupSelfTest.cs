namespace AIBotBridge;

internal static class ComputerUnlockSetupSelfTest
{
    private sealed class Component(WifiKeyboardAccessStore store):ITightVncController
    {
        internal TightVncState State=new(TightVncKind.Managed,true,true);
        internal int Changes;internal string Action="";
        public Task<TightVncState> InspectAsync(CancellationToken token)=>Task.FromResult(State);
        public Task<TightVncResult> ChangeAsync(string action,string instance,CancellationToken token){Changes++;Action=action;store.Save(true,"Abc12345"u8);State=new(TightVncKind.Managed,true,true);return Task.FromResult(new TightVncResult(true,"ready"));}
    }
    internal static ComputerUnlockSetup Ready(string directory)
    {
        Directory.CreateDirectory(directory);var store=new WifiKeyboardAccessStore(Path.Combine(directory,"synthetic-setup-access.dat"));store.Save(true,"Abc12345"u8);
        return new(store,new Component(store),()=>true,()=>Task.FromResult(true),_=>Task.CompletedTask);
    }
    internal static void CheckInstaller()
    {
        // Only synthetic probes. Never invoke the OS or an actual setup action.
        static void Check(int expected, uint[] samples, bool? locked=false, int session=7,
            int calls=0, bool method=true, bool wifi=true, bool throws=false)
        {
            int reads=0, configured=0;
            int code=InstallerUnlock.Run(()=>session,()=>samples[reads++],()=>locked,()=>{},()=>{
                configured++;
                if(throws)throw new IOException("fixture");
                return new UnlockSetupStatus(method,wifi);
            });
            if(code!=expected || configured!=calls || reads!=samples.Length)
                throw new InvalidOperationException($"Unexpected installer decision {code}, calls {configured}, reads {reads}");
        }
        Check(4101,[uint.MaxValue,uint.MaxValue]);
        Check(4102,[8,8]);
        Check(4110,[],session:0);
        Check(4111,[uint.MaxValue,8]);
        Check(4111,[7,8]);
        Check(4112,[7],locked:true);
        Check(4113,[7],locked:null);
        Check(0,[7,7],calls:1);
        Check(0,[uint.MaxValue,7,7],calls:1);
        Check(4120,[7,7],calls:1,method:false,wifi:false);
        Check(4121,[7,7],calls:1,wifi:false);
        Check(4122,[7,7],calls:1,throws:true);
    }

    internal static async Task RunAsync(string directory)
    {
        CheckInstaller();
        Directory.CreateDirectory(directory);var store=new WifiKeyboardAccessStore(Path.Combine(directory,"automatic-access.dat"));store.Delete();
        var component=new Component(store){State=new(TightVncKind.Missing)};bool helper=false;int installs=0,checks=0;
        var setup=new ComputerUnlockSetup(store,component,()=>helper,()=>{installs++;helper=true;return Task.FromResult(true);},_=>{checks++;return Task.CompletedTask;});
        var result=await setup.EnsureAsync(_=>{},CancellationToken.None);
        if(!result.Ready||installs!=1||component.Changes!=1||component.Action!="install"||checks!=1||!store.Enabled)throw new InvalidOperationException("Default installation did not complete both prerequisites");
        await setup.EnsureAsync(_=>{},CancellationToken.None);
        if(installs!=1||component.Changes!=1)throw new InvalidOperationException("Ready setup reinstalled components");
        component.State=new(TightVncKind.Existing,Compatible:false,Detail:"fixture conflict");
        result=await setup.EnsureAsync(_=>{},CancellationToken.None);
        if(result.Ready||component.Changes!=1)throw new InvalidOperationException("Conflicting existing installation was overwritten or marked ready");
        store.Save(false,"Abc12345"u8);byte[] before=store.EncryptedSnapshot();component.State=new(TightVncKind.Managed,true,true);
        var failing=new ComputerUnlockSetup(store,component,()=>true,()=>Task.FromResult(true),_=>throw new IOException("fixture unavailable"));
        result=await failing.EnsureAsync(_=>{},CancellationToken.None);
        if(result.Ready||store.Enabled||!store.EncryptedSnapshot().AsSpan().SequenceEqual(before))throw new InvalidOperationException("Failed connectivity changed saved state or reported completion");
        Console.WriteLine("COMPUTER_UNLOCK_SETUP_SELF_TEST_OK (default setup, no redundant install, conflict and connectivity rollback; synthetic only)");
    }
}
