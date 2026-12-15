using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace AIBotBridge;

// One local review per bound terminal session. Only the ordinary tray
// listens, on a random, single-client, current-user pipe. No elevated listener,
// path, console action, command line text, attachment, or stored grant.
internal static partial class ClaudeSendReview
{
    internal sealed record Shell(int Pid,long Started);
    internal sealed record Offer(Guid Request,Guid Session,int Pid,string Scope,string Text,string Language,long Deadline,Shell Terminal);
    // FailureStage is internal and not serialized by System.Text.Json. Carry
    // only a closed category on the private pipe, never provider error text.
    internal enum Failure { None, History, Terminal, Expired, Changed }
    internal sealed record Step(string Phase,ClaudeNativeSend.Result? Result=null,Failure Category=Failure.None);
    internal static Step Finished(ClaudeNativeSend.Result result)=>new("finished",result,result.FailureStage switch {
        "Claude history unavailable" or "Claude branch unavailable"=>Failure.History,
        "review_expired"=>Failure.Expired,"review_changed"=>Failure.Changed,
        string s when s.StartsWith("native_console_",StringComparison.Ordinal)=>Failure.Terminal,
        _=>Failure.None
    });
    private const string Prefix="AI-bot-Claude-Review-";
    private static int _pending;

    internal static bool Plain(string op,string? text,int images) =>
        op=="send" && images==0 && text is {Length:>0 and <=2000} && !string.IsNullOrWhiteSpace(text) &&
        !text.TrimStart().StartsWith('/') && !text.TrimStart().StartsWith('!') &&
        !text.Any(c=>char.IsControl(c)||c is '\u2028' or '\u2029'||char.GetUnicodeCategory(c)==System.Globalization.UnicodeCategory.Format);

    internal static bool Eligible(int self,int target,bool sameLogin,bool installed,bool idle)=>
        installed && sameLogin && idle && self==0x2000 && target==0x3000;

    internal static bool CanOffer(ClaudeNativeTerminal terminal) {
        if(!BridgeInstallation.IsMachineExecutable(Environment.ProcessPath)||BridgeElevation.IsAdministrator)return false;
        try {
            return Eligible(ClaudeNativeConsole.Integrity((uint)Environment.ProcessId),
                ClaudeNativeConsole.Integrity((uint)terminal.Pid),SameLogin(terminal.Pid),true,terminal.State=="idle");
        } catch(Exception e) when(Expected(e)){return false;}
    }

    private static bool SameLogin(int pid) {
        using var self=Process.GetCurrentProcess();
        using var target=Process.GetProcessById(pid);
        using var handle=OpenProcess(0x1000,false,pid);
        if(handle.IsInvalid||self.SessionId!=target.SessionId||!OpenProcessToken(handle,8,out var token))return false;
        using(token)using(var identity=new WindowsIdentity(token.DangerousGetHandle()))return identity.User?.Value==BridgeElevation.Owner;
    }
    private static bool Installed()=>BridgeInstallation.IsMachineExecutable(Environment.ProcessPath)&&
        BridgeInstallation.Read(BridgeInstallation.MachineExecutable,BridgeElevation.Owner) is {} manifest&&
        BridgeInstallation.IsCurrentPayload(manifest);
    private static bool Expected(Exception e)=>e is IOException or UnauthorizedAccessException or InvalidOperationException or
        Win32Exception or OperationCanceledException or ArgumentException or JsonException or TimeoutException or
        System.Security.Cryptography.CryptographicException or System.Security.SecurityException;
    internal static bool Valid(Offer o,long now)=>o.Request!=Guid.Empty && o.Session!=Guid.Empty && o.Pid>0 && o.Terminal is {Pid:>0,Started:>0} && o.Pid!=o.Terminal.Pid &&
        o.Scope is {Length:64} && o.Scope.All(char.IsAsciiHexDigit) && Plain("send",o.Text,0) &&
        UiText.IsSupported(o.Language) && o.Deadline>now && o.Deadline-now<=90000;

    internal static ClaudeNativeSend.Result Declined()=>new(false,false,null,"message_cancelled");
    private static ClaudeNativeSend.Result Blocked(string stage)=>new(false,false,null,
        stage=="review_changed"?"composer_changed":stage=="review_expired"?"unauthorized":"native_session_unavailable"){FailureStage=stage};
    internal static ClaudeNativeSend.Result NotApproved(bool declined,bool expired)=>
        expired?Blocked("review_expired"):declined?Declined():Blocked("review_changed");
    private static ClaudeNativeSend.Result Unknown()=>new(true,true,null,"delivery_unknown");

