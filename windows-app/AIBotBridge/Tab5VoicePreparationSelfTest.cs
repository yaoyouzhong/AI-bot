using System.Text.Json;
using Focus = AIBotBridge.Tab5VoiceStartupFocus;

namespace AIBotBridge;

internal static class Tab5VoicePreparationSelfTest
{
    internal static void CheckUsbHotkey(){
        // h = registered hotkey, d/u = paired raw make/break, a = same USB ack.
        foreach(string order in new[]{"hua","hau","ahu","dhua","duha","hdua","ahdu","uha","ha","ua","hu","dua",
                                       "hhua","huua","haau","hddua","huda","hxa","huw","xhua","huaa"}){
            var gate=new Tab5VoiceUsbFocus.Proof(100);
            var nonce=gate.Advertise(110)??throw new InvalidOperationException("Missing challenge");
            foreach(char e in order)switch(e){
                case 'h':gate.Hotkey();break;
                case 'a':gate.Ack(nonce);break;
                case 'd':gate.Edge(true,false);break;
                case 'u':gate.Edge(true,true);break;
                case 'w':gate.Ack("wrong");break;
                case 'x':gate.Edge(false,true);break;
            }
            bool valid=order is "hua" or "hau" or "ahu" or "dhua" or "duha" or "hdua" or "ahdu";
            if(gate.Complete(1749)!=valid||gate.Complete(1750)||gate.Complete(99))
                throw new InvalidOperationException("USB focus evidence: "+order);
        }
        var stale=new Tab5VoiceUsbFocus.Proof(0);
        stale.Hotkey();
        if(stale.Advertise(1)!=null)throw new InvalidOperationException("Pre-offer hotkey accepted");
    }
    internal static void Run(){
        int checks=0;
        CheckUsbHotkey();
        void Check(bool ok,string why){checks++;if(!ok)throw new InvalidOperationException("VOICE_PREPARATION: "+why);}
        JsonElement Json(object v)=>JsonSerializer.SerializeToElement(v);
        var owner=Guid.NewGuid().ToString();long now=0;
        var start=Json(new{op="start",taskId=owner,client="claude"});
        using(var pending=new Tab5VoicePreparation(start,CancellationToken.None,()=>now)){
            pending.Published();
            pending.ClaudeFocus=(_,_,notice)=>{notice();return null;};
            Check(pending.OpenFocus("COM9",1)==null&&pending.Token.IsCancellationRequested,"authorization cannot start audio");
            pending.Cancel("已取消");
            var retry=pending.Handle(Json(new{op="poll",client="claude",voiceId=pending.VoiceId}),usb:true);
            Check(retry.State=="cancelled"&&!retry.Ready&&retry.Text==""&&retry.UsbFocus==null&&
                retry.Message=="Claude Code 管理员终端需要授权\n请在电脑上确认，再点一次语音","approval instructions survive cleanup and poll");
        }
        using var preparation=new Tab5VoicePreparation(start,CancellationToken.None,()=>now);
        var first=preparation.Snapshot();
        Check(first.State=="recording"&&!first.Ready&&first.Source==""&&first.Text=="","legacy firmware prepares without capturing or showing an old draft");
        now=6000;preparation.Tick();Check(!preparation.Token.IsCancellationRequested,"slow initial setup is not mistaken for a lost poll before acknowledgment");
        preparation.Published();preparation.PermissionWaiting=true;
        Check(preparation.Snapshot().Message.Contains("权限"),"pending permission has a specific status");
        var poll=Json(new{op="poll",voiceId=first.VoiceId,client="claude"});
        Check(!preparation.Matches(Json(new{op="cancel",voiceId=first.VoiceId,client="codex"})),"another client cannot cancel");
        Check(!preparation.Matches(Json(new{op="cancel",voiceId="old",client="claude"})),"stale voice cannot cancel");
        now=10000;Check(preparation.Handle(poll).VoiceId==first.VoiceId,"same take survives permission polling");
        now=14999;preparation.Tick();Check(!preparation.Finished,"poll grants bounded liveness");
        now=15000;preparation.Tick();Check(preparation.Token.IsCancellationRequested&&preparation.Snapshot().State=="cancelled","disconnect stops pending preparation");
        preparation.Complete(first with{State="recording",Ready=true});
        Check(!preparation.Snapshot().Ready,"late completion cannot restart cancelled preparation");
        now=0;using var completed=new Tab5VoicePreparation(start,CancellationToken.None,()=>now);
        completed.Complete(new("other",owner,"dji","recording","ready","",true));
        Check(completed.Snapshot().VoiceId==completed.VoiceId&&completed.Snapshot().Ready,"completed start keeps the published identity");
        now=0;using var deadline=new Tab5VoicePreparation(start,CancellationToken.None,()=>now);
        for(now=1000;now<60000;now+=1000)deadline.Handle(Json(new{op="poll",voiceId=deadline.VoiceId,client="claude"}));
        deadline.Tick();Check(deadline.Finished&&deadline.Token.IsCancellationRequested,"polling cannot extend authorization beyond 60 seconds");
        using var cancelled=new Tab5VoicePreparation(start,CancellationToken.None);
        cancelled.Handle(Json(new{op="cancel",voiceId=cancelled.VoiceId,client="claude"}));
        Check(cancelled.Token.IsCancellationRequested,"device cancellation reaches the waiting operation");
        foreach(string k in new[]{"click","injected","unknown","system","outside","orphan","capture-loss","expired","mixed","keyboard"}){
            var gate=new Focus.ClickGate();
            gate.Begin(300);gate.Begin(500);
            Check(gate.Pending&&!gate.Expired(8299)&&gate.Expired(8300),"bounded independent confirmation");
            uint origin=k switch{"injected"=>2u,"unknown"=>0u,"system"=>4u,_=>1u};
            if(k!="orphan")gate.Pointer(true,k=="keyboard"?1u:2u,origin,true,7200);
            if(k=="capture-loss")gate.Disarm();
            gate.Pointer(false,k=="mixed"?4u:k=="keyboard"?1u:2u,origin,k!="outside",k=="expired"?8300:7400);
            Check(gate.Accepted==(k=="click"),"pointer provenance "+k);
            if(gate.Accepted){
                gate.Pointer(true,2,1,true,7800);gate.Pointer(false,2,1,true,7900);
                Check(!gate.Expired(9599)&&gate.Expired(9600),"one click cannot renew the post-confirmation timeout");
            }
        }
        foreach(bool usb in new[]{false,true}){
            var acquisition=new Focus.Acquisition(800,0,usb);
            foreach(int ms in new[]{350,500,599})
                Check(!acquisition.Due(800+ms)&&!acquisition.Expired(800+ms),"late natural focus still precedes USB");
            Check(!acquisition.RetryWindow(1099)&&acquisition.RetryWindow(1100)==usb&&
                  !acquisition.RetryWindow(1400),"ordinary retry only before the USB offer");
            Check(!acquisition.Expired(2999)&&acquisition.Expired(3000),"ordinary timeout preserved");
            if(usb){
                Check(acquisition.Due(1400),"USB fallback at 600 ms");
                acquisition.UsbOffered(1400);
                Check(!acquisition.Expired(3599)&&acquisition.Expired(3600),"full USB proof and stability budget");
            }else Check(!acquisition.Due(2999)&&acquisition.Due(3000),"non-USB keeps full natural interval");
        }
        var slow=new Focus.Acquisition(3000,0,true);
        Check(!slow.Due(3299)&&slow.Due(3300)&&!slow.RetryWindow(3300),"slow audio prioritizes R9 challenge");
        var policy=new Tab5VoiceStartupFocus.Policy();
        policy.Observe(Tab5VoiceStartupFocus.Owner.Previous,false);
        policy.Observe(Tab5VoiceStartupFocus.Owner.Previous,false);
        Check(!policy.Revoked,"pointer movement without key/button input preserves the explicit take");
        policy.Observe(Tab5VoiceStartupFocus.Owner.PendingPermission,false);
        Check(policy.Waiting&&!policy.Revoked&&!policy.SawPermission,"dimming window waits without claiming permission");
        policy.Observe(Tab5VoiceStartupFocus.Owner.Permission,true);
        Check(policy.Waiting&&!policy.Revoked,"permission window is observed without activating over it");
        policy.Observe(Tab5VoiceStartupFocus.Owner.PendingPermission,true);
        Check(policy.Waiting&&!policy.Revoked&&policy.SawPermission,"blank PickerHost after verified Allow click defers restoration");
        policy.Observe(Tab5VoiceStartupFocus.Owner.Unavailable,true);
        Check(policy.Waiting&&!policy.Revoked,"temporary empty foreground after owned permission must wait");
        policy.Observe(Tab5VoiceStartupFocus.Owner.Previous,true);
        Check(policy.Waiting&&!policy.Revoked,"permission click must be released before recovery");
        policy.Observe(Tab5VoiceStartupFocus.Owner.Previous,false);
        Check(policy.SawPermission&&!policy.Waiting&&!policy.Revoked,"permission click may return to original application");
        policy.Observe(Tab5VoiceStartupFocus.Owner.Draft,false);
        Check(!policy.Revoked,"owned editor can resume the same requested take");
        policy.Observe(Tab5VoiceStartupFocus.Owner.Other,false);
        Check(policy.Revoked,"unrelated editor revokes even without observed input");
        var input=new Tab5VoiceStartupFocus.Policy();input.Observe(Tab5VoiceStartupFocus.Owner.Previous,false);input.Observe(Tab5VoiceStartupFocus.Owner.Previous,true);
        Check(input.Revoked,"user editing original app is not a permission completion");
        var locked=new Tab5VoiceStartupFocus.Policy();locked.Observe(Tab5VoiceStartupFocus.Owner.Unavailable,false);
        Check(locked.Revoked,"unknown or secure desktop cannot be activated");
        var lockAfterPrompt=new Tab5VoiceStartupFocus.Policy();lockAfterPrompt.Observe(Tab5VoiceStartupFocus.Owner.Permission,false);
        for(int i=0;i<81;i++)lockAfterPrompt.Observe(Tab5VoiceStartupFocus.Owner.Unavailable,false);
        Check(lockAfterPrompt.Revoked,"missing foreground after permission cannot wait indefinitely");
        var unconfirmed=new Tab5VoiceStartupFocus.Policy();unconfirmed.Observe(Tab5VoiceStartupFocus.Owner.PendingPermission,false);unconfirmed.Observe(Tab5VoiceStartupFocus.Owner.Previous,false);
        Check(unconfirmed.Revoked,"unverified dimming window cannot authorize focus restoration");
        var dimClick=new Tab5VoiceStartupFocus.Policy();dimClick.Observe(Tab5VoiceStartupFocus.Owner.PendingPermission,true);
        Check(dimClick.Revoked&&dimClick.Reason==Tab5VoiceStartupFocus.StopReason.InputBeforeConsent,"input in unverified dimming window cannot authorize recovery");
        var dimTimeout=new Tab5VoiceStartupFocus.Policy();for(int i=0;i<81;i++)dimTimeout.Observe(Tab5VoiceStartupFocus.Owner.PendingPermission,false);
        Check(dimTimeout.Revoked,"unverified dimming window wait is bounded");
        locked.Observe(Focus.Owner.Draft,false);
        Check(locked.Reason==Focus.StopReason.NoForeground&&locked.Source==Focus.WindowSource.Unknown,
            "a transient gap stays revoked and is not a foreign window");
        Check(policy.Reason==Focus.StopReason.ForeignWindow&&input.Reason==Focus.StopReason.InputChanged,
            "actual desktop changes retain their safety warning");
        uint own=(uint)Environment.ProcessId,other=own+1;
        Check(Focus.Classify(Focus.Owner.Draft,0,0)==Focus.WindowSource.Draft&&
            Focus.Classify(Focus.Owner.Permission,own,0)==Focus.WindowSource.SystemPermission,"recognized owners");
        foreach(var ownerType in new[]{Focus.Owner.Previous,Focus.Owner.Unavailable,Focus.Owner.PendingPermission})
            Check(Focus.Classify(ownerType,own,own)==Focus.WindowSource.Unknown,"unverified source "+ownerType);
        foreach(var (a,b,expected) in new[]{(own,own,Focus.WindowSource.BridgeOther),(other,other,Focus.WindowSource.OtherProcess),
            (0u,other,Focus.WindowSource.Unknown),(own,0u,Focus.WindowSource.Unknown),(other,own,Focus.WindowSource.Unknown)}){
            var sample=new Focus.Policy();
            sample.Observe(Focus.Owner.Other,false,Focus.Phase.AudioOpen,Focus.Classify(Focus.Owner.Other,a,b));
            sample.Observe(Focus.Owner.Draft,false,Focus.Phase.InputMethod,Focus.WindowSource.Draft);
            Check(sample.Revoked&&sample.Reason==Focus.StopReason.ForeignWindow&&sample.Stage==Focus.Phase.AudioOpen&&
                sample.Source==expected,"first rejection immutable "+expected);
        }
        foreach(var reason in Enum.GetValues<Focus.StopReason>().Where(r=>r!=Focus.StopReason.None)){
            var failure=new Focus.Failure(Focus.Phase.AudioOpen,reason,2200,23,false,Focus.WindowSource.Unknown,true,false);
            bool changed=reason is Focus.StopReason.ForeignWindow or Focus.StopReason.InputChanged;
            Check(failure.Message(false)==(changed?"语音准备已停止：电脑输入目标已变化":"语音准备未完成，草稿输入框未就绪，请重试")&&
                failure.Message(true).Contains(changed?"target changed":"draft field"),"localized failure "+reason);
            Check(failure.Diagnostic==$"VOICE_PREPARE phase=audio-open permissionObserved=False restored=False reason={reason} elapsedMs=2200 attempts=23 windowSource=Unknown visible=True draftForeground=False editorFocused=False",
                "only bounded diagnostics "+reason);
        }
        var ime=new Focus.Failure(Focus.Phase.InputMethod,Focus.StopReason.FocusTimeout,2201,22,false,Focus.WindowSource.Draft,true,false);
        Check(ime.Diagnostic.Contains("phase=input-method")&&ime.Diagnostic.EndsWith("draftForeground=True editorFocused=False"),
            "a foreground draft may still lack editor focus");
        using(var failed=new Tab5VoicePreparation(start,CancellationToken.None,()=>now)){
            failed.Complete(new("",owner,"","error",ime.Message(false),""));
            Check(failed.Snapshot() is {State:"error",Ready:false,CanInsert:false,Text:""}&&failed.Snapshot().Message==ime.Message(false),
                "legacy error response cannot start recording or insert text");
        }
        Check(Tab5VoiceStartupFocus.PermissionProcess(@"C:\Windows\System32\RuntimeBroker.exe",@"C:\Windows"),"protected Windows permission host recognized");
        Check(!Tab5VoiceStartupFocus.PermissionProcess(@"C:\Temp\RuntimeBroker.exe",@"C:\Windows"),"lookalike executable not trusted");
        Check(!Tab5VoiceStartupFocus.PermissionProcess(@"C:\Windows\System32\notepad.exe",@"C:\Windows"),"ordinary application not a permission host");
        string picker=@"C:\Windows\System32\PickerHost.exe",win=@"C:\Windows";string[] names=["AIBotBridge"];
        Check(Tab5VoiceStartupFocus.PendingMicrophonePicker(picker,win,"Shell_SystemDim")&&
            Tab5VoiceStartupFocus.PendingMicrophonePicker(picker,win,"Shell_SystemDialog")&&
            !Tab5VoiceStartupFocus.PendingMicrophonePicker(@"C:\Temp\PickerHost.exe",win,"Shell_SystemDialog"),
            "blank protected picker surfaces allow bounded waiting only");
        Check(Tab5VoiceStartupFocus.OwnedMicrophonePicker(picker,win,"Shell_SystemDialog","允许 AIBotBridge 访问你的麦克风?",names),"observed system microphone prompt recognized");
        Check(!Tab5VoiceStartupFocus.OwnedMicrophonePicker(picker,win,"Shell_SystemDialog","允许 OtherApp 访问你的麦克风?",names),"another app microphone prompt not trusted");
        Check(!Tab5VoiceStartupFocus.OwnedMicrophonePicker(picker,win,"Shell_SystemDialog","允许 AIBotBridge 访问你的位置?",names),"another capability not treated as this authorization");
        Check(!Tab5VoiceStartupFocus.OwnedMicrophonePicker(picker,win,"OtherClass","允许 AIBotBridge 访问你的麦克风?",names),"unrelated picker window not trusted");
        Check(!Tab5VoiceStartupFocus.OwnedMicrophonePicker(@"C:\Temp\PickerHost.exe",win,"Shell_SystemDialog","允许 AIBotBridge 访问你的麦克风?",names),"untrusted picker executable rejected");
        using(var began=new ManualResetEventSlim())using(var finish=new ManualResetEventSlim())using(var cancel=new CancellationTokenSource()){
            var work=Tab5VoicePreparation.RunAudioAsync(()=>{began.Set();finish.Wait();return "opened";},cancel.Token);
            Check(began.Wait(TimeSpan.FromSeconds(3)),"audio open did not run in background");cancel.Cancel();
            Check(!work.IsCompleted,"cancel abandoned a still-running audio open");finish.Set();bool cancelledWork=false;
            try{work.GetAwaiter().GetResult();}catch(OperationCanceledException){cancelledWork=true;}
            Check(cancelledWork,"cancelled audio preparation could continue to recognition");
        }
        // Only synthetic state and clocks. No HWND, audio device, IME or user data.
        foreach(int delay in new[]{200,3000,5000}){
            for(int i=0;i<25;i++){
                var registration=new object();
                long ms=0;
                using var take=new Tab5VoicePreparation(start,CancellationToken.None,()=>ms,registration);
                var guard=new Focus.Policy();
                if(i<5)guard.Observe(Focus.Owner.Previous,false);
                else guard.Observe(Focus.Owner.Draft,false);
                var stable=new Focus.Stability();
                take.Published();
                while(ms<delay){
                    Check(take.SameStart(start,registration)&&!take.SameStart(start,new object()),"only the same paired start can join");
                    Check(!take.SameStart(Json(new{op="start",taskId=owner,client="claude",source="tab5"}),registration),"cannot join a different source");
                    var heartbeat=Json(new{op="poll",voiceId=take.VoiceId,client="claude"});
                    Check(!take.Matches(heartbeat,new object())&&!take.Matches(Json(new{op="poll",taskId="changed",voiceId=take.VoiceId,client="claude"}),registration),"binding and task must match");
                    var reply=take.Handle(heartbeat,registration);
                    Check(!reply.Ready&&reply.Source==""&&!reply.CanInsert&&!take.Finished,"no PCM route during resource preparation");
                    ms+=Math.Min(500,delay-ms);
                }
                guard.Observe(Focus.Owner.Draft,false);
                Check(!stable.Ready(ms,guard.Interruptions,true),"first focus is not stable");
                guard.Observe(Focus.Owner.Unavailable,false,interactiveGap:true);
                Check(guard.Waiting&&!guard.Revoked,"transient gap only waits");
                guard.Observe(Focus.Owner.Draft,false);
                Check(!stable.Ready(ms+350,guard.Interruptions,true),"gap resets the entire interval");
                guard.LostFocus();
                Check(!stable.Ready(ms+400,guard.Interruptions,true)&&!stable.Ready(ms+749,guard.Interruptions,true)
                    &&stable.Ready(ms+750,guard.Interruptions,true),"350 ms on the same control after child focus loss");
                int starts=0;
                Parallel.For(0,8,_=>{if(take.TryCommit(!guard.Revoked&&!guard.Waiting))Interlocked.Increment(ref starts);});
                Check(starts==1,"coalesced requests commit only once");
            }
        }
        object paired=new();
        using(var firstTake=new Tab5VoicePreparation(start,CancellationToken.None,binding:paired)){
            var changed=Json(new{op="start",client="claude",taskId=Guid.NewGuid().ToString()});
            Check(!firstTake.Superseded(changed,new object())&&firstTake.Superseded(changed,paired),"only current pair can supersede");
            firstTake.Cancel("changed");
            Check(!firstTake.TryCommit(true),"no activation on superseded take");
        }
        var click=new Focus.Policy();click.Observe(Focus.Owner.Previous,false);
        click.Observe(Focus.Owner.Draft,true,deliberateClick:true);
        Check(click.Waiting&&!click.Revoked,"wait for prompt click release");
        click.Observe(Focus.Owner.Draft,false);
        Check(!click.Waiting&&!click.Revoked,"original draft only");
        click.Observe(Focus.Owner.Previous,false);
        Check(click.Revoked,"switch back to previous revokes after draft activation");
        var longGap=new Focus.Policy();longGap.Observe(Focus.Owner.Previous,false);
        for(int i=0;i<81;i++)longGap.Observe(Focus.Owner.Unavailable,false,interactiveGap:true);
        Check(longGap.Revoked,"no indefinite passive gap");
        foreach(var interruption in new[]{Focus.Owner.Other,Focus.Owner.Unavailable,Focus.Owner.Draft}){
            var guard=new Focus.Policy();guard.Observe(Focus.Owner.Draft,false);
            guard.Observe(interruption,interruption==Focus.Owner.Draft);
            guard.Observe(Focus.Owner.Draft,false);
            Check(guard.Revoked,"foreign, noninteractive or typing cannot return");
        }
        using(var denied=new Tab5VoicePreparation(start,CancellationToken.None)){
            Check(!denied.TryCommit(false),"destroyed editor, denied resource or invalid target cannot commit");
            denied.Cancel("cancel");
            Check(!denied.TryCommit(true),"cancel cannot be revived");
        }
        Console.WriteLine($"TAB5_VOICE_PREPARATION_OK checks={checks} same_take; cancel; disconnect; permission; foreign_input; protected_identity (synthetic)");
    }
}
