using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NAudio.Wave;

namespace AIBotBridge;

internal static class Tab5VoiceSelfTest
{
    private static void Check(bool pass,string label){if(!pass)throw new InvalidOperationException("TAB5 voice: "+label);}
    private sealed class Audio : ITab5VoiceAudio {
        internal bool Dji=true,Running,Empty=true,FailStop,Direct;internal string Source="";internal int Bytes,Starts;
        internal BufferedWaveProvider? Buffer;
        internal bool Room=true;
        internal bool FocusPaused;
        public void PauseForFocus(bool paused)=>FocusPaused=paused;
        public bool CanAcceptAudio=>Room&&(Buffer is null||Tab5VoiceAudio.HasPlaybackRoom(Buffer));
        public string Start(bool force){Running=true;Starts++;return Source=Dji&&!force?"dji":"tab5";}
        public bool DjiHealthy=>Dji;
        public bool CanSwitchToTab5=>!Direct;
        public string SourceName=>Source=="dji"?"麦克风 (Wireless Mic Rx)":"TAB5 内置麦克风";
        public bool InputReady {get;set;}=true;
        public int InputLevel {get;set;}=50;
        public bool? CapturedSound {get;set;}
        public bool Drained=>Empty;
        public void UseTab5()=>Source="tab5";
        public void Feed(byte[] pcm){Buffer?.AddSamples(pcm,0,pcm.Length);Bytes+=pcm.Length;}
        public void Drain(){}
        public void Stop(){Running=false;if(FailStop)throw new InvalidOperationException("synthetic unplug on stop");}
        public void Dispose()=>Stop();
    }
    private sealed class Editor : ITab5VoiceEditor {
        public string Text {get;set;}="";public bool SafeFocus {get;set;}=true;
        internal int Stops,Starts;
        internal bool RejectStart;
        internal Action? OnStart,OnStop;
        internal bool RestoreAllowed;
        internal int Restores;
        public bool FocusRecoveryPending {get;set;}
        public bool CanResumeCapture {get;set;}=true;
        public bool? CaptureRunning {get;set;}
        public bool TryRestoreFocus(){Restores++;if(RestoreAllowed)SafeFocus=true;return SafeFocus;}
        public bool CaptureStopped {get;set;}=true;
        public bool RecognitionComplete {get;set;}
        public bool Start(){Starts++;OnStart?.Invoke();return SafeFocus&&!RejectStart;}
        public bool Stop(){Stops++;OnStop?.Invoke();return SafeFocus;}
        public void Clear()=>Text="";
    }
    private sealed class Endpoint(Tab5VoiceSession session) : ITab5VoiceEndpoint {
        public Task<Tab5VoiceReply> HandleAsync(JsonElement request,CancellationToken token)=>session.HandleAsync(request,token);
        public void ShowSettings(IWin32Window owner){}
        public void Dispose()=>session.Dispose();
    }
    private static JsonElement Json(object value)=>JsonSerializer.SerializeToElement(value);
    internal static void RunAgendaOwner() {
        foreach(bool dji in new[]{true,false}) {
            const string owner=Tab5VoiceSession.AgendaOwner;long now=1000;
            var audio=new Audio{Dji=dji,Direct=dji,CapturedSound=true};var editor=new Editor{RecognitionComplete=true};
            using var voice=new Tab5VoiceSession(audio,editor,()=>now);
            // Firmware 197 explicitly requested TAB5. Its agenda owner now uses
            // the same DJI-first policy without requiring an extra device flash.
            var started=voice.Handle(Json(new{op="start",taskId=owner,source="tab5"}));
            Check(started.Source==(dji?"dji":"tab5")&&started.TaskId==owner,"agenda prefers shared DJI and uses built-in mic only when absent");
            if(!dji)voice.Handle(Json(new{op="audio",voiceId=started.VoiceId,seq=0,pcm=Convert.ToBase64String(new byte[1280])}));
            editor.Text="客户会议";
            voice.Handle(Json(new{op="stop",voiceId=started.VoiceId}));now++;voice.Tick();now+=250;voice.Tick();now+=1500;
            var result=voice.Handle(Json(new{op="poll",voiceId=started.VoiceId}));Check(result.State=="review"&&result.CanInsert&&result.Text=="客户会议"&&result.TaskId==owner,"agenda explicit-stop transcript was not returned for local review");
            voice.Handle(Json(new{op="cancel",voiceId=started.VoiceId}));Check(voice.Snapshot().Text=="","agenda cancellation did not clear the isolated voice draft");
        }
    }
    private static void CheckDirectDji() {
        long now=1000;var audio=new Audio{Direct=true};var editor=new Editor{RecognitionComplete=true};
        using var voice=new Tab5VoiceSession(audio,editor,()=>now);
        voice.Handle(Json(new{op="start",taskId=Guid.NewGuid().ToString()}));editor.Text="保留这段草稿";audio.Dji=false;voice.Tick();
        Check(voice.Snapshot().State=="error"&&!audio.Running&&editor.Stops==1&&voice.Snapshot().Text=="保留这段草稿"&&voice.Snapshot().Message.Contains("大疆"),"direct DJI disconnect ends the owned take and preserves text without switching IME mid-recording");
        now+=10;var restart=voice.Handle(Json(new{op="start",taskId=Guid.NewGuid().ToString()}));
        Check(restart.Source=="tab5","a new take uses built-in microphone after DJI disconnect");
    }
    private static async Task CheckSharedSourceSwitchAsync() {
        string directory=Path.Combine(Path.GetTempPath(),"tab5-source-switch-"+Guid.NewGuid().ToString("N"));
        try {
            foreach(string owner in new[]{Tab5VoiceSession.AgendaOwner,Guid.NewGuid().ToString()})
            foreach(string outcome in new[]{"ok","prepare-error","start-error","cancel-wait","cancel-prepare","token","timeout","focus"}) {
                long now=1000;int prepared=0,writes=0;string selected="dji";
                var audio=new Audio{Direct=true,CapturedSound=true};var editor=new Editor();
                editor.OnStart=()=>{editor.RecognitionComplete=false;editor.CaptureStopped=false;};
                editor.OnStop=()=>{editor.CaptureStopped=true;editor.RecognitionComplete=editor.Stops>1;};
                string journal=Path.Combine(directory,Guid.NewGuid().ToString("N"),"lease.json");
                var mic=new Tab5DoubaoMicrophone(journal,(method,payload)=> {
                    if(method=="settings.update") {
                        Check(editor.RecognitionComplete&&File.Exists(journal),"source switch must wait for idle recognition and commit recovery before settings writes");
                        writes++;selected=JsonSerializer.SerializeToElement(payload).GetProperty("patch").GetProperty("voice").GetProperty("selectedMicrophoneId").GetString()!;
                    }
                    return Task.FromResult(Json(new {selectedMicrophoneId=selected,devices=new[]{new{id="dji",name="麦克风 (Wireless Mic Rx)"},new{id="cable",name="CABLE Output (VB-Audio Virtual Cable)"}}}));
                },()=>editor.RecognitionComplete,()=>now);
                using var voice=new Tab5VoiceSession(audio,editor,()=>now);
                using var cancellation=new CancellationTokenSource();
                // Shared-mode lease precedes Start, while the desktop recognizer is idle.
                editor.RecognitionComplete=true;await mic.AcquireAsync("dji");
                var started=voice.Handle(Json(new{op="start",taskId=owner}));editor.Text="第一段";
                Check(writes==0&&!mic.HasPendingRestore,"ordinary DJI capture must not switch the desktop input");
                var command=Json(new{op="tab5",voiceId=started.VoiceId});
                var stale=Json(new{op="tab5",voiceId="old-voice"});
                Check(!voice.NeedsSourcePreparation(stale),"stale source switch must not prepare a microphone");
                try{await voice.HandleAsync(stale,CancellationToken.None);throw new InvalidOperationException("stale switch accepted");}
                catch(Tab5VoiceRequestException){}
                Check(editor.Stops==0&&audio.Starts==1,"stale source switch must leave current recording intact");
                Task Wait(CancellationToken token) {
                    now+=50;
                    if(now>=1250)editor.Text="第一段。";
                    if(now>=1400&&outcome!="timeout")editor.RecognitionComplete=true;
                    if(now>=1300&&outcome=="focus")editor.SafeFocus=false;
                    if(now>=1300&&outcome=="token")cancellation.Cancel();
                    if(now>=1300&&outcome=="cancel-wait")voice.Handle(Json(new{op="cancel",voiceId=started.VoiceId}));
                    voice.Tick();
                    Check(!voice.Snapshot().Ready&&editor.Starts==1,"handoff cannot announce readiness or restart before the committed first segment");
                    return Task.CompletedTask;
                }
                async Task Prepare(CancellationToken token) {
                    prepared++;
                    Check(editor.RecognitionComplete&&editor.Text=="第一段。"&&!audio.Running&&editor.Stops==1,
                        "prepare waits for final text and the old owned recording to stop");
                    mic.Release();await mic.Recovery;await mic.AcquireAsync();
                    if(outcome=="prepare-error")throw new IOException("synthetic preparation failure after channel change");
                    if(outcome=="cancel-prepare")voice.Handle(Json(new{op="cancel",voiceId=started.VoiceId}));
                    editor.RejectStart=outcome=="start-error";
                }
                bool failed=false;
                try {
                    var switched=await voice.HandleAsync(command,cancellation.Token,Wait,Prepare);
                    Check(outcome=="ok","expected source-switch failure did not occur: "+outcome);
                    Check(switched.VoiceId==started.VoiceId&&switched.TaskId==owner&&switched.Source=="tab5"&&switched.Text=="第一段。"&&!switched.Ready&&audio.Starts==2&&editor.Starts==2,
                        "shared DJI handoff preserves owner, voice identity and committed text, then waits for device PCM");
                    Check(selected=="cable"&&writes==1&&mic.HasPendingRestore,"built-in capture holds the recovery journal");
                    await voice.HandleAsync(command,CancellationToken.None,Wait,Prepare);
                    Check(prepared==1&&audio.Starts==2&&editor.Starts==2&&writes==1,"duplicate switch cannot restart, clear text or borrow a second input");
                    voice.Handle(Json(new{op="audio",voiceId=started.VoiceId,seq=0,pcm=Convert.ToBase64String(new byte[1280])}));
                    Check(voice.Snapshot().Ready,"switched input announces ready only after acknowledged TAB5 audio");
                    editor.Text+="第二段。";voice.Handle(Json(new{op="stop",voiceId=started.VoiceId}));
                    voice.Tick();now+=250;voice.Tick();now+=1500;voice.Tick();
                    Check(voice.Snapshot().State=="review"&&voice.Snapshot().CanInsert&&voice.Snapshot().Text=="第一段。第二段。",
                        "explicit final stop returns both source segments once without losing the first segment");
                } catch(Exception ex) when(ex is OperationCanceledException or IOException or InvalidOperationException&&outcome!="ok") {
                    failed=true;
                    Check(!voice.Active&&!audio.Running,"failed or cancelled handoff cannot leave capture active: "+outcome);
                    bool cancelled=outcome.StartsWith("cancel",StringComparison.Ordinal);
                    Check(cancelled?voice.Snapshot().State=="cancelled"&&editor.Text=="":voice.Snapshot().State=="error"&&editor.Text.StartsWith("第一段",StringComparison.Ordinal),
                        "cancel discards the take; other handoff failures preserve committed text: "+outcome);
                } finally {
                    mic.Release();await mic.Recovery;
                }
                Check(failed==(outcome!="ok"),"source-switch result must match the injected scenario");
                Check(selected=="dji"&&!mic.HasPendingRestore&&writes==(prepared>0?2:0),"completion/failure/cancel restores only a borrowed built-in channel");
            }
        } finally {if(Directory.Exists(directory))Directory.Delete(directory,true);}
        Console.WriteLine("TAB5_VOICE_SOURCE_SWITCH_OK both owners; committed first text; same identity; PCM readiness; duplicate/stale isolation; failure/cancel/timeout/focus restoration; synthetic only");
    }
    internal static void PreviewSettings(string path) {
        Tab5VoiceSettingsSelfTest.Preview(path);
        Console.WriteLine("TAB5_VOICE_SETTINGS_PREVIEW_OK (offscreen child controls, synthetic devices, capture disabled)");
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetLayeredWindowAttributes(nint window,out uint key,out byte alpha,out uint flags);
    private static void CheckInvisible(Tab5VoiceDraft draft,string stage){
        Check(draft.Visible&&draft.Opacity==0&&!draft.ShowInTaskbar&&draft.FormBorderStyle==FormBorderStyle.None&&
            GetLayeredWindowAttributes(draft.Handle,out _,out byte alpha,out uint flags)&&(flags&2)!=0&&alpha==0,
            "native private editor alpha during "+stage);
    }
    internal static void RunDraftLayout(string directory) {
        Directory.CreateDirectory(directory);
        foreach(int percent in new[]{100,150,200})foreach(bool narrow in new[]{false,true})foreach(bool failure in new[]{false,true}) {
            using var draft=new Tab5VoiceDraft(()=>"",_=>false);
            draft.InitializeDraft();draft.AutoScaleMode=AutoScaleMode.None;
            float scale=percent/100f;
            draft.Location=new Point(-30000,-30000);draft.ShowInTaskbar=false;draft.Show();
            var status=(Label)draft.Controls.Find("voice-status",true).Single();
            var text=(TextBox)draft.Controls.Find("voice-transcript",true).Single();
            // Apply pixel sizes after handle creation, so the current monitor's
            // DPI does not scale these explicit 100/150/200% render fixtures again.
            status.Font=new Font("Microsoft YaHei UI",9.5f*96/72*scale,FontStyle.Regular,GraphicsUnit.Pixel);
            text.Font=new Font("Microsoft YaHei UI",14*96/72*scale,FontStyle.Regular,GraphicsUnit.Pixel);
            status.Padding=new Padding(0,0,0,(int)(8*scale));
            status.Parent!.Padding=new Padding((int)(8*scale));
            draft.ClientSize=new Size((int)((narrow?240:440)*scale),(int)(190*scale));
            if(failure)draft.NoteFailure("豆包未找到所选电脑麦克风，请检查麦克风连接后重试；原输入内容已保留。");
            draft.ShowInTaskbar=false;draft.PerformLayout();Application.DoEvents();
            var required=TextRenderer.MeasureText(status.Text,status.Font,new Size(Math.Max(1,status.Width-status.Padding.Horizontal),int.MaxValue),TextFormatFlags.WordBreak|TextFormatFlags.TextBoxControl|TextFormatFlags.NoPrefix);
            string name=$"voice-draft-{percent}-{(narrow?"narrow":"normal")}-{(failure?"error":"ready")}";
            CheckInvisible(draft,failure?"failure":"prepare");
            if(!failure&&!narrow){
                using(var prompt=new Tab5VoiceClickPrompt(new())){
                    prompt.Font=status.Font;
                    prompt.Arrange(new Rectangle(-30000,-30000,2000,1100));
                    CheckInvisible(draft,"confirmation");
                    Check(!prompt.ShowInTaskbar&&prompt.FormBorderStyle==FormBorderStyle.None&&prompt.Controls.Count==0&&
                        !prompt.Visible&&prompt.Height>=40&&prompt.Region is not null&&!prompt.Region.IsVisible(0,0)&&
                        prompt.Region.IsVisible(prompt.Width/2,prompt.Height/2),"standalone prompt without controls or editor");
                    using var src=new Bitmap(prompt.Width,prompt.Height);
                    prompt.DrawToBitmap(src,prompt.ClientRectangle);
                    using var preview=new Bitmap(prompt.Width,prompt.Height);
                    using(var g=Graphics.FromImage(preview)){g.Clip=prompt.Region!;g.DrawImageUnscaled(src,0,0);}
                    preview.Save(Path.Combine(directory,$"voice-click-{percent}.png"),System.Drawing.Imaging.ImageFormat.Png);
                }
                text.Text="合成文字";Application.DoEvents();
                CheckInvisible(draft,"synthetic transcription");
                Check(((ITab5VoiceEditor)draft).Text=="合成文字","text is still available to TAB5");
                text.Clear();
            }
            // DrawToBitmap ignores layered-window opacity. Keep this as an internal layout fixture.
            using var bitmap=new Bitmap(draft.Width,draft.Height);
            draft.DrawToBitmap(bitmap,new Rectangle(Point.Empty,bitmap.Size));bitmap.Save(Path.Combine(directory,name+".png"));
            File.WriteAllText(Path.Combine(directory,name+".json"),JsonSerializer.Serialize(new{client=draft.ClientSize,status=status.Bounds,transcript=text.Bounds,required=required.Height+status.Padding.Vertical,scale}));
            Check(status.Height+2>=required.Height+status.Padding.Vertical,"voice status wraps at the actual available width");
            Check(status.Right<=status.Parent!.ClientSize.Width-status.Parent.Padding.Right&&status.Left>=status.Parent.Padding.Left,"voice status stays within the viewport");
            Check(text.Top>=status.Bottom&&text.Height>=28*scale,"wrapped status retains a separate usable transcript area");
            draft.CompleteReview();Application.DoEvents();
            Check(!draft.Visible&&!draft.ShowInTaskbar,"no residual window on completion or failure");
        }
        Console.WriteLine("TAB5_VOICE_DRAFT_LAYOUT_OK native WinForms; 12 normal/narrow/status/error scale-equivalent renders; not a new physical monitor-DPI claim");
    }
    internal static void RunUi() {
        using(var draft=new Tab5VoiceDraft(()=>"",_=>false)) {
            draft.InitializeDraft();draft.Prepare();Application.DoEvents();
            Check(draft.Visible&&draft.Opacity==0&&!draft.ShowInTaskbar,"normal voice editor is transparent and absent from taskbar");
            draft.NoteFailure("test failure");Application.DoEvents();
            Check(draft.Opacity==0&&!draft.ShowInTaskbar&&draft.FormBorderStyle==FormBorderStyle.None,"failure keeps the editor private");
            draft.CompleteReview();Application.DoEvents();
            Check(!draft.Visible,"failure dismisses the editor");
            draft.Prepare();Application.DoEvents();
            Check(draft.Opacity==0&&!draft.ShowInTaskbar,"retry returns to transparent editor");
            draft.Hide();
        }
        static Tab5VoiceReply Wait(Task<Tab5VoiceReply> reply) {
            long until=Environment.TickCount64+2000;
            while(!reply.IsCompleted&&Environment.TickCount64<until){Application.DoEvents();Thread.Sleep(5);}
            Check(reply.IsCompletedSuccessfully,"STA dispatch completes");return reply.Result;
        }
        using var host=new Tab5VoiceHost(new Tab5VoiceSettings(Provider:"unconfigured"));
        var reply=Wait(host.HandleAsync(Json(new{op="start",taskId=Guid.NewGuid().ToString()}),CancellationToken.None));
        Check(reply.State=="error"&&reply.Message.Contains("语音识别方式无效"),"real STA dispatch rejects an invalid provider without opening microphone");
        var audio=new Audio();var editor=new Editor();
        using var enabled=new Tab5VoiceHost(new Tab5VoiceSettings(Enabled:true),audio,editor);
        var task=Guid.NewGuid().ToString();
        var started=Wait(enabled.HandleAsync(Json(new{op="start",taskId=task}),CancellationToken.None));
        editor.Text="当前会话草稿";
        reply=Wait(enabled.HandleAsync(Json(new{op="cancel",voiceId="old-session"}),CancellationToken.None));
        Check(reply.State=="error"&&reply.Text==""&&audio.Running&&editor.Stops==0,"stale cancel cannot terminate or read active draft");
        reply=Wait(enabled.HandleAsync(Json(new{op="start",taskId=task}),CancellationToken.None));
        Check(reply.State=="error"&&audio.Starts==1&&audio.Running,"second start does not stop first capture");
        reply=Wait(enabled.HandleAsync(Json(new{op="poll",voiceId=started.VoiceId}),CancellationToken.None));
        Check(reply.State=="recording"&&reply.Text==editor.Text,"active session survives rejected requests");
        Wait(enabled.HandleAsync(Json(new{op="cancel",voiceId=started.VoiceId}),CancellationToken.None));
    }
    internal static void CheckPermissionGateOnUi(Func<Task<Tab5VoiceReply>,Tab5VoiceReply> wait) {
        var waitingAudio=new Audio();var waitingEditor=new Editor{Text="保留的草稿"};bool needsConsent=true;int gates=0;
        using(var waiting=new Tab5VoiceHost(new Tab5VoiceSettings(),waitingAudio,waitingEditor,
            guidePermission:(_,_)=>{gates++;return needsConsent;})){
            var blockedTask=Guid.NewGuid().ToString();
            var request=Json(new{op="start",taskId=blockedTask});
            var blocked=wait(waiting.HandleAsync(request,CancellationToken.None));
            Check(blocked is {State:"error",VoiceId:"",Ready:false}&&blocked.TaskId==blockedTask&&blocked.Message==Tab5VoicePermission.RecordingHint&&
                waitingAudio.Starts==0&&waitingEditor.Starts==0&&waitingEditor.Text=="保留的草稿","permission hint arrives without touching microphone or draft");
            needsConsent=false;Application.DoEvents();
            Check(waitingAudio.Starts==0&&gates==1,"grant does not restart a blocked recording");
            var resumed=wait(waiting.HandleAsync(request,CancellationToken.None));
            Check(resumed.State=="recording"&&waitingAudio.Starts==1&&gates==2,"explicit tap after consent starts a new recording");
            wait(waiting.HandleAsync(Json(new{op="cancel",voiceId=resumed.VoiceId}),CancellationToken.None));
            Console.WriteLine("TAB5_VOICE_PERMISSION_REENTRY_OK device hint before audio; no draft mutation or automatic recording; explicit retry");
        }
    }
    private static void CheckFocusRecovery() {
        long now=1000;var audio=new Audio{Dji=false};var editor=new Editor{RestoreAllowed=true};
        using var voice=new Tab5VoiceSession(audio,editor,()=>now);
        var started=voice.Handle(Json(new{op="start",taskId=Guid.NewGuid().ToString(),source="tab5"}));
        voice.Tick();editor.Text="已有文字";editor.SafeFocus=false;
        var continued=voice.Handle(Json(new{op="audio",voiceId=started.VoiceId,seq=0,pcm=Convert.ToBase64String(new byte[6400])}));
        Check(continued.State=="recording"&&continued.VoiceId==started.VoiceId&&continued.Text=="已有文字"&&audio.Bytes==6400&&audio.Starts==1&&editor.Stops==0&&editor.Restores==1,"focus restoration keeps the same take and audio without restarting");
        voice.Handle(Json(new{op="stop",voiceId=started.VoiceId}));
        editor.SafeFocus=false;voice.Tick();
        Check(voice.Snapshot().State=="draining"&&audio.Running&&editor.Stops==0&&editor.Restores==2,"draining focus restoration preserves queued tail");
        voice.Handle(Json(new{op="cancel",voiceId=started.VoiceId}));
        int restores=editor.Restores;editor.SafeFocus=false;voice.Tick();
        Check(editor.Restores==restores&&!audio.Running,"cancelled take never reclaims focus");
        editor.SafeFocus=true;voice.Handle(Json(new{op="start",taskId=Guid.NewGuid().ToString()}));
        editor.RestoreAllowed=false;editor.SafeFocus=false;voice.Tick();
        Check(voice.Snapshot().State=="error"&&!audio.Running&&audio.Starts==2,"failed recovery is visible and never starts a replacement take");
        Console.WriteLine("TAB5_VOICE_FOCUS_RECOVERY_OK same_take_audio_text_tail preserved; no restart; synthetic only");
    }
    private static async Task CheckFinalPollAsync() {
        foreach(string outcome in new[]{"final","changing","cancel","replace","token","timeout","legacy"}) {
            long now=1000;int waits=0;var audio=new Audio{CapturedSound=true};var editor=new Editor{RecognitionComplete=true};
            using var session=new Tab5VoiceSession(audio,editor,()=>now);
            using var cancellation=new CancellationTokenSource();
            var started=session.Handle(Json(new{op="start",taskId=Guid.NewGuid().ToString()}));
            editor.Text="第一段，保留标点。";
            session.Handle(Json(new{op="stop",voiceId=started.VoiceId}));session.Tick();now+=200;session.Tick();
            now+=outcome=="timeout"?500:1100;
            Task Wait(CancellationToken ct) {
                now+=20;waits++;
                if(outcome=="changing")editor.Text="尚在修订 "+waits;
                if(waits==1&&outcome is "cancel" or "replace") {
                    session.Handle(Json(new{op="cancel",voiceId=started.VoiceId}));
                    if(outcome=="replace")session.Handle(Json(new{op="start",taskId=Guid.NewGuid().ToString()}));
                }
                if(outcome=="token")cancellation.Cancel();
                return Task.CompletedTask;
            }
            try {
                var reply=await session.HandleAsync(Json(new{op="poll",voiceId=started.VoiceId}),cancellation.Token,Wait,waitForFinal:outcome!="legacy");
                Check(outcome is not ("replace" or "token"),"old/cancelled poll must not return another take");
                Check(reply.VoiceId==started.VoiceId,"final poll preserves voice owner");
                Check(reply.State==(outcome=="final"?"review":outcome=="cancel"?"cancelled":"recognizing"),"bounded final poll: "+outcome);
                Check(waits<=18&&(outcome!="legacy"||waits==0),"bounded wait and legacy immediate path");
                if(outcome=="final")Check(reply.Text=="第一段，保留标点。"&&reply.CanInsert&&waits==5,"current poll returns committed final without changing settling gates");
            }catch(Tab5VoiceRequestException) when(outcome=="replace") {
                Check(session.Snapshot().State=="recording"&&audio.Starts==2,"stale poll leaves new take active");
            }catch(OperationCanceledException) when(outcome=="token"){}
        }
        Console.WriteLine("TAB5_VOICE_FINAL_POLL_OK final; changing; cancel; replaced owner; cancellation; bounded wait; legacy");
    }
    private static async Task CheckClientBindingAsync() {
        var audio=new Audio();var editor=new Editor();
        using var voice=new Tab5VoiceSession(audio,editor,()=>1000);
        string task=Guid.NewGuid().ToString();
        var take=await voice.HandleAsync(Json(new{op="start",client="claude",taskId=task}),CancellationToken.None);
        editor.Text="Claude draft";
        foreach(string op in new[]{"poll","cancel","stop","audio"}) {
            bool rejected=false;
            try{await voice.HandleAsync(Json(new{op,client="codex",voiceId=take.VoiceId,seq=0,pcm="AAA="}),CancellationToken.None);}
            catch(Tab5VoiceRequestException){rejected=true;}
            Check(rejected&&audio.Running&&editor.Text=="Claude draft","other client cannot consume or cancel the active take: "+op);
        }
        bool legacyRejected=false;
        try{voice.Handle(Json(new{op="poll",voiceId=take.VoiceId}));}catch(Tab5VoiceRequestException){legacyRejected=true;}
        Check(legacyRejected,"missing client remains Codex and cannot read a Claude take");
        var poll=await voice.HandleAsync(Json(new{op="poll",client="claude",voiceId=take.VoiceId}),CancellationToken.None);
        Check(poll.TaskId==task&&poll.Text=="Claude draft","matching client keeps the exact task and transcript");
        voice.Handle(Json(new{op="cancel",client="claude",voiceId=take.VoiceId}));
        var legacy=voice.Handle(Json(new{op="start",taskId=task}));
        voice.Handle(Json(new{op="cancel",voiceId=legacy.VoiceId}));
        Check(!audio.Running,"legacy Codex remains compatible");
        Console.WriteLine("TAB5_VOICE_CLIENT_OK exact Claude owner; cross-client and legacy rejection; Codex compatibility");
    }
    internal static async Task RunAsync() {
        await CheckClientBindingAsync();
        await Tab5VoiceFocusPreparationSelfTest.RunAsync();
        await CheckFinalPollAsync();
        Tab5SpeechTranscript.SelfTest();
        Tab5VoiceFocusRecoverySelfTest.Run();
        CheckFocusRecovery();
        await CheckTransientFocusAsync();
        await CheckAudioBackpressureAsync();
        Tab5DoubaoVoiceSelfTest.Run();
        Tab5VoicePreparationSelfTest.Run();
        RunAgendaOwner();CheckDirectDji();await CheckSharedSourceSwitchAsync();
        CheckQuietCompletion();
        CheckRecognizerEarlyEnd();
        CheckStoppedAudio();
        CheckReconnectRecovery();
        Check(Tab5AudioMeter.Level(new byte[8],16)==0,"zero PCM has no level");
        Check(Tab5AudioMeter.Level(new byte[]{0,128},16)==100,"negative PCM16 full scale");
        Check(Tab5AudioMeter.Level(new byte[]{0,0,128},24)==100,"PCM24 sign extension");
        Check(Tab5AudioMeter.Level(BitConverter.GetBytes(float.NaN),32,true)==0,"non-finite float ignored");
        Check(Tab5AudioMeter.Level(BitConverter.GetBytes(0.1f),32,true) is >=66 and <=67,"float input logarithmic level");
        long now=1000;var audio=new Audio();var editor=new Editor();
        using var voice=new Tab5VoiceSession(audio,editor,()=>now);
        var task=Guid.NewGuid().ToString();
        var start=voice.Handle(Json(new{op="start",taskId=task}));
        Check(start.Source=="dji"&&audio.Running,"DJI preferred on start");
        Check(start.SourceName=="麦克风 (Wireless Mic Rx)","full selected endpoint name is retained without guessed model");
        Check(!start.Ready,"shortcut success alone never announces ready");
        audio.InputReady=false;voice.Tick();Check(!voice.Snapshot().Ready,"audio opening delay stays preparing");
        audio.InputReady=true;
        voice.Tick();Check(voice.Snapshot().Source=="dji","silence is not inferred as disconnect");
        Check(voice.Snapshot().Ready,"live DJI input and virtual output announce ready");
        audio.InputLevel=0;
        for(int i=0;i<7;i++){now+=1000;voice.Handle(Json(new{op="poll",voiceId=start.VoiceId}));voice.Tick();}
        Check(voice.Snapshot().Silent&&voice.Snapshot().State=="recording","six seconds of silence warns without ending recording");
        audio.InputLevel=50;voice.Tick();Check(!voice.Snapshot().Silent&&voice.Snapshot().Level==50,"speech clears silence notice immediately");
        audio.Dji=false;voice.Tick();Check(voice.Snapshot().Source=="tab5","unplug during speech falls back");
        Check(voice.Snapshot().SourceName=="TAB5 内置麦克风","fallback replaces the external microphone name");
        Check(!voice.Snapshot().Ready,"fallback waits for TAB5 audio before announcing ready");
        audio.Dji=true;voice.Tick();Check(voice.Snapshot().Source=="tab5","reconnect does not interrupt utterance");
        var chunk=new byte[]{1,0,2,0};
        voice.Handle(Json(new{op="audio",voiceId=start.VoiceId,seq=0,pcm=Convert.ToBase64String(chunk)}));
        Check(audio.Bytes==4,"TAB5 PCM reaches output");
        voice.Tick();Check(voice.Snapshot().Ready,"TAB5 ready after audio receipt and virtual output");
        bool rejected=false;
        try{voice.Handle(Json(new{op="audio",voiceId=start.VoiceId,seq=0,pcm=Convert.ToBase64String(chunk)}));}catch(ArgumentException){rejected=true;}
        Check(rejected&&audio.Bytes==4,"duplicate audio cannot play twice");
        audio.Empty=false;voice.Handle(Json(new{op="stop",voiceId=start.VoiceId}));
        Check(voice.Snapshot().State=="draining"&&audio.Running,"tail drains before recognition stops");
        Check(!voice.Snapshot().Ready,"stopping clears readiness immediately");
        now+=1000;voice.Tick();Check(audio.Running&&editor.Stops==0,"buffered tail is not cut off at 200ms after stop");
        audio.Empty=true;voice.Tick();now+=199;voice.Tick();Check(audio.Running,"WASAPI latency allowed after queue becomes empty");
        now+=1;voice.Tick();Check(!audio.Running&&editor.Stops==1,"microphone closes after tail playback");
        editor.Text="继续检查这个任务";voice.Tick();now+=1199;voice.Tick();
        Check(voice.Snapshot().State=="recognizing","minimum final commit guard before hiding draft");
        now+=1;voice.Tick();
        Check(voice.Snapshot().State=="review"&&voice.Snapshot().TaskId==task&&voice.Snapshot().Text==editor.Text,"draft remains attached to selected task");
        Check(!voice.Snapshot().CanInsert,"unconfirmed recognizer cannot automatically insert");
        editor.RecognitionComplete=true;
        Check(voice.Snapshot().CanInsert,"explicit stop and complete transcript permit draft insertion");
        editor.Text=new string('测',701);Check(!voice.Snapshot().CanInsert,"truncated transcript cannot automatically insert");
        editor.RecognitionComplete=false;
        audio.Dji=false;start=voice.Handle(Json(new{op="start",taskId=task}));
        Check(start.Source=="tab5"&&start.Text=="","absent DJI falls back, previous text cleared");
        now+=4001;voice.Tick();Check(voice.Snapshot().State=="draining","lost heartbeat drains already received audio");
        voice.Tick();now+=200;voice.Tick();Check(!audio.Running,"lost heartbeat ends capture after buffered tail");
        now+=8000;voice.Tick();audio.Dji=true;start=voice.Handle(Json(new{op="start",taskId=task}));
        voice.Handle(Json(new{op="tab5",voiceId=start.VoiceId}));Check(voice.Snapshot().Source=="tab5","manual fallback while receiver remains connected");
        editor.SafeFocus=false;voice.Tick();Check(!audio.Running&&voice.Snapshot().State=="error","focus loss stops microphone");
        editor.SafeFocus=true;start=voice.Handle(Json(new{op="start",taskId=task}));
        editor.Text="应丢弃";voice.Handle(Json(new{op="cancel",voiceId=start.VoiceId}));
        Check(voice.Snapshot().Text==""&&!voice.Active&&!audio.Running,"cancel clears draft and releases audio");
        start=voice.Handle(Json(new{op="start",taskId=task}));
        for(int i=0;i<59;i++){now+=1000;voice.Handle(Json(new{op="poll",voiceId=start.VoiceId}));}
        now+=1000;voice.Tick();Check(voice.Snapshot().State=="draining","60 second cap drains tail despite healthy heartbeats");
        voice.Tick();now+=200;voice.Tick();Check(!audio.Running,"60 second cap closes audio after drain");
        now+=8000;voice.Tick();Check(voice.Snapshot().State=="error"&&voice.Snapshot().Message.Contains("未收到豆包文字"),"missing IME result is not a successful review");voice.Handle(Json(new{op="cancel",voiceId=start.VoiceId}));
        start=voice.Handle(Json(new{op="start",taskId=task}));
        voice.Handle(Json(new{op="stop",voiceId=start.VoiceId}));voice.Tick();now+=200;voice.Tick();
        now+=5000;voice.Tick();Check(voice.Snapshot().State=="recognizing","empty late result retains focus");
        editor.Text="延迟返回";voice.Tick();now+=600;editor.Text+="的最后一句";voice.Tick();
        now+=799;voice.Tick();Check(voice.Snapshot().State=="recognizing","last text revision restarts settle timer");
        now+=1;voice.Tick();Check(voice.Snapshot().State=="review"&&voice.Snapshot().Text=="延迟返回的最后一句","late final text retained without fixed extra wait");
        start=voice.Handle(Json(new{op="start",taskId=task}));audio.Empty=false;
        voice.Handle(Json(new{op="stop",voiceId=start.VoiceId}));now+=3001;voice.Tick();
        Check(!audio.Running&&voice.Snapshot().State=="error","stalled output stops instead of claiming complete recognition");audio.Empty=true;
        start=voice.Handle(Json(new{op="start",taskId=task}));audio.FailStop=true;int stops=editor.Stops;
        voice.Fail("测试设备断开");Check(!audio.Running&&editor.Stops==stops+1&&voice.Snapshot().State=="error","IME stop attempted even when audio cleanup fails");audio.FailStop=false;
        Check(Encoding.UTF8.GetByteCount(Tab5VoiceSession.BoundText(string.Concat(Enumerable.Repeat("语音😀",500))))<=2000,"UTF-8 bound preserves rune boundaries");
        Check(Tab5VoiceAudio.IsDji("麦克风 (Wireless Mic Rx)")&&!Tab5VoiceAudio.IsDji("Intel Microphone Array"),"DJI known endpoint identity, unrelated mic excluded");
        Tab5AudioDevice[] capture=[new("dji","麦克风 (Wireless Mic Rx)"),new("cable-out","CABLE Output (VB-Audio Virtual Cable)")];
        Tab5AudioDevice[] render=[new("cable-in","CABLE Input (VB-Audio Virtual Cable)")];
        int enumerations=0;long deviceClock=0;
        bool metadataFailure=false;
        using(var endpoints=new Tab5AudioEndpointCache(flow=>{enumerations++;if(metadataFailure)throw new InvalidOperationException("fixture unavailable");return flow==NAudio.CoreAudioApi.DataFlow.Capture?capture:render;},()=>deviceClock,automaticRefresh:false)) {
            var flow=NAudio.CoreAudioApi.DataFlow.Capture;
            endpoints.Get(flow);endpoints.Get(flow);
            Check(enumerations==1,"repeat take reuses endpoint metadata");
            endpoints.OnDeviceRemoved("dji");endpoints.Get(flow);
            Check(enumerations==2,"hot unplug invalidates cached endpoints");
            endpoints.OnDeviceAdded("usb");endpoints.Get(flow);
            Check(enumerations==3,"new input is discovered before next take");
            deviceClock=300001;endpoints.Get(flow);
            Check(enumerations==4,"bounded metadata lifetime refreshes missed notifications");
            for(int minute=1;minute<=30;minute++){deviceClock+=60000;endpoints.Refresh();}
            int beforeTake=enumerations;
            endpoints.Get(flow);
            Check(enumerations==beforeTake,"thirty-minute idle uses refreshed metadata without enumerating on next take");
            Check(beforeTake==19,"idle refresh bounded to once every two minutes per cached direction");
            deviceClock+=120000;metadataFailure=true;endpoints.Refresh();
            Check(ReferenceEquals(endpoints.Get(flow),capture),"failed refresh retains still-valid metadata");
            deviceClock+=180001;
            try{endpoints.Get(flow);throw new Exception("expired metadata accepted");}
            catch(InvalidOperationException){Check(true,"failed refresh never renews expiry or authorizes stale metadata");}
            metadataFailure=false;endpoints.Get(flow);
            endpoints.OnDefaultDeviceChanged(flow,NAudio.CoreAudioApi.Role.Console,"new-default");beforeTake=enumerations;
            endpoints.Get(flow);Check(enumerations==beforeTake+1,"default-device change still invalidates idle refresh");
        }
        Tab5AudioEndpointCache? racing=null;int raceReads=0;
        using(racing=new Tab5AudioEndpointCache(_=>{if(++raceReads==1){racing!.OnDeviceRemoved("dji");return capture;}return capture[1..];},automaticRefresh:false)) {
            Check(racing.Get(NAudio.CoreAudioApi.DataFlow.Capture).All(d=>d.Id!="dji")&&raceReads==2,
                "unplug during enumeration cannot reinsert or return stale selected input");
        }
        int parallelReads=0;
        using(var parallel=new Tab5AudioEndpointCache(_=>{Interlocked.Increment(ref parallelReads);Thread.Sleep(30);return capture;},automaticRefresh:false)) {
            await Task.WhenAll(Enumerable.Range(0,8).Select(_=>Task.Run(()=>parallel.Get(NAudio.CoreAudioApi.DataFlow.Capture))));
            Check(parallelReads==1,"simultaneous prefetch/start requests share one enumeration");
            parallel.Dispose();parallel.Refresh();
            try{parallel.Get(NAudio.CoreAudioApi.DataFlow.Capture);throw new Exception("disposed cache reused");}
            catch(ObjectDisposedException){Check(true,"shutdown cannot repopulate metadata");}
        }
        Check(Tab5VoiceAudio.Inspect(capture,render,"") is {CableReady:true,DjiAvailable:true},"both virtual endpoints and DJI detected");
        Check(Tab5VoiceAudio.Inspect(capture[..1],[],"") is {CableReady:false,DjiAvailable:true,Ready:true},"direct DJI does not require virtual cable");
        Check(!Tab5VoiceAudio.Inspect(capture,render,"disconnected-id").DjiAvailable,"disconnected explicit device never selects unrelated input");
        Check(!Tab5VoiceAudio.Inspect(capture,render,"cable-out").DjiAvailable&&Tab5VoiceAudio.SelectInput(capture,"cable-out") is null,"saved virtual cable selection cannot feed output back into itself");
        Check(Tab5VoiceAudio.SelectInput(capture,"dji")?.Id=="dji","explicit physical input remains available");
        Check(!Tab5VoiceAudio.Inspect(capture,render,"disconnected-id").Ready,"explicit missing mic cannot silently fall back to working cable");
        Check(Tab5VoiceAudio.Inspect(capture,render,Tab5VoiceAudio.Tab5Selection) is {Ready:true,DjiAvailable:false},"explicit TAB5 selection ignores connected DJI");
        Tab5AudioDevice[] physical=[new("builtin","Microphone Array"),new("usb","USB Podcast Microphone")];
        foreach(var input in physical)Check(Tab5VoiceAudio.Inspect(physical,[],input.Id) is {Ready:true,DjiAvailable:true}&&
            Tab5VoiceAudio.Inspect(physical,[],input.Id).Message.Contains(input.Name),"selected physical microphone retains exact endpoint name without cable");
        start=voice.Handle(Json(new{op="start",taskId=task}));audio.InputReady=false;
        for(int i=0;i<8;i++){now+=1000;voice.Handle(Json(new{op="poll",voiceId=start.VoiceId}));}
        Check(voice.Snapshot().State=="error"&&!voice.Snapshot().Ready&&!audio.Running,"unready audio times out without a false ready cue");
        audio.InputReady=true;

        // Real loopback HTTP and production crypto/route, synthetic audio/editor only.
        string directory=Path.Combine(Path.GetTempPath(),"tab5-voice-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);
        try {
            var store=new Tab5PairingStore(Path.Combine(directory,"pair.dat"));var pair=store.Pair("001122334455",@"USB\VID_303A&PID_1001\VOICE_TEST");
            var key=Convert.FromBase64String(pair.Key);
            using var service=new Tab5Service(store);service.AttachVoice(new Endpoint(voice));
            var snapshot=new StatusSnapshot(1,"12:00",1000,28800,DateTimeOffset.UtcNow,new("idle",0),new("offline",null));service.Publish(snapshot);
            using var frame=JsonDocument.Parse(service.CurrentFrame!);string session=frame.RootElement.GetProperty("session").GetString()!;
            using var reservation=new TcpListener(IPAddress.Loopback,0);reservation.Start();int port=((IPEndPoint)reservation.LocalEndpoint).Port;reservation.Stop();
            using var stop=new CancellationTokenSource();var ready=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var server=new LanStatusServer(new(IPAddress.Loopback,port,"synthetic"),tab5:service).RunAsync(()=>snapshot,stop.Token,()=>ready.SetResult());
            try {
                await ready.Task.WaitAsync(TimeSpan.FromSeconds(5));using var client=new HttpClient{Timeout=TimeSpan.FromSeconds(5)};
                async Task<JsonElement> Send(string op,string voiceId="",int seq=0,byte[]? pcm=null,bool replay=false,bool tamper=false,string? sessionOverride=null) {
                    string nonce=replay?new string('a',32):Guid.NewGuid().ToString("N");
                    var body=Tab5Protocol.Encrypt(key,nonce,JsonSerializer.SerializeToUtf8Bytes(new{op,taskId=task,voiceId,seq,pcm=Convert.ToBase64String(pcm??[]),session=sessionOverride??session,issuedAt=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}));
                    var proof=Tab5Protocol.Proof(key,$"POST|/tab5/v1/voice|{pair.DeviceId}|{nonce}|{Convert.ToHexString(SHA256.HashData(body)).ToLowerInvariant()}");
                    if(tamper)body[^1]^=1;
                    using var request=new HttpRequestMessage(HttpMethod.Post,$"http://127.0.0.1:{port}/tab5/v1/voice"){Content=new ByteArrayContent(body)};
                    request.Headers.Add("X-AIBot-Device",pair.DeviceId);request.Headers.Add("X-AIBot-Nonce",nonce);request.Headers.Add("X-AIBot-Proof",proof);
                    using var response=await client.SendAsync(request);
                    if(tamper){Check(response.StatusCode==HttpStatusCode.Unauthorized,"tampered HTTP audio rejected");return Json(new{});}
                    Check(response.StatusCode==HttpStatusCode.OK,"authenticated voice HTTP reply");
                    byte[] encrypted=await response.Content.ReadAsByteArrayAsync();
                    Check(!Encoding.UTF8.GetString(encrypted).Contains("voiceId"),"voice reply encrypted");
                    return JsonDocument.Parse(Tab5Protocol.Decrypt(key,nonce,encrypted)).RootElement.Clone();
                }
                audio.Dji=false;
                var reply=await Send("start",replay:true);string id=reply.GetProperty("voiceId").GetString()!;
                Check(reply.GetProperty("source").GetString()=="tab5","HTTP start negotiates fallback");
                Check(reply.GetProperty("sourceName").GetString()=="TAB5 内置麦克风","encrypted reply carries the actual source name");
                int starts=audio.Starts;reply=await Send("start",replay:true);
                Check(reply.GetProperty("state").GetString()=="error"&&audio.Starts==starts,"HTTP replay never restarts microphone");
                reply=await Send("audio",id,0,chunk);Check(audio.Bytes==8,"authenticated HTTP PCM is consumed");
                Check(reply.GetProperty("ready").GetBoolean(),"encrypted reply confirms audio readiness on first acknowledged chunk");
                foreach(bool rpc in new[]{false,true})using(var persistent=new TcpClient()) {
                    await persistent.ConnectAsync(IPAddress.Loopback,port);
                    using var stream=persistent.GetStream();
                    for(int attempt=0;attempt<2;attempt++) {
                        string nonce=Guid.NewGuid().ToString("N");
                        var clear=rpc?JsonSerializer.SerializeToUtf8Bytes(new{kind="benchmark",offset=attempt*8192,count=8192,session,issuedAt=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}):JsonSerializer.SerializeToUtf8Bytes(new{op="poll",taskId=task,voiceId=id,seq=0,pcm="",session,issuedAt=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()});
                        var body=Tab5Protocol.Encrypt(key,nonce,clear);string route=rpc?"rpc":"voice";
                        var proof=Tab5Protocol.Proof(key,$"POST|/tab5/v1/{route}|{pair.DeviceId}|{nonce}|{Convert.ToHexString(SHA256.HashData(body)).ToLowerInvariant()}");
                        byte[] header=Encoding.ASCII.GetBytes($"POST /tab5/v1/{route} HTTP/1.1\r\nHost: 127.0.0.1\r\nContent-Length: {body.Length}\r\nX-AIBot-Device: {pair.DeviceId}\r\nX-AIBot-Nonce: {nonce}\r\nX-AIBot-Proof: {proof}\r\n\r\n");
                        await stream.WriteAsync(header);await stream.WriteAsync(body);
                        var responseHeader=new List<byte>();var one=new byte[1];
                        while(responseHeader.Count<8192) {
                            Check(await stream.ReadAsync(one)==1,"voice connection stayed open");
                            responseHeader.Add(one[0]);int count=responseHeader.Count;
                            if(count>=4&&responseHeader[count-4]=='\r'&&responseHeader[count-3]=='\n'&&responseHeader[count-2]=='\r'&&responseHeader[count-1]=='\n')break;
                        }
                        string fields=Encoding.ASCII.GetString(responseHeader.ToArray());
                        Check(fields.StartsWith("HTTP/1.1 200 OK\r\n",StringComparison.Ordinal)&&fields.Contains("Connection: keep-alive",StringComparison.OrdinalIgnoreCase),"voice keep-alive response");
                        int size=int.Parse(fields.Split("\r\n").Single(line=>line.StartsWith("Content-Length:",StringComparison.OrdinalIgnoreCase)).Split(':')[1].Trim());
                        var encrypted=new byte[size];await stream.ReadExactlyAsync(encrypted);
                        using var decoded=JsonDocument.Parse(Tab5Protocol.Decrypt(key,nonce,encrypted));
                        if(rpc)Check(decoded.RootElement.GetProperty("status").GetInt32()==200&&Convert.FromBase64String(decoded.RootElement.GetProperty("body").GetProperty("data").GetString()!).SequenceEqual(Tab5TransportBenchmark.Pattern(attempt*8192,8192)),"consecutive authenticated RPC bytes share one TCP connection");
                        else Check(decoded.RootElement.GetProperty("voiceId").GetString()==id,"consecutive encrypted voice replies share one TCP connection");
                    }
                }
                await Send("audio",id,1,chunk,tamper:true);Check(audio.Bytes==8,"forged audio never consumed");
                reply=await Send("poll",id,sessionOverride:"stale");Check(reply.GetProperty("state").GetString()=="error","old bridge session rejected");
                editor.Text="测试草稿";reply=await Send("poll",id);Check(reply.GetProperty("text").GetString()=="测试草稿","Chinese draft returned encrypted");
                await Send("cancel",id);Check(!audio.Running,"HTTP cancel releases audio");
                async Task<JsonElement> UsbVoice(string op,string voiceId="") {
                    string nonce=Guid.NewGuid().ToString("N");
                    var body=Tab5Protocol.Encrypt(key,nonce,JsonSerializer.SerializeToUtf8Bytes(new{kind="voice",op,taskId=task,voiceId,source="tab5",seq=0,pcm=Convert.ToBase64String(chunk),session,issuedAt=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}));
                    var proof=Tab5Protocol.Proof(key,$"POST|/tab5/v1/rpc|{pair.DeviceId}|{nonce}|{Convert.ToHexString(SHA256.HashData(body)).ToLowerInvariant()}");
                    var response=await service.RpcAsync(pair.DeviceId,nonce,proof,body,CancellationToken.None,transport:"USB");
                    using var decoded=JsonDocument.Parse(Tab5Protocol.Decrypt(key,nonce,response.Packet!));
                    Check(decoded.RootElement.GetProperty("status").GetInt32()==200,"USB voice RPC accepted");
                    return decoded.RootElement.GetProperty("body").Clone();
                }
                var usbVoice=await UsbVoice("start");string usbVoiceId=usbVoice.GetProperty("voiceId").GetString()!;
                Check(usbVoice.GetProperty("source").GetString()=="tab5","USB microphone source retained");
                int beforeUsbBytes=audio.Bytes;await UsbVoice("audio",usbVoiceId);Check(audio.Bytes==beforeUsbBytes+chunk.Length,"USB authenticated PCM consumed");
                await UsbVoice("cancel",usbVoiceId);Check(!audio.Running,"USB cancel releases microphone without sending a message");
                async Task<JsonElement> Ble(string op,string voiceId="",bool tamper=false) {
                    string n=Guid.NewGuid().ToString("N");
                    var clear=JsonSerializer.SerializeToUtf8Bytes(new {op,taskId=task,voiceId,source="tab5",seq=0,codec="ima-adpcm8k",pcm=Convert.ToBase64String(new byte[]{4,0,0,0,0,0,0,0}),session,issuedAt=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()});
                    var body=Tab5Protocol.Encrypt(key,n,clear);
                    string p=Tab5Protocol.Proof(key,$"POST|/tab5/v1/voice|{pair.DeviceId}|{n}|{Convert.ToHexString(SHA256.HashData(body)).ToLowerInvariant()}");
                    if(tamper)body[^1]^=1;
                    byte[] wire=Encoding.ASCII.GetBytes(n+p).Concat(body).ToArray();
                    var result=await Tab5BleVoiceSelfTest.ExchangeAsync(wire,(nonce,proof,packet,ct)=>service.VoiceAsync(pair.DeviceId,nonce,proof,packet,ct,compact:true));
                    using var decoded=JsonDocument.Parse(Tab5Protocol.Decrypt(key,n,result));return decoded.RootElement.Clone();
                }
                reply=await Ble("start");id=reply.GetProperty("voiceId").GetString()!;
                int audioBefore=audio.Bytes;reply=await Ble("audio",id);
                Check(audio.Bytes==audioBefore+16&&reply.GetProperty("ready").GetBoolean(),"GATT compressed audio reaches shared voice state machine");
                try{await Ble("audio",id,true);throw new Exception("Forged GATT audio accepted");}catch(IOException){}
                Check(audio.Bytes==audioBefore+16,"forged GATT frame never reaches audio output");
                editor.Text="蓝牙返回草稿";reply=await Ble("poll",id);
                Check(reply.GetProperty("text").GetString()=="","GATT recording ACK omits repeated transcript");
                await Ble("stop",id);voice.Tick();now+=200;voice.Tick();now+=1200;voice.Tick();reply=await Ble("poll",id);
                Check(reply.GetProperty("text").GetString()==editor.Text,"GATT draft returned encrypted without sending");
                await Ble("cancel",id);Check(!audio.Running,"GATT cancel releases audio");
            }finally{stop.Cancel();await server;}
        }finally{Directory.Delete(directory,true);}
        Console.WriteLine("TAB5_VOICE_SELF_TEST_OK routing, fallback, PCM order, drain, disconnect, focus, cancel, encrypted HTTP and draft return (synthetic audio/IME)");
    }

    private static void CheckReconnectRecovery() {
        long now=1000;var audio=new Audio{Dji=false,Empty=false};var editor=new Editor();
        using var voice=new Tab5VoiceSession(audio,editor,()=>now);
        string task=Guid.NewGuid().ToString();var take=voice.Handle(Json(new{op="start",taskId=task}));
        voice.Handle(Json(new{op="audio",voiceId=take.VoiceId,seq=0,pcm=Convert.ToBase64String(new byte[]{1,0,2,0})}));
        now+=4001;voice.Tick();Check(voice.Snapshot().State=="draining"&&audio.Running,"disconnect preserves already received playback tail");
        now+=1000;voice.Tick();Check(editor.Stops==0,"disconnect does not cut queued playback");
        audio.Empty=true;voice.Tick();now+=200;voice.Tick();
        Check(!audio.Running&&editor.Stops==1,"disconnect ends IME after draining");
        editor.Text="断线前已识别的文字";voice.Tick();now+=1200;voice.Tick();
        Check(voice.Snapshot().State=="review","disconnected take settles without device polling");
        now+=75000;voice.Tick();
        var recovered=voice.Handle(Json(new{op="stop",voiceId=take.VoiceId}));
        Check(recovered.VoiceId==take.VoiceId&&recovered.TaskId==task&&recovered.Text==editor.Text&&recovered.State=="review","same take survives device reply timeout and reconnect");
        int starts=audio.Starts;long bytes=audio.Bytes;
        for(int i=0;i<3;i++)Check(voice.Handle(Json(new{op="poll",voiceId=take.VoiceId})).Text==recovered.Text,"repeated recovery reads same full text");
        Check(audio.Starts==starts&&audio.Bytes==bytes&&editor.Stops==1,"recovery neither starts capture nor replays PCM");
        var next=voice.Handle(Json(new{op="start",taskId=task}));
        bool rejected=false;try{voice.Handle(Json(new{op="stop",voiceId=take.VoiceId}));}catch(Tab5VoiceRequestException){rejected=true;}
        Check(rejected&&audio.Running&&voice.Snapshot().VoiceId==next.VoiceId,"old recovery cannot touch a new take");
        voice.Handle(Json(new{op="cancel",voiceId=next.VoiceId}));now+=300001;voice.Tick();
        Check(voice.Snapshot().State=="idle"&&voice.Snapshot().Text=="","expired result is bounded and cleared");
    }
    private static void CheckRecognizerEarlyEnd() {
        foreach(bool draining in new[]{false,true}) {
            long now=1000;var audio=new Audio{Dji=false,CapturedSound=true};
            var editor=new Editor{CaptureRunning=true,CaptureStopped=false,RecognitionComplete=false};
            using var voice=new Tab5VoiceSession(audio,editor,()=>now);
            var start=voice.Handle(Json(new{op="start",taskId=Guid.NewGuid().ToString(),source="tab5"}));
            object Pcm(int seq)=>new{op="audio",voiceId=start.VoiceId,seq,pcm=Convert.ToBase64String(new byte[6400])};
            voice.Handle(Json(Pcm(0)));Check(voice.Snapshot().Ready,"confirmed recognizer and audio are ready");
            if(draining)voice.Handle(Json(new{op="stop",voiceId=start.VoiceId}));
            editor.CaptureRunning=false;now+=250;
            var reply=voice.Handle(Json(Pcm(1)));
            Check(reply.State=="recognizing"&&!reply.Ready&&!audio.Running&&audio.Bytes==6400&&editor.Starts==1,
                "EARLY_IME_STOP: stop admitting PCM immediately without restarting a native recognizer");
            editor.Text="提前提交的部分文字";editor.CaptureStopped=editor.RecognitionComplete=true;
            now+=1500;voice.Tick();now+=800;voice.Tick();reply=voice.Snapshot();
            Check(reply.State=="review"&&!reply.CanInsert&&reply.Message.Contains("提前结束")&&reply.Text==editor.Text,
                "early completion preserves partial text with a visible incomplete warning");
            voice.Handle(Json(Pcm(1)));Check(audio.Bytes==6400&&editor.Stops==1,"late PCM cannot overwrite or restart early completion");
        }
        long time=1000;var unknownAudio=new Audio{Dji=false};var unknownEditor=new Editor{CaptureRunning=null};
        using var unknown=new Tab5VoiceSession(unknownAudio,unknownEditor,()=>time);
        unknown.Handle(Json(new{op="start",taskId=Guid.NewGuid().ToString(),source="tab5"}));time+=250;unknown.Tick();
        Check(unknown.Snapshot().State=="recording","unknown native state is not a confirmed early stop");
        Console.WriteLine("TAB5_VOICE_EARLY_IME_END_OK recording/draining, late PCM rejected, partial text retained, no restart or false complete, unknown not stopped; synthetic only");
    }
    private static void CheckQuietCompletion() {
        static byte[] Pcm(Func<int,double> sample) {
            var bytes=new byte[6400];
            for(int i=0;i<3200;i++)System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(i*2),(short)(Math.Clamp(sample(i),-1,1)*32767));
            return bytes;
        }
        foreach(int offset in new[]{0,160,640,1100}) {
            var cue=Pcm(i=>{int t=i-offset;double envelope=t<0||t>=1920?0:Math.Min(1,Math.Min(t/160d,(1920-t)/160d));return .3*envelope*Math.Sin(2*Math.PI*880*t/16000);});
            Check(Tab5ReadyCue.IsTone(cue),"known readiness tone with attack/release is distinct from speech");
        }
        Check(!Tab5ReadyCue.IsTone(new byte[6400]),"silence is not a readiness tone");
        Check(!Tab5ReadyCue.IsTone(Pcm(i=>.3*Math.Sin(2*Math.PI*820*i/16000))),"nearby non-cue frequency keeps the recognition grace");
        Check(!Tab5ReadyCue.IsTone(Pcm(i=>.3*Math.Sin(2*Math.PI*1200*i/16000))),"other tones do not bypass the activity latch");
        Check(!Tab5ReadyCue.IsTone(Pcm(i=>.3*Math.Sin(2*Math.PI*880*i/16000)+.15*Math.Sin(2*Math.PI*220*i/16000)+.1*Math.Sin(2*Math.PI*440*i/16000))),"voice-like harmonics mixed with the cue retain the normal wait");
        var activity=new Tab5CaptureActivity();
        Check(activity.Sound is null,"missing capture evidence is not silence");
        int level=Tab5AudioMeter.Measure(new byte[640],16,false,out bool valid);
        activity.Observe(level,valid);Check(activity.Sound==false,"zero PCM confirms quiet capture");
        activity.Observe(50,true);activity.Observe(0,true);
        Check(activity.Sound==true,"speech between meter polls remains latched after a quiet tail");
        activity.Reset();Check(activity.Sound is null,"next take does not inherit silence or speech");
        level=Tab5AudioMeter.Measure(BitConverter.GetBytes(float.NaN),32,true,out valid);
        activity.Observe(level,valid);Check(activity.Sound==true,"invalid capture cannot prove silence");
        activity.Reset();level=Tab5AudioMeter.Measure(new byte[3],16,false,out valid);
        activity.Observe(level,valid);Check(activity.Sound==true,"partial sample cannot prove silence");

        long now=1000;var audio=new Audio{InputLevel=0,CapturedSound=false};var editor=new Editor();
        using var voice=new Tab5VoiceSession(audio,editor,()=>now);
        string task=Guid.NewGuid().ToString();
        Tab5VoiceReply StartAndStop() {
            var start=voice.Handle(Json(new{op="start",taskId=task}));voice.Tick();
            voice.Handle(Json(new{op="stop",voiceId=start.VoiceId}));voice.Tick();now+=200;voice.Tick();return start;
        }
        StartAndStop();now+=1199;voice.Tick();Check(voice.Active,"quiet completion retains the final commit guard");
        now++;voice.Tick();Check(voice.Snapshot() is {State:"cancelled",Text:"",Message:"未检测到语音，已结束"}&&!audio.Running&&editor.Stops==1,"empty quiet take finishes at 1.2 seconds without a microphone error");
        Check(voice.Diagnostic.Contains("finalWaitMs=1200"),"final wait diagnostic freezes at completion");

        editor.CaptureStopped=false;StartAndStop();now+=1200;voice.Tick();
        Check(voice.Active,"never dismiss while recognizer still owns capture");
        editor.Text="稍晚返回的短句";voice.Tick();editor.CaptureStopped=true;now+=800;voice.Tick();
        Check(voice.Snapshot().State=="review"&&voice.Snapshot().Text==editor.Text,"late text wins over quiet classification");

        audio.CapturedSound=true;StartAndStop();now+=5000;voice.Tick();
        Check(voice.Active,"previous sound retains full recognition grace despite silent ending");
        editor.Text="最后一句";voice.Tick();now+=800;voice.Tick();Check(voice.Snapshot().State=="review","spoken late result remains intact");

        audio.CapturedSound=null;StartAndStop();now+=1200;voice.Tick();Check(voice.Active,"unknown input evidence retains normal wait");
        now+=6800;voice.Tick();Check(voice.Snapshot().State=="error","unknown empty result retains original diagnostic timeout");
        audio.CapturedSound=false;StartAndStop();editor.Text="临时结果";voice.Tick();editor.Text="";now+=1200;voice.Tick();
        Check(voice.Active,"a temporarily empty text revision is not no-speech completion");
        voice.Handle(Json(new{op="cancel",voiceId=voice.Snapshot().VoiceId}));
        audio.CapturedSound=true;editor.RecognitionComplete=false;StartAndStop();now+=1200;voice.Tick();
        Check(voice.Active,"keyboard acknowledgement cannot prove final empty recognition");
        editor.RecognitionComplete=true;voice.Tick();now+=799;voice.Tick();
        Check(voice.Active,"native idle retains a final TSF delivery guard");
        now++;voice.Tick();Check(voice.Snapshot().State=="recognizing","NO_TEXT_IDLE_REGRESSION: native idle is not proof of final empty text when sound was received");
        now+=1500;editor.Text="延迟返回的完整末句";voice.Tick();now+=800;voice.Tick();
        Check(voice.Snapshot() is {State:"review",Text:"延迟返回的完整末句"},"late text after native idle retains the owned draft until delivered");
        StartAndStop();now+=1200;voice.Tick();now+=6800;voice.Tick();
        Check(voice.Snapshot() is {State:"error",CanInsert:false},"sound without text is a diagnostic failure, never silent cancellation");
        StartAndStop();now+=400;voice.Tick();editor.RecognitionComplete=false;now+=800;voice.Tick();
        Check(voice.Active,"busy recognizer resets idle proof");
        editor.RecognitionComplete=true;voice.Tick();now+=600;editor.Text="最后返回的文字";voice.Tick();now+=800;voice.Tick();
        Check(voice.Snapshot() is {State:"review",Text:"最后返回的文字"},"late committed text wins over native empty completion");
        Console.WriteLine("TAB5_VOICE_QUIET_END_OK silence, native idle, pending commit, noise, late text and unknown capture; synthetic only");
    }
    private static async Task CheckAudioBackpressureAsync() {
        BufferedWaveProvider Buffer()=>new(new WaveFormat(16000,16,1)){BufferDuration=TimeSpan.FromSeconds(2),DiscardOnBufferOverflow=false};
        var burst=Buffer();bool overflow=false;
        try{for(int i=0;i<11;i++)burst.AddSamples(new byte[6400],0,6400);}
        catch(InvalidOperationException ex){overflow=ex.Message.Contains("Buffer full");}
        Check(overflow,"real NAudio provider reproduces Buffer full on unpaced burst");
        long now=1000;var audio=new Audio{Dji=false,Buffer=Buffer()};var editor=new Editor();
        using var voice=new Tab5VoiceSession(audio,editor,()=>now);
        string task=Guid.NewGuid().ToString();
        Tab5VoiceReply Start()=>voice.Handle(Json(new{op="start",taskId=task}));
        JsonElement Chunk(string id,int seq,byte[] pcm)=>Json(new{op="audio",voiceId=id,seq,pcm=Convert.ToBase64String(pcm)});
        var start=Start();using var expected=new MemoryStream();using var played=new MemoryStream();
        int waits=0,peak=0;byte[] read=new byte[640];
        for(int seq=0;seq<30;seq++) {
            byte[] pcm=Enumerable.Range(0,6400).Select(i=>(byte)((seq*17+i)%251)).ToArray();expected.Write(pcm);
            var reply=await voice.HandleAsync(Chunk(start.VoiceId,seq,pcm),default,_=>{
                waits++;now+=20;Check(audio.Buffer.BufferedBytes>=read.Length,"never consume fabricated silence");
                audio.Buffer.Read(read,0,read.Length);played.Write(read);return Task.CompletedTask;
            });
            Check(reply.State=="recording","paced burst remains recording");peak=Math.Max(peak,audio.Buffer.BufferedBytes);
        }
        while(audio.Buffer.BufferedBytes>0){int count=Math.Min(read.Length,audio.Buffer.BufferedBytes);audio.Buffer.Read(read,0,count);played.Write(read,0,count);}
        Check(waits>0&&peak<=12800&&audio.Bytes==192000&&played.ToArray().SequenceEqual(expected.ToArray()),
            "six-second network burst stays below 400ms playback with every byte in order");
        audio.Buffer=null;audio.Room=false;voice.Handle(Json(new{op="cancel",voiceId=start.VoiceId}));start=Start();
        int before=audio.Bytes;
        var cancelled=await voice.HandleAsync(Chunk(start.VoiceId,0,new byte[6400]),default,_=>{
            now+=20;voice.Handle(Json(new{op="cancel",voiceId=start.VoiceId}));return Task.CompletedTask;
        });
        Check(cancelled.State=="cancelled"&&audio.Bytes==before,"cancel interrupts backpressure without feeding pending audio");
        start=Start();
        var stalled=await voice.HandleAsync(Chunk(start.VoiceId,0,new byte[6400]),default,_=>{now+=20;return Task.CompletedTask;});
        Check(stalled.State=="error"&&stalled.Message.Contains("播放积压")&&!stalled.CanInsert&&audio.Bytes==before&&!audio.Running,
            "stalled playback fails boundedly without truncated success or buffer growth");
        start=Start();
        var lostFocus=await voice.HandleAsync(Chunk(start.VoiceId,0,new byte[6400]),default,_=>{now+=20;editor.SafeFocus=false;return Task.CompletedTask;});
        Check(lostFocus.State=="error"&&audio.Bytes==before,"focus loss while waiting never feeds another owner");
        editor.SafeFocus=true;start=Start();
        using var cancel=new CancellationTokenSource();bool tokenCancelled=false;
        try{await voice.HandleAsync(Chunk(start.VoiceId,0,new byte[6400]),cancel.Token,_=>{cancel.Cancel();return Task.CompletedTask;});}
        catch(OperationCanceledException){tokenCancelled=true;}
        Check(tokenCancelled&&audio.Bytes==before,"cancelled request does not feed audio");
        Console.WriteLine("TAB5_AUDIO_BACKPRESSURE_OK real_NAudio_overflow_reproduced 6s_burst_exact_192000_bytes peak_400ms cancel_focus_stall_bounds");
    }
    private static async Task CheckTransientFocusAsync() {
        long now=1000;var audio=new Audio{Dji=false};var editor=new Editor{CaptureStopped=false};
        using var voice=new Tab5VoiceSession(audio,editor,()=>now);
        var start=voice.Handle(Json(new{op="start",taskId=Guid.NewGuid().ToString(),source="tab5"}));
        editor.Text="保留前半句";editor.SafeFocus=false;editor.FocusRecoveryPending=true;
        voice.Tick();
        Check(audio.Running&&audio.FocusPaused&&voice.Snapshot().State=="recording"&&!voice.Snapshot().Ready&&editor.Stops==0,
            "transient focus loss pauses playback without ending the owned take");
        byte[] pcm=[1,0,2,0];int waits=0;
        var continued=await voice.HandleAsync(Json(new{op="audio",voiceId=start.VoiceId,seq=0,pcm=Convert.ToBase64String(pcm)}),default,_=>{
            Check(audio.FocusPaused&&audio.Bytes==0,"pending PCM is not acknowledged/played during focus recovery");
            waits++;now+=100;
            if(waits==3){editor.SafeFocus=true;editor.FocusRecoveryPending=false;}
            return Task.CompletedTask;
        });
        Check(waits==3&&continued.VoiceId==start.VoiceId&&continued.Text=="保留前半句"&&continued.Ready&&audio.Bytes==4&&!audio.FocusPaused&&editor.Starts==1&&editor.Stops==0,
            "recovery yields the UI thread then delivers the exact pending block once without restarting or clearing text");
        voice.Handle(Json(new{op="stop",voiceId=start.VoiceId}));
        editor.SafeFocus=false;editor.FocusRecoveryPending=true;voice.Tick();now+=100;
        Check(voice.Snapshot().State=="draining"&&audio.FocusPaused&&editor.Stops==0,"transient loss also preserves buffered tail during stop");
        editor.SafeFocus=true;editor.FocusRecoveryPending=false;voice.Tick();now+=200;voice.Tick();
        Check(editor.Stops==1&&!audio.Running,"stop completes once after the recovered tail drains");
        editor.Text+="和最后一句";editor.CaptureStopped=editor.RecognitionComplete=true;voice.Tick();now+=1200;voice.Tick();
        Check(voice.Snapshot() is {State:"review",CanInsert:true,Text:"保留前半句和最后一句"},"recovered explicit stop retains the complete transcript");
        start=voice.Handle(Json(new{op="start",taskId=Guid.NewGuid().ToString(),source="tab5"}));
        editor.SafeFocus=false;editor.FocusRecoveryPending=true;voice.Tick();
        voice.Handle(Json(new{op="cancel",voiceId=start.VoiceId}));int restores=editor.Restores;voice.Tick();
        Check(voice.Snapshot().State=="cancelled"&&!audio.Running&&restores==editor.Restores,"cancel during recovery stops audio and cannot reclaim focus later");
        editor.SafeFocus=true;editor.FocusRecoveryPending=false;
        voice.Handle(Json(new{op="start",taskId=Guid.NewGuid().ToString(),source="tab5"}));editor.Text="仅有前半句";
        editor.SafeFocus=false;editor.FocusRecoveryPending=true;voice.Tick();
        editor.SafeFocus=true;editor.CanResumeCapture=false;voice.Tick();
        Check(!audio.Running&&voice.Snapshot().State=="recognizing"&&!voice.Snapshot().CanInsert&&voice.Snapshot().Text=="仅有前半句",
            "focus alone cannot resume an IME that stopped itself; partial text is preserved without auto-insertion");
        Console.WriteLine("TAB5_VOICE_TRANSIENT_FOCUS_OK same take and text; paused playback; pending PCM once; drain tail; cancel; synthetic only");
    }
    private static void CheckStoppedAudio() {
        long now=1000;var audio=new Audio{Dji=false};var editor=new Editor();
        using var voice=new Tab5VoiceSession(audio,editor,()=>now);
        string task=Guid.NewGuid().ToString();
        JsonElement Chunk(string id)=>Json(new{op="audio",voiceId=id,seq=0,pcm="AAA="});
        var start=voice.Handle(Json(new{op="start",taskId=task}));
        editor.SafeFocus=false;
        var failed=voice.Handle(Chunk(start.VoiceId));
        Check(failed.State=="error"&&failed.Message.Contains("焦点")&&audio.Bytes==0,"late audio preserves focus-loss cause and is not played");
        Check(voice.Handle(Chunk(start.VoiceId))==failed&&editor.Stops==1,"repeated late audio neither replaces error nor repeats stop");
        editor.SafeFocus=true;start=voice.Handle(Json(new{op="start",taskId=task}));
        voice.Handle(Json(new{op="stop",voiceId=start.VoiceId}));
        Check(voice.Handle(Chunk(start.VoiceId)).State=="draining"&&audio.Bytes==0,"audio after stop returns drain status without failing the take");
        voice.Tick();now+=200;voice.Tick();
        Check(voice.Handle(Chunk(start.VoiceId)).State=="recognizing"&&audio.Bytes==0,"audio during recognition cannot undo stop");
        editor.Text="完整草稿";voice.Tick();now+=1200;voice.Tick();
        Check(voice.Handle(Chunk(start.VoiceId)) is {State:"review",Text:"完整草稿"},"late audio preserves completed draft");
        Console.WriteLine("TAB5_VOICE_LATE_AUDIO_OK focus failure, duplicate audio, drain, recognition and reviewed text; synthetic only");
    }
}
