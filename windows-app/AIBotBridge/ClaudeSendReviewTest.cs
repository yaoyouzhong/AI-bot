using System.IO.Pipes;
using System.Drawing.Imaging;
using static AIBotBridge.ClaudeSendReview;

namespace AIBotBridge;

internal static class ClaudeSendReviewTest
{
    static Offer Sample()=>new(Guid.NewGuid(),Guid.Parse("9c137d07-2425-4c3d-ae5c-763bc7461092"),2345,new string('A',64),
        "请检查这条演示消息的排版。", "zh-CN",Environment.TickCount64+60000,new(4321,123456));
    internal static async Task RunAsync(){
        int checks=0;
        void Check(bool ok){if(!ok)throw new InvalidOperationException("Review check "+checks);checks++;}
        var sample=Sample();
        var another=sample with{Session=Guid.NewGuid(),Pid=6543,Terminal=new Shell(777,4321)};
        Check(FocusBinding([],b=>true)==null);
        Check(FocusBinding([sample],b=>false)==null);
        Check(FocusBinding([another,sample],b=>b.Terminal==sample.Terminal)==sample);
        Check(FocusBinding([sample,another],b=>true)==null);
        var ordinaryOwner=new object();var paired=new object();
        Check(!Matches(ordinaryOwner,paired,"a",sample,ordinaryOwner,paired,"b",sample));
        Check(!Matches(ordinaryOwner,paired,"a",sample,ordinaryOwner,new object(),"a",sample));
        Check(!Matches(ordinaryOwner,paired,"a",sample,ordinaryOwner,paired,"a",another));
        string[] rows=["──────────",">\u00a0        ","──────────","status","auto mode (shift+tab to cycle)"];
        bool Mode(bool ordinary=true,int x=2,string text="")=>ClaudePromptBindings.ModePrompt(i=>rows[i],0,4,1,x,text,false,ordinary);
        Check(Mode()&&!Mode(false)&&!Mode(x:3));
        rows[1]="> ";Check(!Mode());
        rows[1]=">\u00a0草稿";Check(!Mode()&&Mode(x:6,text:"草稿"));
        rows[4]="auto mode";Check(!Mode(x:6,text:"草稿"));
        rows[4]="auto mode (shift+tab to cycle)";rows[3]="Enter to confirm";Check(!Mode(x:6,text:"草稿"));
        rows[3]="status";rows[1]="❯ ";Check(Mode(false));
        string channel=Guid.NewGuid().ToString("N");
        var joint=Joint(channel,sample);
        Check(ClaudeNativeTerminal.BindingLevelMatches(false,0x2000,0x2000,0x2000));
        Check(ClaudeNativeTerminal.BindingLevelMatches(true,0x3000,0x3000,0x3000));
        Check(!ClaudeNativeTerminal.BindingLevelMatches(false,0x2000,0x3000,0x3000));
        Check(!ClaudeNativeTerminal.BindingLevelMatches(false,0x2000,0x2000,0x3000));
        Check(!ClaudeNativeTerminal.BindingLevelMatches(true,0x3000,0x2000,0x2000));
        Check(!ClaudeNativeTerminal.BindingLevelMatches(false,0x3000,0x3000,0x3000));
        // A voice-first worker binds the joint grant before receiving
        // keyboard requests. An audio acknowledgement alone grants nothing.
        using(var timeout=new CancellationTokenSource(8000)){
            var name="AI-bot-focus-test-"+Guid.NewGuid().ToString("N");
            using var server=new NamedPipeServerStream(name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
            using var client=new NamedPipeClientStream(".",name,PipeDirection.InOut,PipeOptions.Asynchronous);
            var token=timeout.Token;
            await Task.WhenAll(server.WaitForConnectionAsync(token),client.ConnectAsync(token));
            var voiceFirst=new SessionConsent();
            int decisions=0;
            Check(!voiceFirst.Approve(sample,Environment.TickCount64));
            Check(!voiceFirst.Bind(joint,"wrong",Environment.TickCount64,()=>true));
            Check(!voiceFirst.Bind(joint with{Scope=""},channel,Environment.TickCount64,()=>true));
            Check(!voiceFirst.Bind(joint,channel,joint.Deadline,()=>true));
            Check(voiceFirst.Bind(joint,channel,Environment.TickCount64,()=>{decisions++;return true;}));
            Check(!voiceFirst.Bind(joint,channel,Environment.TickCount64,()=>true));
            foreach(string mode in new[]{"ok","lost","wrong","revoked","late","cancel","again"}){
                long now=Environment.TickCount64;
                using var listener=Tab5VoiceUsbFocus.Remote();
                var gate=listener.Gate;
                var arm=new VoiceArm(gate.Nonce,sample.Session,sample.Pid,sample.Terminal,"COM9",123,now);
                Check(AcceptVoice(arm,null,now)&&AcceptVoice(arm,sample.Terminal,now+1649));
                Check(!AcceptVoice(arm,new(4321,123457),now)&&!AcceptVoice(arm,null,now+1650));
                Check(!AcceptVoice(arm with{Port="COM9/1"},null,now)&&!AcceptVoice(arm with{Focus=""},null,now));
                bool active=true;
                var exchange=ExchangeFocusAsync(server,arm,gate,()=>active);
                var received=await TightVncElevation.ReadAsync<VoiceArm>(client,token);
                Check(received==arm&&gate.Advertise(now)==null);
                await TightVncElevation.WriteAsync(client,true,token);
                while(System.Threading.Volatile.Read(ref gate.Pending))await Task.Delay(1,token);
                Check(gate.Advertise(Environment.TickCount64)==arm.Focus);
                if(mode=="cancel")listener.Dispose();else gate.Ack(arm.Focus);
                var ack=await TightVncElevation.ReadAsync<VoiceAck>(client,token);
                Check(ack.Focus==arm.Focus&&(ack.Advertised==0)==(mode=="cancel"));
                Check(!gate.Complete(Environment.TickCount64));
                active=mode!="revoked";
                if(mode=="late")gate.Reject();
                await TightVncElevation.WriteAsync(client,new VoiceReceipt(mode=="wrong"?"other":arm.Focus,mode!="lost",false),token);
                Check(await exchange==(mode!="wrong"));
                Check(gate.Complete(Environment.TickCount64)==(mode is "ok" or "again"));
                Check(voiceFirst.Binding==sample.Terminal);
            }
            Check(voiceFirst.Approve(sample,Environment.TickCount64)&&decisions==1);
            Check(voiceFirst.Approve(sample with {Request=Guid.NewGuid()},Environment.TickCount64)&&decisions==1);
            Check(!voiceFirst.Approve(sample,Environment.TickCount64));
        }
        Check(Eligible(0x2000,0x3000,true,true,true));
        Check(!Eligible(0x2000,0x3000,false,true,true)); Check(!Eligible(0x2000,0x3000,true,false,true));
        Check(!Eligible(0x2000,0x3000,true,true,false)); Check(!Eligible(0x2000,0x4000,true,true,true));
        Check(!Eligible(0x3000,0x3000,true,true,true));Check(!Eligible(0x2000,0x2000,true,true,true));
        Check(SameTerminal(sample,sample with {Request=Guid.NewGuid(),Text="next message"}));
        Check(SameTerminal(sample,sample with {Session=Guid.NewGuid()}));
        Check(!SameTerminal(sample,sample with {Terminal=new(4322,123456)}));
        Check(!SameTerminal(sample,sample with {Terminal=new(4321,999999)}));
        object owner=new(),registration=new();
        var next=sample with{Request=Guid.NewGuid(),Text="next"};
        Check(Matches(owner,registration,"a",sample,owner,registration,"a",next));
        Check(!Matches(owner,registration,"a",sample,new object(),registration,"a",next));
        Check(!Matches(owner,registration,"a",sample,owner,new object(),"a",next));
        Check(!Matches(owner,registration,"a",sample,owner,registration,"b",next));
        int prompts=0;
        bool Approve(){prompts++;return true;}
        var consent=new SessionConsent();
        Check(consent.Bind(joint,channel,Environment.TickCount64,Approve));
        Check(consent.Approve(sample,Environment.TickCount64));
        Check(consent.Binding==sample.Terminal);
        Check(consent.Approve(next,Environment.TickCount64)&&prompts==1);
        Check(!consent.Approve(next,Environment.TickCount64));
        Check(consent.Approve(next with{Request=Guid.NewGuid(),Pid=42,Session=Guid.NewGuid(),Scope=new string('C',64)},Environment.TickCount64)&&prompts==1);
        Check(!consent.Approve(next with{Request=Guid.NewGuid(),Terminal=new(1234,123456)},Environment.TickCount64));
        Check(!consent.Approve(next with{Request=Guid.NewGuid(),Terminal=new(4321,123457)},Environment.TickCount64));
        Check(!consent.Approve(next with{Request=Guid.NewGuid()},next.Deadline)&&prompts==1);
        var restarted=new SessionConsent();
        Check(!restarted.Approve(next,Environment.TickCount64));
        Check(restarted.Bind(joint,channel,Environment.TickCount64,Approve)&&restarted.Approve(next,Environment.TickCount64)&&prompts==2);
        var declined=new SessionConsent();
        Check(!declined.Bind(joint,channel,Environment.TickCount64,()=>false)&&declined.Binding==null);
        Check(!declined.Approve(sample,Environment.TickCount64));
        Check(Valid(sample,Environment.TickCount64));Check(!Valid(sample,sample.Deadline));
        Check(!Valid(sample with{Session=Guid.Empty},Environment.TickCount64));
        Check(!Valid(sample with{Scope="other"},Environment.TickCount64));
        foreach(var s in new[]{""," /help","!echo","x\r","x\u202ey",new string('a',2001)})Check(!Plain("send",s,0));
        Check(!Plain("steer","example",0));Check(!Plain("interrupt","example",0));Check(!Plain("send","example",1));
        // Two different Claude CLI processes in one live shell use one channel
        // and one decision. Each request still needs its own journal + receipt.
        using(var batch=new CancellationTokenSource(5000)){
            var name="AI-bot-review-batch-"+Guid.NewGuid().ToString("N");
            using var server=new NamedPipeServerStream(name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
            using var client=new NamedPipeClientStream(".",name,PipeDirection.InOut,PipeOptions.Asynchronous);
            var token=batch.Token;
            await Task.WhenAll(server.WaitForConnectionAsync(token),client.ConnectAsync(token));
            var decisions=new SessionConsent();
            int approvals=0,dispatches=0;
            var readScope=TightVncElevation.ReadAsync<JointRequest>(client,token);
            await TightVncElevation.WriteAsync(server,joint,token);
            var scope=await readScope;
            Check(decisions.Bind(scope,channel,Environment.TickCount64,()=>{approvals++;return scope==joint;}));
            foreach(var item in new[]{sample,next with{Pid=529,Scope=new string('E',64),Session=Guid.NewGuid()}}){
                var user=Guid.NewGuid();
                var response=Exchange(server,item,()=>true,()=>dispatches++,id=>id==user,token);
                var offer=await TightVncElevation.ReadAsync<Offer>(client,token);
                Check(decisions.Approve(offer,Environment.TickCount64));
                foreach(var phase in new[]{"check","check","dispatch","check"}){
                    await TightVncElevation.WriteAsync(client,new Step(phase),token);
                    Check(await TightVncElevation.ReadAsync<bool>(client,token));
                }
                await TightVncElevation.WriteAsync(client,new Step("finished",new(true,true,user,"")),token);
                Check((await response).Delivered);
            }
            Check(approvals==1&&dispatches==2);
        }
        foreach(string scenario in new[]{"decline","revoked","ok","unknown","duplicate","fake","lost","late","wrong"}) {
            using var limit=new CancellationTokenSource(5000);
            var token=limit.Token;
            string name="AI-bot-review-synthetic-"+Guid.NewGuid().ToString("N");
            using var server=new NamedPipeServerStream(name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
            using var client=new NamedPipeClientStream(".",name,PipeDirection.InOut,PipeOptions.Asynchronous);
            await Task.WhenAll(server.WaitForConnectionAsync(token),client.ConnectAsync(token));
            int writes=0;var expected=Guid.NewGuid(); bool allowed=scenario!="revoked";
            var pending=Exchange(server,sample,()=>allowed,()=>writes++,id=>id==expected,token);
            var received=await TightVncElevation.ReadAsync<Offer>(client,token);
            Check(received==sample);
            if(scenario=="decline")await TightVncElevation.WriteAsync(client,new Step("finished",Declined()),token);
            else if(scenario=="fake")await TightVncElevation.WriteAsync(client,new Step("finished",new(true,true,expected,"")),token);
            else if(scenario=="wrong")await TightVncElevation.WriteAsync(client,new Step("different"),token);
            else {
                await TightVncElevation.WriteAsync(client,new Step("dispatch"),token);
                Check(await TightVncElevation.ReadAsync<bool>(client,token)==allowed);
                if(scenario=="duplicate")await TightVncElevation.WriteAsync(client,new Step("dispatch"),token);
                if(scenario=="lost")client.Dispose();
                if(scenario=="late"){allowed=false;await TightVncElevation.WriteAsync(client,new Step("check"),token);Check(!await TightVncElevation.ReadAsync<bool>(client,token));}
                if(scenario is "unknown" or "ok")
                    await TightVncElevation.WriteAsync(client,new Step("finished",new(true,true,scenario=="ok"?expected:Guid.NewGuid(),"")),token);
            }
            var result=await pending;
            Check(result.Delivered==(scenario=="ok"));
            Check(writes==(scenario is "decline" or "revoked" or "wrong" or "fake"?0:1));
            if(!result.Delivered)Check(result.Error==(writes!=0?"delivery_unknown":scenario switch {
                "decline"=>"message_cancelled","revoked"=>"composer_changed",_=>"native_session_unavailable"}));
        }
        foreach(var (detail,category) in new[]{("native_console_prompt_unconfirmed",Failure.Terminal),
            ("Claude history unavailable",Failure.History),("fixture private text",Failure.None)}){
            var step=Finished(new(false,false,null,"native_session_unavailable"){FailureStage=detail});
            string json=System.Text.Json.JsonSerializer.Serialize(step);
            Check(!json.Contains(detail)&&System.Text.Json.JsonSerializer.Deserialize<Step>(json)?.Category==category);
        }
        // Simulated UAC handoff and product consent. Only in-memory fixtures
        // and a private pipe. No desktop, application launch or real input.
        foreach(string mode in new[]{"stable","busy","lock-once","locked","changed","denied","expired","unavailable","dispatch-failed","lost-receipt"}){
            using var limit=new CancellationTokenSource(5000);
            var token=limit.Token;
            string name="AI-bot-review-handoff-"+Guid.NewGuid().ToString("N");
            using var server=new NamedPipeServerStream(name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
            using var client=new NamedPipeClientStream(".",name,PipeDirection.InOut,PipeOptions.Asynchronous);
            await Task.WhenAll(server.WaitForConnectionAsync(token),client.ConnectAsync(token));
            int reads=0,dispatches=0,types=0,submits=0,decisions=0;
            var consentForTake=new SessionConsent();
            var user=Guid.NewGuid();
            bool Current(){
                reads++;
                if((reads==2&&mode is ("busy" or "changed"))||(reads>=2&&mode=="locked"))
                    throw new IOException("synthetic sharing violation",unchecked((int)0x80070020));
                if(reads==2&&mode=="lock-once")throw new IOException("synthetic file lock",unchecked((int)0x80070021));
                if(reads==2&&mode=="unavailable")throw new IOException("Claude history unavailable");
                return mode!="changed"||reads<3;
            }
            void Dispatch(){
                dispatches++;
                if(mode=="dispatch-failed")throw new IOException("synthetic sharing violation",unchecked((int)0x80070020));
            }
            var response=Exchange(server,sample,Current,Dispatch,id=>id==user,token);
            var received=await TightVncElevation.ReadAsync<Offer>(client,token);
            async Task<bool> Permit(string phase){
                await TightVncElevation.WriteAsync(client,new Step(phase),token);
                var reply=TightVncElevation.ReadAsync<bool>(client,token);
                if(await Task.WhenAny(response,reply)==response&&!reply.IsCompleted){server.Dispose();try{await reply;}catch(IOException){}return false;}
                return await reply;
            }
            Check(await Permit("check"));
            if(!consentForTake.Bind(joint,channel,mode=="expired"?received.Deadline:Environment.TickCount64,()=>{decisions++;return mode!="denied";})||
               !consentForTake.Approve(received,Environment.TickCount64))
                await TightVncElevation.WriteAsync(client,Finished(NotApproved(mode=="denied",mode=="expired")),token);
            else if(await Permit("check")){
                var calls=new ClaudeNativeSend.Calls(
                    ()=>new(received.Session,received.Scope,"fixture",types==0?"":received.Text,types==0,true,types>0),
                    ()=>received.Scope,_=>types++,()=>submits++,
                    ()=>submits==0?new([],false,[],[]):new([],false,[user.ToString()],new(){[user.ToString()]=ClaudeNativeContent.Digest(received.Text)}),
                    ()=>Permit("check").GetAwaiter().GetResult(),
                    ()=>{if(!Permit("dispatch").GetAwaiter().GetResult())throw new IOException("fixture unavailable");},
                    _=>Task.CompletedTask);
                var sent=await Task.Run(()=>ClaudeNativeSend.SendAsync(calls,received.Text,token),token);
                if(mode=="lost-receipt")client.Dispose();
                else if(!response.IsCompleted)await TightVncElevation.WriteAsync(client,Finished(sent),token);
            }
            var actual=await response;
            bool entered=mode is "stable" or "busy" or "lock-once" or "lost-receipt";
            Check(actual.Delivered==(entered&&mode!="lost-receipt"));
            Check(dispatches==(entered||mode=="dispatch-failed"?1:0)&&types==(entered?1:0)&&submits==types);
            Check(decisions==(mode=="expired"?0:1));
            if(mode!="expired")Check(!consentForTake.Approve(received,Environment.TickCount64));
            if(mode=="denied")Check(actual.Error=="message_cancelled");
            if(mode=="expired")Check(actual.FailureStage=="review_expired");
            if(mode=="changed")Check(actual.Error=="composer_changed");
            if(mode is "unavailable" or "locked")Check(actual.FailureStage=="review_check");
            if(mode=="dispatch-failed")Check(actual.FailureStage=="review_dispatch");
            if(mode=="lost-receipt")Check(actual.Error=="delivery_unknown"&&actual.SubmitAttempted);
            if(mode is "locked" or "changed")Check(reads==3);
        }
        // Cancellation after a read collision must close this offer before dispatch.
        using(var deadline=new CancellationTokenSource(5000)){
            var name="AI-bot-review-cancel-"+Guid.NewGuid().ToString("N");
            using var server=new NamedPipeServerStream(name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
            using var client=new NamedPipeClientStream(".",name,PipeDirection.InOut,PipeOptions.Asynchronous);
            await Task.WhenAll(server.WaitForConnectionAsync(deadline.Token),client.ConnectAsync(deadline.Token));
            using var revoked=CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
            int checksBeforeCancel=0,dispatched=0;
            var response=Exchange(server,sample,()=>{
                checksBeforeCancel++;revoked.CancelAfter(10);
                throw new IOException("synthetic file lock",unchecked((int)0x80070021));
            },()=>dispatched++,_=>false,revoked.Token);
            _=await TightVncElevation.ReadAsync<Offer>(client,deadline.Token);
            await TightVncElevation.WriteAsync(client,new Step("dispatch"),deadline.Token);
            Check((await response).FailureStage=="review_expired"&&checksBeforeCancel==1&&dispatched==0);
        }
        Console.WriteLine($"CLAUDE_REVIEW_OK {checks} isolated checks, no UAC or real input");
    }

    internal static void Preview(){
        foreach(string lang in new[]{"zh-CN","en"})foreach(bool voice in new[]{true,false}){
            using var form=new ClaudeElevationNotice(voice,lang,CancellationToken.None);
            _=form.Handle;
            foreach(Control control in form.Controls)_=control.Handle;
            form.PerformLayout();
            foreach(var label in form.Controls.OfType<Label>()){
                var width=label.Width-label.Padding.Horizontal;
                var needed=TextRenderer.MeasureText(label.Text,label.Font,new Size(width,0),
                    TextFormatFlags.NoPrefix|TextFormatFlags.WordBreak);
                if(needed.Height>label.Height||needed.Width>width||label.Bottom>form.ClientSize.Height||
                    label.Text.Contains("claude.elevation."))throw new InvalidOperationException("joint notice layout");
            }
            using var bmp=new Bitmap(form.Width,form.Height);
            form.DrawToBitmap(bmp,new Rectangle(Point.Empty,bmp.Size));
            bmp.Save((voice?"voice-":"review-")+lang+".png",ImageFormat.Png);
        }
        Console.WriteLine("CLAUDE_REVIEW_UI_OK");
    }
}
