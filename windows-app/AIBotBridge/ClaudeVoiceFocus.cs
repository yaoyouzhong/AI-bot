using System.Diagnostics;
using System.Runtime.InteropServices;

namespace AIBotBridge;

// Reuse the per-shell review worker. A voice request contains no text or
// send operation. Only the ordinary tray can own the editor and microphone.
internal static partial class ClaudeSendReview
{
    internal sealed record VoiceArm(string Focus,Guid Session,int Pid,Shell Terminal,string Port,long Window,long Started);
    internal sealed record VoiceReceipt(string Focus,bool Verified,bool Down);
    internal sealed record VoiceAck(string Focus,long Advertised);
    [DllImport("user32")]private static extern nint GetForegroundWindow();
    [DllImport("user32")]private static extern uint GetWindowThreadProcessId(nint hwnd,out int pid);
    [DllImport("user32")]private static extern bool AllowSetForegroundWindow(int pid);

    internal static bool AcceptVoice(VoiceArm arm,Shell? bound,long now)=>
        arm.Session!=Guid.Empty&&arm.Pid>0&&arm.Terminal is {Pid:>0,Started:>0}&&arm.Terminal.Pid!=arm.Pid&&
        (bound==null||arm.Terminal==bound)&&arm.Window!=0&&arm.Started>0&&now>=arm.Started&&now-arm.Started<1650&&
        Guid.TryParseExact(arm.Focus,"N",out var nonce)&&nonce!=Guid.Empty&&
        arm.Port is {Length:>=4 and <=8}&&arm.Port.StartsWith("COM",StringComparison.OrdinalIgnoreCase)&&
        arm.Port[3]!='0'&&arm.Port.AsSpan(3).IndexOfAnyExceptInRange('0','9')<0;

    // An elevated application alone is insufficient. The current Terminal
    // must be the live parent of the selected interactive Claude CLI's shell.
    private static bool OwnsForeground(Shell shell,nint window){
        if(window==0||GetForegroundWindow()!=window||GetWindowThreadProcessId(window,out int pid)==0||
           pid<=0||!StillRunning(shell)||!SameLogin(shell.Pid)||!SameLogin(pid))return false;
        using var handle=OpenProcess(0x1000,false,shell.Pid);
        if(handle.IsInvalid||ClaudeNativeCode.Parent(handle.DangerousGetHandle())!=pid)return false;
        using var host=Process.GetProcessById(pid);
        return host.ProcessName.Equals("WindowsTerminal",StringComparison.OrdinalIgnoreCase)&&
            host.StartTime.ToFileTimeUtc()<=shell.Started&&ClaudeNativeConsole.Integrity((uint)pid)==0x3000&&
            ClaudeNativeConsole.Integrity((uint)shell.Pid)==0x3000&&WindowsSessionLock.Read()==false&&
            GetForegroundWindow()==window&&Tab5DesktopActivation.IsInteractive();
    }
    private static bool VoiceTarget(Guid session,int pid,Shell shell,nint window)=>
        OwnsForeground(shell,window)&&ClaudeNativeTerminal.Find(session) is {} target&&target.Pid==pid&&
        SameLogin(pid)&&ClaudeNativeConsole.Integrity((uint)pid)==0x3000&&
        ClaudeNativeTerminal.ShellFor(pid)==shell&&GetForegroundWindow()==window;

    // A previously approved foreground terminal can verify the physical
    // activation key. Its identity is never the recording destination.
    internal static Offer? FocusBinding(IEnumerable<Offer> bindings,Func<Offer,bool> foreground){
        Offer? match=null;
        foreach(var item in bindings){
            if(!foreground(item))continue;
            if(match!=null)return null;
            match=item;
        }
        return match;
    }