    // A second preparation, an unexpected phase, loss of the peer, or revocation
    // cannot trigger another dispatch. The parent owns the journal and receipt.
    internal static async Task<ClaudeNativeSend.Result> Exchange(Stream pipe,Offer offer,Func<bool> current,
        Action dispatch,Func<Guid,bool> confirm,CancellationToken token) {
        bool committed=false,rechecked=false;
        bool InTime()=>!token.IsCancellationRequested&&Valid(offer,Environment.TickCount64);
        bool Current()=>InTime()&&current()&&InTime();
        string stage="review_peer";
        try {
            await TightVncElevation.WriteAsync(pipe,offer,token);
            for(int i=0;i<16;i++) {
                var step=await TightVncElevation.ReadAsync<Step>(pipe,token);
                if(step.Phase=="finished"&&step.Result is {} result){
                    if(step.Category!=Failure.None)result=result with {FailureStage=step.Category switch {
                        Failure.History=>"review_history",Failure.Terminal=>"review_terminal",
                        Failure.Expired=>"review_expired",Failure.Changed=>"review_changed",_=>null}};
                    if(!committed)return result.StagingAttempted||result.SubmitAttempted||result.Delivered?Blocked("review_peer"):result;
                    if(result.User is {} id&&(!result.SubmitAttempted||!confirm(id)))return Unknown();
                    return result;
                }
                if(step.Phase is not ("check" or "dispatch")||step.Result!=null||step.Phase=="dispatch"&&committed)
                    throw new IOException("review_sequence");
                stage="review_check";
                bool allow;
                try{allow=Current();}
                catch(IOException e) when(!committed&&!rechecked&&InTime()&&
                    e.HResult is unchecked((int)0x80070020) or unchecked((int)0x80070021)){
                    // One transient Windows sharing/lock conflict while reading state.
                    // Same offer and pipe. Never repeat a consent, dispatch or input.
                    rechecked=true;
                    await Task.Delay(100,token);
                    allow=Current();
                }
                if(allow&&step.Phase=="dispatch"){stage="review_dispatch";dispatch();committed=true;}
                stage="review_peer";
                await TightVncElevation.WriteAsync(pipe,allow,token);
                if(!allow)return committed?Unknown():Blocked(InTime()?"review_changed":"review_expired");
            }
        }catch(Exception e) when(Expected(e)){}
        return committed?Unknown():Blocked(InTime()?stage:"review_expired");
    }

    // Keep the original pipe, never reconnect to a worker. A grant only lives
    // in this tray, for this workspace, paired device and process generation.
    private sealed class Grant(object owner,object registration,string device,Offer initial,NamedPipeServerStream pipe,Process worker):IDisposable {
        internal readonly object Owner=owner;
        internal readonly object Registration=registration;
        internal readonly string Device=device;
        internal readonly Offer Binding=initial with {Text=""};
        internal readonly NamedPipeServerStream Pipe=pipe;
        internal readonly Process Worker=worker;
        public void Dispose(){Pipe.Dispose();Worker.Dispose();}
    }
    private static readonly Dictionary<Shell,Grant> Grants=new();
    internal static bool SameTerminal(Offer first,Offer next)=>first.Terminal==next.Terminal;

    internal static bool Matches(object owner,object registration,string device,Offer first,object currentOwner,object currentRegistration,string currentDevice,Offer next)
        =>ReferenceEquals(owner,currentOwner)&&ReferenceEquals(registration,currentRegistration)&&device==currentDevice&&SameTerminal(first,next);

