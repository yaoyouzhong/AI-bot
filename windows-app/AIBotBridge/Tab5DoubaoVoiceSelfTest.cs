namespace AIBotBridge;

internal static class Tab5DoubaoVoiceSelfTest
{
    internal static void Run() {
        Task.Run(CheckIdleObservation).GetAwaiter().GetResult();
        CheckIdleAfterFocusLoss();
        // Even if the editor looks focused again, an interrupted binding is not reusable.
        foreach(bool changed in new[]{true,false}){
            bool current=true;int writes=0,showsSeen=0,queries=0;
            var guarded=new Tab5DoubaoVoice(op=>{
                if(op==Tab5DoubaoVoice.Query){if(++queries==1)current=!changed;return writes;}
                if(op==Tab5DoubaoVoice.StartCapture){writes++;return 0;}
                if(op==Tab5DoubaoVoice.ShowCapture){showsSeen++;return 0;}
                throw new Exception("unexpected control");
            },()=>true);
            Check(guarded.Start(()=>current)==!changed&&writes==(changed?0:1)&&showsSeen==writes);
        }
        foreach(int observed in new[]{1,-1}){
            bool intact=true;int controls=0,reply=0;
            var interrupted=new Tab5DoubaoVoice(op=>{
                if(op==Tab5DoubaoVoice.Query)return reply;
                if(op!=Tab5DoubaoVoice.StartCapture)throw new Exception("unowned capture control");
                controls++;intact=false;reply=observed;return 0;
            },()=>true); // instantaneous focus returned, but the original interval was lost
            try{interrupted.Start(()=>intact);throw new Exception("binding loss ignored");}
            catch(InvalidOperationException){}
            Check(controls==1&&!interrupted.Stop()&&!interrupted.CanRestoreFocus&&!interrupted.CaptureStopped);
            reply=0;Check(interrupted.CaptureStopped);
        }
        CheckOwnedStopAfterFocusLoss();
        Tab5DoubaoMicrophoneSelfTest.RunAsync().GetAwaiter().GetResult();
        static void Check(bool value){if(!value)throw new InvalidOperationException("Doubao control state test failed");}
        int state=0,starts=0,stops=0,shows=0;bool focus=true,queryLost=false,rejectStart=false;
        int Send(int message) {
            if(message==Tab5DoubaoVoice.Query)return queryLost&&starts>0?-1:state;
            if(message==Tab5DoubaoVoice.StartCapture){starts++;if(rejectStart)return -1;state=1;return 0;}
            if(message==Tab5DoubaoVoice.StopCapture){stops++;state=3;return 0;}
            if(message==Tab5DoubaoVoice.ShowCapture){Check(starts>0&&(state&1)!=0);shows++;return 0;}
            throw new InvalidOperationException("Unexpected IME command");
        }
        var voice=new Tab5DoubaoVoice(Send,()=>focus);
        state=1;Check(!voice.CanRestoreFocus);state=0; // never reclaim an unowned take
        focus=false;Check(!voice.Start()&&starts==0);focus=true;
        foreach(int existing in new[]{1,2,4,8,16,19,32,64,-1}) {
            state=existing;
            Check(!voice.IsIdle);
            try{voice.Start();throw new Exception("Must refuse busy/unknown IME state");}catch(InvalidOperationException){}
            Check(starts==0&&stops==0);
        }
        state=0;Check(voice.Start()&&starts==1&&shows==1);
        focus=false;Check(voice.CanRestoreFocus&&starts==1&&stops==0);
        queryLost=true;Check(!voice.CanRestoreFocus);queryLost=false;
        state=0;Check(!voice.CanRestoreFocus);state=1;
        focus=false;Check(!voice.Stop()&&stops==0);focus=true;
        Check(voice.Stop()&&stops==1);Check(!voice.Stop()&&stops==1); // never turn a duplicate stop into a start
        Check(!voice.CanRestoreFocus); // pending stop must not reclaim focus
        Check(!voice.CaptureStopped);state=2;Check(!voice.CaptureStopped);
        state=0;Check(voice.CaptureStopped); // delayed native worker confirmation
        state=0;Check(voice.Start());state=0;Check(voice.Stop()&&stops==1); // user already stopped
        state=0;rejectStart=true;
        try{voice.Start();throw new Exception("Rejected start reported ready");}catch(InvalidOperationException){}
        rejectStart=false;queryLost=true;state=0;starts=0;
        try{voice.Start();throw new Exception("Negative query reported ready");}catch(InvalidOperationException){}
        Check(stops==2&&state==3); // accepted start, lost confirmation: one explicit cleanup
        queryLost=false;state=0;Check(voice.Start());focus=false;state=2;
        Check(!voice.CaptureStopped);state=0;
        Check(voice.CaptureStopped&&stops==2); // external stop observed without toggling or stealing focus
        state=1;focus=false;Check(!voice.Stop()&&stops==2); // no ownership: never stop somebody else's capture
        Console.WriteLine("TAB5_DOUBAO_CONTROL_OK focus, occupied/unknown state, explicit start/stop, duplicate stop and uncertain-start cleanup; synthetic only");
    }
    private static void CheckIdleAfterFocusLoss() {
        int state=0,stops=0;bool focus=true;
        int Send(int command) {
            if(command==Tab5DoubaoVoice.Query)return state;
            if(command==Tab5DoubaoVoice.StartCapture){state=1;return 0;}
            if(command==Tab5DoubaoVoice.ShowCapture)return 0;
            if(command==Tab5DoubaoVoice.StopCapture){stops++;state=0;return 0;}
            throw new InvalidOperationException("Unexpected command");
        }
        var voice=new Tab5DoubaoVoice(Send,()=>focus);voice.Start();
        // A focus transition may make the IME stop itself before our timer runs.
        focus=false;state=0;
        if(!voice.Stop()||!voice.CaptureStopped||stops!=0)
            throw new InvalidOperationException("DOUBAO_IDLE_FOCUS_REGRESSION: acknowledged idle must complete without focus or another stop command");
    }
    private static void CheckOwnedStopAfterFocusLoss() {
        foreach(bool unchanged in new[]{true,false}) {
            int state=0,stops=0;bool focus=true;
            int Send(int command) {
                if(command==Tab5DoubaoVoice.Query)return state;
                if(command==Tab5DoubaoVoice.StartCapture){state=1;return 0;}
                if(command==Tab5DoubaoVoice.ShowCapture)return 0;
                if(command==Tab5DoubaoVoice.StopCapture){stops++;state=2;return 0;}
                throw new InvalidOperationException("Unexpected command");
            }
            var voice=new Tab5DoubaoVoice(Send,()=>focus,()=>unchanged);
            if(voice.Stop()||stops!=0)throw new InvalidOperationException("Unowned capture was stopped");
            voice.Start();focus=false;
            if(voice.Stop()!=unchanged||stops!=(unchanged?1:0))throw new InvalidOperationException("Owned stop did not respect desktop input boundary");
            if(unchanged) {
                if(voice.Stop()||stops!=1||voice.CaptureStopped)throw new InvalidOperationException("Duplicate stop or premature completion");
                state=0;if(!voice.CaptureStopped)throw new InvalidOperationException("Final idle not observed");
            }
        }
    }
    private static async Task CheckIdleObservation(){
        foreach(string scenario in new[]{"off","idle","late","other","error","throw","cancel","changed","focus","worker","inflight","missed","timeout","success","rejected"}){
            using var cancel=new CancellationTokenSource();
            long now=0;bool bound=true,focused=true;
            List<long> reads=[];List<string> log=[];
            int starts=0,shows=0;
            var probe=new Tab5DoubaoVoice.IdleProbe(()=>scenario!="worker");
            int Call(int op){
                if(op==Tab5DoubaoVoice.StartCapture){starts++;return scenario=="rejected"?-1:0;}
                if(op==Tab5DoubaoVoice.ShowCapture){shows++;return 0;}
                if(op!=Tab5DoubaoVoice.Query)throw new Exception("unexpected stop or other command");
                if(starts==0)return 0;
                reads.Add(now);
                if(scenario=="success")return 1;
                if(now==0)return 0;
                if(scenario=="inflight"){bound=false;return 1;}
                if(scenario=="throw")throw new IOException("synthetic-only");
                if(scenario=="timeout")throw new TimeoutException();
                return scenario switch{"late" when now>=150=>1,"other"=>2,"error"=>-1,_=>0};
            }
            Task Wait(int ms,CancellationToken token){
                now+=ms;
                if(scenario=="cancel")cancel.Cancel();
                if(scenario=="changed")bound=false;
                if(scenario=="focus")focused=false;
                if(scenario=="missed")now+=100;
                return Task.CompletedTask;
            }
            var voice=new Tab5DoubaoVoice(Call,()=>focused);
            bool started=false;
            try{started=voice.Start(()=>bound,scenario=="off"?null:probe);}
            catch(InvalidOperationException e)when(e.Message.StartsWith("豆包未确认开始录音",StringComparison.Ordinal)){}
            // The real timestamp at Arm is the origin of the synthetic clock.
            long zero=probe.Origin;
            await probe.ObserveAsync(cancel.Token,()=>zero+now,Wait,log.Add);
            await probe.ObserveAsync(cancel.Token,()=>zero+now,Wait,log.Add);
            string expected=scenario switch{
                "idle"=>"idle","late"=>"late-active","other"=>"late-other","error" or "throw"=>"query-error",
                "cancel" or "changed" or "focus" or "inflight"=>"interrupted","worker"=>"skipped",
                "missed"=>"missed","timeout"=>"timeout",_=>""};
            long[] expectedReads=scenario switch{
                "idle"=>[0,50,150,350],"late"=>[0,50,150],"other" or "error" or "throw" or "timeout" or "inflight"=>[0,50],_=>[0]};
            if(!reads.SequenceEqual(expectedReads)||starts!=1||started!=(scenario=="success")||shows!=(started?1:0)||
                probe.Pending||!started&&(voice.LastState!=0||voice.Stop()||!voice.CaptureStopped)||
                log.Count!=(expected==""?0:scenario=="idle"?4:scenario=="late"?3:2)||
                log.Count>0&&(!log[^1].EndsWith("state="+expected,StringComparison.Ordinal)||log.Any(x=>x.Contains("synthetic-only"))))
                throw new Exception("Doubao idle probe "+scenario+" failed");
        }
        Console.WriteLine("TAB5_DOUBAO_IDLE_PROBE_OK synthetic=15");
    }
}