    internal static Tab5VoiceUsbFocus? OpenVoice(object owner,object registration,string device,Guid session,
        string port,nint window,Action notice,Func<bool> current){
        long now=Environment.TickCount64;
        bool release=false;
        try {
            if(!current()||window==0||GetForegroundWindow()!=window)return null;
            if(GetWindowThreadProcessId(window,out int pid)==0||ClaudeNativeConsole.Integrity((uint)pid)!=0x3000||
               BridgeElevation.IsAdministrator)return Tab5VoiceUsbFocus.Open(port);
            var target=ClaudeNativeTerminal.Find(session);
            if(target==null)return Tab5VoiceUsbFocus.Open(port);
            bool ordinary=ClaudeNativeConsole.Integrity((uint)target.Pid)==0x2000;
            if(ordinary?!SameLogin(target.Pid):!CanOffer(target))return Tab5VoiceUsbFocus.Open(port);
            if(Interlocked.CompareExchange(ref _pending,1,0)!=0)return null;
            release=true;
            Offer binding;
            if(ordinary){
                Offer[] existing;
                lock(Grants)existing=Grants.Values.Where(g=>!g.Worker.HasExited&&
                    Matches(g.Owner,g.Registration,g.Device,g.Binding,owner,registration,device,g.Binding))
                    .Select(g=>g.Binding).ToArray();
                var active=FocusBinding(existing,b=>VoiceTarget(b.Session,b.Pid,b.Terminal,window));
                if(active==null)return Tab5VoiceUsbFocus.Open(port);
                binding=active;
            }else{
                var selectedShell=ClaudeNativeTerminal.ShellFor(target.Pid);
                if(!OwnsForeground(selectedShell,window))return Tab5VoiceUsbFocus.Open(port);
                binding=new Offer(Guid.NewGuid(),session,target.Pid,target.Scope(),"","",now+90000,selectedShell);
            }
            var shell=binding.Terminal;
            Grant? grant;
            lock(Grants){
                if(Grants.TryGetValue(shell,out grant)&&
                   !Matches(grant.Owner,grant.Registration,grant.Device,grant.Binding,owner,registration,device,binding)){
                    End(grant);return null;
                }
            }
            // Never ask for elevation, create a new grant or borrow send
            // rights for an ordinary conversation, including revocation races.
            if(ordinary&&(grant==null||grant.Binding!=binding))return null;
            var listener=Tab5VoiceUsbFocus.Remote();
            var arm=new VoiceArm(listener.Gate.Nonce,binding.Session,binding.Pid,shell,port,window,now);
            if(!AcceptVoice(arm,shell,Environment.TickCount64)||!current()||!OwnsForeground(shell,window))return null;
            if(grant==null){
                // UAC changes the input desktop. End this take without arming
                // F24. Consent never restarts audio or submits a message.
                Tab5VoiceTiming.Log("admin-focus approval-requested",now);
                notice(); // Preserve this reason through cleanup and all later polls.
                _=Task.Run(()=>PrepareVoiceWorker(owner,registration,device,binding,window,current));
                release=false;
                return null;
            }
            Tab5VoiceTiming.Log(ordinary?"admin-focus reuse-foreground":"admin-focus reuse",now);
            _=ExchangeVoice(grant,arm,listener.Gate,current);
            release=false;
            return listener;
        }catch(Exception e) when(Expected(e)){return null;}
        finally{if(release)Interlocked.Exchange(ref _pending,0);}
    }

    private static async Task PrepareVoiceWorker(object owner,object registration,string device,Offer binding,nint window,Func<bool> current){
        Grant? grant=null;
        bool keep=false;
        try{
            using var limit=new CancellationTokenSource(90000);
            if(!Installed()||!current()||!VoiceTarget(binding.Session,binding.Pid,binding.Terminal,window))return;
            await ClaudeElevationNotice.ExplainAsync(true,UiText.Language,limit.Token);
            if(!current()||!VoiceTarget(binding.Session,binding.Pid,binding.Terminal,window))return;
            grant=await StartAsync(owner,registration,device,binding,limit.Token);
            keep=current()&&StillRunning(binding.Terminal)&&!grant.Worker.HasExited;
        }catch(Exception e) when(Expected(e)){}
        finally{
            if(!keep&&grant!=null)End(grant);
            Interlocked.Exchange(ref _pending,0);
            Tab5LocalDiagnostics.Write($"VOICE_ADMIN workerReady={keep}");
        }
    }