    private static void End(Grant grant){
        lock(Grants){
            if(Grants.GetValueOrDefault(grant.Binding.Terminal)!=grant)return;
            Grants.Remove(grant.Binding.Terminal);
            grant.Dispose();
        }
    }
    internal static void Revoke(object? owner=null){
        lock(Grants)foreach(var grant in Grants.Values.Where(g=>owner is null||ReferenceEquals(owner,g.Owner)).ToArray())End(grant);
    }
    // A fresh elevated peer must bind the scope shown before UAC. Never
    // interpret an old voice-only handshake or an Offer as a joint grant.
    internal sealed record JointRequest(string Channel,Shell Terminal,Guid Session,int Pid,string Scope,long Deadline);
    internal sealed class SessionConsent {
        internal Shell? Binding {get;private set;}
        private readonly HashSet<Guid> _seen=[];
        internal bool Bind(JointRequest request,string channel,long now,Func<bool> verify) {
            if(Binding!=null||request.Channel!=channel||!Guid.TryParseExact(channel,"N",out var id)||id==Guid.Empty||
               request.Terminal is not {Pid:>0,Started:>0} shell||request.Session==Guid.Empty||request.Pid<=0||
               request.Pid==shell.Pid||request.Scope is not {Length:64}||!request.Scope.All(char.IsAsciiHexDigit)||
               request.Deadline<=now||request.Deadline-now>90000||!verify())return false;
            Binding=shell;
            return true;
        }
        internal bool Approve(Offer offer,long now)=>Binding!=null&&Binding==offer.Terminal&&
            Valid(offer,now)&&_seen.Add(offer.Request);
    }

    internal static JointRequest Joint(string channel,Offer offer)=>
        new(channel,offer.Terminal,offer.Session,offer.Pid,offer.Scope,offer.Deadline);

    private static bool VerifyJoint(JointRequest request){
        var shell=request.Terminal;
        return SameLogin(shell.Pid)&&StillRunning(shell)&&ClaudeNativeConsole.Integrity((uint)shell.Pid)==0x3000&&
            ClaudeNativeTerminal.Find(request.Session) is {} source&&source.Pid==request.Pid&&
            SameLogin(source.Pid)&&ClaudeNativeConsole.Integrity((uint)source.Pid)==0x3000&&
            ClaudeNativeTerminal.ShellFor(source.Pid)==shell&&source.Scope()==request.Scope&&
            source.State=="idle"&&WindowsSessionLock.Read()==false;
    }

    private static async Task<Grant> StartAsync(object owner,object registration,string device,Offer offer,CancellationToken token){
        var nonce=Guid.NewGuid().ToString("N");
        var pipe=new NamedPipeServerStream(Prefix+nonce,PipeDirection.InOut,1,PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
        Process? worker=null;
        try{
            var start=new ProcessStartInfo(BridgeInstallation.MachineExecutable){UseShellExecute=true,Verb="runas",WorkingDirectory=BridgeInstallation.Root};
            foreach(var arg in new[]{"--review-claude-send",Environment.ProcessId.ToString(),nonce})start.ArgumentList.Add(arg);
            token.ThrowIfCancellationRequested();
            worker=Process.Start(start)??throw new IOException("review_start");
            var wait=pipe.WaitForConnectionAsync(token);
            if(await Task.WhenAny(wait,worker.WaitForExitAsync(token))!=wait)throw new IOException("review_stopped");
            await wait;
            if(!GetNamedPipeClientProcessId(pipe.SafePipeHandle,out int peer)||peer!=worker.Id||worker.HasExited||
               !SameLogin(peer)||ClaudeNativeConsole.Integrity((uint)peer)!=0x3000)throw new IOException("review_peer");
            using var setup=CancellationTokenSource.CreateLinkedTokenSource(token);
            setup.CancelAfter(5000);
            await TightVncElevation.WriteAsync(pipe,Joint(nonce,offer),setup.Token);
            if(!await TightVncElevation.ReadAsync<bool>(pipe,setup.Token)||worker.HasExited)
                throw new IOException("review_scope");
            var grant=new Grant(owner,registration,device,offer,pipe,worker);
            lock(Grants)Grants.Add(offer.Terminal,grant);
            worker.Exited+=(_,_)=>End(grant);
            worker.EnableRaisingEvents=true;
            return grant;
        }catch{pipe.Dispose();worker?.Dispose();throw;}
    }

    internal static async Task<ClaudeNativeSend.Result> RequestAsync(object owner,object registration,string device,ClaudeNativeTerminal terminal,
        ClaudeNativeRequest request,Func<ClaudeHistory.Value> history,Action dispatch,Func<bool> authorized,CancellationToken token) {
        if(string.IsNullOrWhiteSpace(device)||!Plain(request.Operation,request.Text,request.Images.Length)||request.Id is not {} id||id==Guid.Empty)
            return new(false,false,null,"native_input_unsupported");
        if(Interlocked.CompareExchange(ref _pending,1,0)!=0)return Blocked("review_busy");
        Grant? grant=null;bool keep=false;
        try {
            var offer=new Offer(id,terminal.Session,terminal.Pid,terminal.Scope(),request.Text,UiText.Language,Environment.TickCount64+90000,ClaudeNativeTerminal.ShellFor(terminal.Pid));
            if(JsonSerializer.SerializeToUtf8Bytes(offer).Length>8192)return new(false,false,null,"native_input_unsupported");
            using var limit=CancellationTokenSource.CreateLinkedTokenSource(token);
            limit.CancelAfter(90000);
            bool Current()=>!limit.IsCancellationRequested&&authorized()&&request.Current()&&terminal.Scope()==offer.Scope&&terminal.State=="idle";
            if(!Current()||!CanOffer(terminal)||!SameLogin(offer.Terminal.Pid)||ClaudeNativeConsole.Integrity((uint)offer.Terminal.Pid)!=0x3000||WindowsSessionLock.Read()!=false)return Blocked("review_changed");
            lock(Grants){
                if(Grants.TryGetValue(offer.Terminal,out var existing)){
                    if(!Matches(existing.Owner,existing.Registration,existing.Device,existing.Binding,owner,registration,device,offer)){
                        End(existing);return Blocked("review_changed");
                    }
                    grant=existing;
                }
            }
            if(grant is null){
                if(!Installed()||!Current())return Blocked("review_changed");
                await ClaudeElevationNotice.ExplainAsync(false,offer.Language,limit.Token);
                if(!Current()||WindowsSessionLock.Read()!=false||!Tab5DesktopActivation.IsInteractive()||
                   ClaudeNativeTerminal.ShellFor(terminal.Pid)!=offer.Terminal)return Blocked("review_changed");
                grant=await StartAsync(owner,registration,device,offer,limit.Token);
            }
            if(!Current())return Blocked(limit.IsCancellationRequested?"review_expired":"review_changed");
            ClaudeNativeReceipt? before=null;
            void Prepare(){
                before=ClaudeNativeReceipt.Capture(history(),terminal.Session,offer.Scope,offer.Text);
                if(before.Limited||!Current())throw new IOException("review_changed");
                dispatch();
            }
            bool Confirm(Guid user)=>before!=null&&ClaudeNativeReceipt.Observe(history(),before,terminal.Scope()).Confirm(before)==user;
            var outcome=await Exchange(grant.Pipe,offer,Current,Prepare,Confirm,limit.Token);
            keep=outcome.Delivered||outcome.Error=="desktop_draft_present"&&!outcome.StagingAttempted;
            return outcome;
        }catch(Win32Exception e) when(e.NativeErrorCode==1223){return Declined();}
        catch(Exception e) when(Expected(e)){return Blocked(e is OperationCanceledException?"review_expired":"review_setup");}
        finally{if(!keep&&grant!=null)End(grant);Interlocked.Exchange(ref _pending,0);}
    }

    // The elevated process is a client, not a service. Close immediately if
    // the shell exits or the original tray goes away. Locking blocks every send.
    internal static int Worker(string parentText,string nonce) {
        if(!Guid.TryParseExact(nonce,"N",out _)||!int.TryParse(parentText,out var parent)||parent<=0||
            !BridgeElevation.IsAdministrator)return 2;
        try {
            AppProfileGuard.EnsureDesktopProfile();
            if(!Installed()||!SameLogin(parent)||ClaudeNativeConsole.Integrity((uint)parent)!=0x2000)return 2;
            using var peer=Process.GetProcessById(parent);
            if(!BridgeInstallation.IsMachineExecutable(peer.MainModule?.FileName))return 2;
            using var pipe=new NamedPipeClientStream(".",Prefix+nonce,PipeDirection.InOut,PipeOptions.Asynchronous,TokenImpersonationLevel.Identification);
            using var lifetime=new CancellationTokenSource();
            pipe.Connect(5000);
            if(!GetNamedPipeServerProcessId(pipe.SafePipeHandle,out int pid)||pid!=parent||peer.HasExited)return 2;
            ApplicationConfiguration.Initialize();
            var consent=new SessionConsent();
            using(var setup=new CancellationTokenSource(5000)){
                var joint=TightVncElevation.ReadAsync<JointRequest>(pipe,setup.Token).GetAwaiter().GetResult();
                if(!consent.Bind(joint,nonce,Environment.TickCount64,()=>!peer.HasExited&&VerifyJoint(joint)))return 2;
                TightVncElevation.WriteAsync(pipe,true,setup.Token).GetAwaiter().GetResult();
            }
            var bound=consent.Binding!;
            using var watch=new System.Threading.Timer(_=>{
                try{
                    if(peer.HasExited||!StillRunning(bound))
                        lifetime.Cancel();
                }catch(Exception e) when(Expected(e)){try{lifetime.Cancel();}catch(ObjectDisposedException){}}
            },null,1000,1000);
            while(!lifetime.IsCancellationRequested){
                var message=TightVncElevation.ReadAsync<JsonElement>(pipe,lifetime.Token).GetAwaiter().GetResult();
                if(message.TryGetProperty(nameof(VoiceArm.Focus),out _)){
                    var arm=message.Deserialize<VoiceArm>()??throw new IOException("voice_request");
                    if(!AcceptVoice(arm,bound,Environment.TickCount64))return 2;
                    ServeVoice(pipe,peer,arm,lifetime.Token);
                    continue;
                }
                var offer=message.Deserialize<Offer>()??throw new IOException("review_request");
                if(!consent.Approve(offer,Environment.TickCount64))return 2;
                var terminal=ClaudeNativeTerminal.Find(offer.Session);
                if(terminal is null||terminal.Pid!=offer.Pid||!SameLogin(offer.Pid)||!SameLogin(offer.Terminal.Pid)||
                    ClaudeNativeTerminal.ShellFor(terminal.Pid)!=offer.Terminal||
                    ClaudeNativeConsole.Integrity((uint)offer.Pid)!=0x3000||WindowsSessionLock.Read()!=false)return 2;
                terminal=terminal.BoundTo(offer.Terminal);
                using var limit=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
                limit.CancelAfter(TimeSpan.FromMilliseconds(Math.Max(1,offer.Deadline-Environment.TickCount64)));
                bool Live()=>!limit.IsCancellationRequested&&!peer.HasExited&&Environment.TickCount64<offer.Deadline&&
                    terminal.Scope()==offer.Scope&&terminal.State=="idle";
                bool Permit(string phase){
                    if(!Live()||WindowsSessionLock.Read()!=false)return false;
                    TightVncElevation.WriteAsync(pipe,new Step(phase),limit.Token).GetAwaiter().GetResult();
                    return TightVncElevation.ReadAsync<bool>(pipe,limit.Token).GetAwaiter().GetResult()&&Live();
                }
                if(!Permit("check"))return 2;
                // Recheck the live request after the peer's first check. The
                // shared authorization never counts as a dispatch.
                if(!Permit("check"))return 2;
                var result=Task.Run(async ()=>{
                    bool prepared=false;
                    var root=Path.Combine(AppPaths.GetFolderPath(Environment.SpecialFolder.UserProfile),".claude","projects");
                    ClaudeHistory.Value History()=>ClaudeHistory.Read(root,offer.Session,new byte[32],
                        ()=>prepared||terminal.IsVerifiedBlank(),backgroundImages:true);
                    void Dispatch(){
                        if(prepared||!Permit("dispatch"))throw new IOException("review_expired");
                        prepared=true;
                    }
                    return await terminal.ExecuteAsync(new("send",offer.Text,[],[],Live,offer.Request),History,
                        Dispatch,()=>Permit("check"),limit.Token);
                }).GetAwaiter().GetResult();
                TightVncElevation.WriteAsync(pipe,Finished(result),limit.Token).GetAwaiter().GetResult();
                if(!result.Delivered&&(result.Error!="desktop_draft_present"||result.StagingAttempted))return 1;
            }
            return 0;
        }catch(Exception e) when(Expected(e)){return 1;}
    }
    private static bool StillRunning(Shell shell){
        using var target=Process.GetProcessById(shell.Pid);
        return !target.HasExited&&target.StartTime.ToUniversalTime().ToFileTimeUtc()==shell.Started;
    }
    [DllImport("kernel32.dll")]private static extern bool GetNamedPipeServerProcessId(SafePipeHandle handle,out int pid);
    [DllImport("kernel32.dll")]private static extern bool GetNamedPipeClientProcessId(SafePipeHandle handle,out int pid);
    [DllImport("kernel32.dll")]private static extern SafeProcessHandle OpenProcess(uint access,bool inherit,int pid);
    [DllImport("advapi32.dll")]private static extern bool OpenProcessToken(SafeProcessHandle process,uint access,out SafeAccessTokenHandle token);
}