    // This continuation runs on the tray UI thread together with USB poll,
    // cancel and focus observation. The pipe has only one request in flight.
    private static async Task ExchangeVoice(Grant grant,VoiceArm arm,Tab5VoiceUsbFocus.Proof gate,Func<bool> current){
        bool synced=false;
        try{
            synced=await ExchangeFocusAsync(grant.Pipe,arm,gate,()=>current()&&
                GetForegroundWindow()==(nint)arm.Window&&WindowsSessionLock.Read()==false);
            Tab5VoiceTiming.Log($"admin-focus synced={synced} armed={!gate.Pending} verified={gate.Complete(Environment.TickCount64)}",arm.Started);
        }catch(Exception e) when(Expected(e)){gate.Reject();}
        finally{
            if(!synced)End(grant);
            Interlocked.Exchange(ref _pending,0);
        }
    }

    internal static async Task<bool> ExchangeFocusAsync(Stream pipe,VoiceArm arm,Tab5VoiceUsbFocus.Proof gate,Func<bool> current){
        using var limit=new CancellationTokenSource(2600);
        var token=limit.Token;
        await TightVncElevation.WriteAsync(pipe,arm,token);
        bool armed=await TightVncElevation.ReadAsync<bool>(pipe,token);
        if(!armed){gate.Reject();return true;}
        gate.Pending=false;
        while(gate.Live(Environment.TickCount64)&&!gate.Acknowledged&&current())await Task.Delay(10,token);
        bool valid=gate.Live(Environment.TickCount64)&&gate.Acknowledged&&current();
        await TightVncElevation.WriteAsync(pipe,new VoiceAck(arm.Focus,valid?gate.AnnouncedAt:0),token);
        var result=await TightVncElevation.ReadAsync<VoiceReceipt>(pipe,token);
        bool synced=result.Focus==arm.Focus;
        if(!valid||!synced||!result.Verified||!current()||
           !gate.AcceptVerified(result.Focus,Environment.TickCount64,result.Down))gate.Reject();
        return synced;
    }

    // No console attachment, input synthesis or caller-selected destination.
    // Only the authenticated ordinary tray may request foreground permission.
    private static void ServeVoice(Stream pipe,Process peer,VoiceArm arm,CancellationToken lifetime){
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        limit.CancelAfter(2400);
        var token=limit.Token;
        var window=(nint)arm.Window;
        bool Live()=>!token.IsCancellationRequested&&!peer.HasExited&&GetForegroundWindow()==window&&
            Environment.TickCount64-arm.Started<1650;
        bool Target()=>Live()&&VoiceTarget(arm.Session,arm.Pid,arm.Terminal,window);
        using var usb=Target()?Tab5VoiceUsbFocus.Open(arm.Port):null;
        var challenge=usb?.Gate.Advertise(Environment.TickCount64);
        TightVncElevation.WriteAsync(pipe,challenge!=null,token).GetAwaiter().GetResult();
        if(usb==null||challenge==null)return;
        var read=TightVncElevation.ReadAsync<VoiceAck>(pipe,token);
        bool verified=false;
        while(Live()&&usb.Gate.Live(Environment.TickCount64)){
            Application.DoEvents();
            if(read.IsCompleted){
                var ack=read.GetAwaiter().GetResult();
                if(ack.Focus!=arm.Focus||ack.Advertised<arm.Started||ack.Advertised>Environment.TickCount64)break;
                if(!usb.Gate.Acknowledged)usb.Gate.Ack(challenge);
                if(usb.Gate.Complete(Environment.TickCount64)&&!Tab5VoiceUsbFocus.Held){
                    verified=usb.FirstEvent>=ack.Advertised&&Target()&&Live()&&AllowSetForegroundWindow(peer.Id);
                    break;
                }
            }
            Thread.Sleep(4);
        }
        // Consume exactly one response even on cancellation before accepting
        // another command on this same channel.
        usb.Dispose();
        var response=read.GetAwaiter().GetResult();
        TightVncElevation.WriteAsync(pipe,new VoiceReceipt(arm.Focus,verified&&response.Focus==arm.Focus,usb.RawDown),token).GetAwaiter().GetResult();
    }
}
