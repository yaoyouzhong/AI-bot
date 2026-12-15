using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AIBotBridge;

internal static class ClaudeNativeSendSelfTest
{
    private sealed class Fixture
    {
        internal readonly Guid Session=Guid.NewGuid(),User=Guid.NewGuid();
        internal string Scope="host-a",Text="";internal bool Idle=true,Allowed=true,Accepted=true,Limited;
        internal bool ChangeAfterType,ThrowSubmit,ThrowType,ClearAfterSubmit,RevokeAfterType,ProviderGone;internal int Types,Submits,Dispatches,Reads;
        internal string? UserEdit,ActualScope;internal string SubmittedText="";internal Action? BeforeSecondRead;
        internal bool Current=true,ChangeTurnAfterType,PhotosConfirmed=true;
        internal ClaudeNativeSend.View Read(){if(++Reads==2)BeforeSecondRead?.Invoke();return new(Session,Scope,"composer-a",Text,Text.Length==0,Idle,Text.Length>0&&PhotosConfirmed);}
        internal ClaudeHistory.Value History(){
            var known=new HashSet<string>();var hashes=new Dictionary<string,string>();
            if(Submits>0&&Accepted){known.Add(User.ToString());hashes[User.ToString()]=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(SubmittedText)));}
            return new([],Limited,known,hashes);
        }
        internal ClaudeNativeSend.Calls Calls()=>new(Read,()=>ActualScope??Scope,value=>{
            Types++;Text=value;if(UserEdit is not null)Text=UserEdit;if(ChangeAfterType)Scope="host-b";if(RevokeAfterType)Allowed=false;
            if(ChangeTurnAfterType)Current=false;
            if(ThrowType)throw new IOException("Partial input possible");
        },()=>{Submits++;SubmittedText=Text;if(ClearAfterSubmit)Text="";if(ProviderGone)throw new System.Windows.Automation.ElementNotAvailableException();if(ThrowSubmit)throw new IOException("Provider lost after invocation");},History,
            ()=>Allowed,()=>Dispatches++,_=>Task.CompletedTask,Current:()=>Current);
    }
    internal static async Task RunAsync()
    {
        ProbeCache();
        await ClaudeSendReviewTest.RunAsync();
        await ClaudeNativeFocusPreparation.SelfTestAsync();
        const string text="原生用户输入🙂";int count=0;
        void Require(bool ok,string reason){count++;if(!ok)throw new InvalidOperationException(reason);}
        if(!AppPaths.IsPublicSelfTest)throw new InvalidOperationException("Native discovery fixture requires an isolated profile");
        string records=Path.Combine(AppPaths.GetFolderPath(Environment.SpecialFolder.UserProfile),".claude","sessions");
        Directory.CreateDirectory(records);
        Guid codeSession=Guid.NewGuid();
        string record=Path.Combine(records,codeSession+".json"); // Deliberately not a real process ID.
        try {
            foreach(var sample in new[]{
                (Fields:new {entrypoint="claude-vscode",kind="interactive",version="99.0.0"}, Expected:"native_identity_unconfirmed"),
                (Fields:new {entrypoint="cli",kind="interactive",version="99.0.0"}, Expected:"native_client_unsupported"),
                (Fields:new {entrypoint="claude-vscode",kind="background",version="99.0.0"}, Expected:"native_client_unsupported")
            }) {
                File.WriteAllText(record,JsonSerializer.Serialize(new{sessionId=codeSession,sample.Fields.entrypoint,sample.Fields.kind,sample.Fields.version}));
                string error="";
                try{_=ClaudeNativeCode.Find(codeSession,explain:true);}catch(IOException e){error=e.Message;}
                Require(error==sample.Expected,"VS Code discovery must check session identity independently of extension version");
            }
        } finally { File.Delete(record); }
        Require(ClaudeNativeCode.AttachmentName("blue-probe.png 96×96 Remove attachment")=="blue-probe.png","Actual attachment pill lost its filename");
        Require(ClaudeNativeCode.AttachmentName("设计 图片 96×96.png 1280×720 Remove attachment")=="设计 图片 96×96.png","Attachment filename spaces were truncated");
        Require(ClaudeNativeCode.AttachmentName("ctrl esc to focus or unfocus Claude") is null,"Composer hint was accepted as attachment filename");
        Require(ClaudeNativeCode.AttachmentName("test.png 0×96 Remove attachment") is null&&
            ClaudeNativeCode.AttachmentName("test.png 96×96") is null,"Incomplete attachment metadata accepted");
        async Task<ClaudeNativeSend.Result> Run(Fixture f,CancellationToken token=default)=>await ClaudeNativeSend.SendAsync(f.Calls(),text,token);
        var success=new Fixture();var result=await Run(success);
        Require(result.Delivered&&result.User==success.User&&success.Types==1&&success.Submits==1&&success.Dispatches==1,"Native single dispatch/receipt failed");
        {
            var f=new Fixture();var calls=f.Calls();int reads=0;
            calls=calls with{PreflightAttempts=3,Read=()=>++reads==1?throw new IOException("transient UI read"):f.Read()};
            result=await ClaudeNativeSend.SendAsync(calls,text,default);
            Require(result.Delivered&&f.Dispatches==1&&f.Types==1&&f.Submits==1,"Transient preflight did not recover exactly once");
        }
        {
            var f=new Fixture();int reads=0;var calls=f.Calls() with{PreflightAttempts=3,Read=()=>{reads++;throw new IOException("unavailable");}};
            result=await ClaudeNativeSend.SendAsync(calls,text,default);
            Require(reads==3&&!result.SubmitAttempted&&f.Dispatches==0&&f.Types==0,"Persistent preflight failure reached input or was not bounded");
        }
        {
            var f=new Fixture();int reads=0;var calls=f.Calls() with{PreflightAttempts=3,Read=()=>{if(++reads==1){f.Text="new desktop draft";throw new IOException("transient");}return f.Read();}};
            result=await ClaudeNativeSend.SendAsync(calls,text,default);
            Require(result.Error=="desktop_draft_present"&&f.Text=="new desktop draft"&&f.Dispatches==0&&f.Types==0,"Preflight retry ignored intervening draft");
        }
        var cleared=new Fixture{ClearAfterSubmit=true};result=await Run(cleared);
        Require(result.Delivered&&cleared.Text.Length==0&&cleared.Submits==1,"Native composer clearing replaced receipt observation");
        var existing=new Fixture{Text="PC user draft"};result=await Run(existing);
        Require(!result.StagingAttempted&&result.Error=="desktop_draft_present"&&existing.Types==0&&existing.Submits==0&&existing.Text=="PC user draft","Existing desktop draft was changed or incorrectly reported");
        var busy=new Fixture{Idle=false};result=await Run(busy);
        Require(!result.StagingAttempted&&result.Error=="task_busy_or_state_unknown"&&busy.Types==0&&busy.Submits==0,"Busy native terminal was written to or incorrectly reported");
        var denied=new Fixture{Allowed=false};result=await Run(denied);
        Require(!result.StagingAttempted&&denied.Reads==0&&denied.Dispatches==0,"Unauthorized request reached native state");
        var changed=new Fixture();changed.BeforeSecondRead=()=>changed.Text="New PC draft";result=await Run(changed);
        Require(!result.StagingAttempted&&changed.Text=="New PC draft"&&changed.Types==0,"Intervening PC draft was overwritten");
        var stale=new Fixture();stale.BeforeSecondRead=()=>stale.ActualScope="host-b";result=await Run(stale);
        Require(!result.StagingAttempted&&stale.Types==0,"A stale UI identity bypassed the independent native host check");
        var scope=new Fixture{ChangeAfterType=true};result=await Run(scope);
        Require(!result.Delivered&&scope.Types==1&&scope.Submits==0,"Replaced original host was submitted");
        var edit=new Fixture{UserEdit="Later input"};result=await Run(edit);
        Require(!result.Delivered&&edit.Submits==0&&edit.Types==1&&edit.Text=="Later input","Later desktop input was discarded");
        var revoked=new Fixture{RevokeAfterType=true};result=await Run(revoked);
        Require(!result.Delivered&&revoked.Types==1&&revoked.Submits==0,"Revoked authorization reached native submit");
        var lost=new Fixture{Accepted=false};result=await Run(lost);
        Require(result.SubmitAttempted&&!result.Delivered&&lost.Submits==1&&lost.Types==1,"Unknown delivery was retried or marked successful");
        var threw=new Fixture{ThrowSubmit=true};result=await Run(threw);
        Require(result.Delivered&&threw.Submits==1&&threw.Types==1,"Provider failure retried a native submission or lost its actual receipt");
        var providerGone=new Fixture{ProviderGone=true};result=await Run(providerGone);
        Require(result.Delivered&&providerGone.Submits==1&&providerGone.Types==1,"An invalidated UI provider lost an actual receipt or caused a duplicate native action");
        var partial=new Fixture{ThrowType=true};result=await Run(partial);
        Require(result.StagingAttempted&&!result.SubmitAttempted&&partial.Types==1&&partial.Submits==0,"Partial typing was retried or submitted");
        var limited=new Fixture{Limited=true};result=await Run(limited);
        Require(!result.StagingAttempted&&limited.Types==0&&limited.Dispatches==0,"Missing history baseline allowed native input");
        using var cancelled=new CancellationTokenSource();cancelled.Cancel();var stopped=new Fixture();result=await Run(stopped,cancelled.Token);
        Require(!result.StagingAttempted&&stopped.Types==0&&stopped.Submits==0,"Cancelled request modified the native composer");
        var changedTurn=new Fixture{ChangeTurnAfterType=true};result=await Run(changedTurn);
        Require(result.StagingAttempted&&!result.SubmitAttempted&&changedTurn.Types==1&&changedTurn.Submits==0,"An append raced into a different original turn");
        var missingPhotos=new Fixture{PhotosConfirmed=false};result=await Run(missingPhotos);
        Require(result.StagingAttempted&&!result.SubmitAttempted&&missingPhotos.Types==1&&missingPhotos.Submits==0,"Unconfirmed photo staging reached native submission");
        ClaudeNativeTerminal.View Parse(string prompt,int caret=2,string previous="────────",string below="────────"){
            string[] rows=["> previous transcript input",previous,prompt.PadRight(48),below];
            return ClaudeNativeConsole.ParseRows(y=>rows[y],(_,_)=>true,0,3,2,caret,"fixture");
        }
        Require(Parse("> ").Empty&&Parse("❯\u00a0").Empty,"Cleared console was confused with an earlier transcript prompt");
        Require(!Parse(">   ",4).Empty,"Moved whitespace caret was mistaken for an empty composer");
        Require(!Parse("> Try an actual draft").Empty&&Parse("> Try an actual draft").DimSuggestion,"Dim hint-like words were silently discarded");
        var chineseHint=Parse("> 读一下 CLAUDE.md 试试");
        Require(chineseHint.SuggestionCandidate&&chineseHint.DimSuggestion&&!chineseHint.Empty&&chineseHint.Text=="读一下 CLAUDE.md 试试",
            "Localized ghost text was rejected before placeholder verification or its text was discarded");
        Require(!Parse("> 读一下 CLAUDE.md 试试",8).SuggestionCandidate,"A caret inside real input was treated as a suggestion");
        var chineseDraft=ClaudeNativeConsole.ParseRows(y=>y switch{0=>"────────",1=>"> 读一下 CLAUDE.md 试试",_=>"────────"},(_,_)=>false,0,2,1,2,"test");
        Require(chineseDraft.SuggestionCandidate&&!chineseDraft.Empty&&chineseDraft.Text==chineseHint.Text,
            "Loss of terminal color bypassed proof or silently erased a potential draft");
        Require(ClaudeNativeConsole.DimSuffix(new[]{('读',(ushort)8),('\0',(ushort)0x207),(' ',(ushort)7),('\0',(ushort)7)}),
            "Unused console cells or wide-glyph trailing cells changed the hint color");
        Require(!ClaudeNativeConsole.DimSuffix(new[]{('读',(ushort)8),('\0',(ushort)0x208),('一',(ushort)8),('\0',(ushort)0x208),('x',(ushort)7)}),
            "Normally colored input beyond wide Chinese glyphs was ignored");
        foreach(bool realDraft in new[]{false,true}){
            var current=chineseHint;var keys=new List<char>();long tick=0;string failure="";
            void Input(char c){
                keys.Add(c);
                current=c=='z'?chineseHint with{Text=realDraft?"z"+chineseHint.Text:"z",CursorColumn=3,SuggestionCandidate=false,DimSuggestion=false}:chineseHint;
            }
            try{ClaudeNativeConsole.CheckPlaceholder(chineseHint,()=>{},()=>current,Input,()=>tick,ms=>tick+=ms);}
            catch(IOException e){failure=e.Message;}
            Require(failure==(realDraft?"Native draft preserved":"")&&current==chineseHint&&keys.SequenceEqual(new[]{'z','\b'}),
                "Localized placeholder probe failed to distinguish and restore an identical real draft");
        }
        {
            var fixture=new Fixture();var calls=fixture.Calls() with{Type=_=>throw new ClaudeNativeTerminal.ConsoleFailure("native_console_draft_preserved")};
            var proofResult=await ClaudeNativeSend.SendAsync(calls,text,CancellationToken.None);
            Require(proofResult.StagingAttempted&&!proofResult.SubmitAttempted&&proofResult.Error=="desktop_draft_present"&&fixture.Dispatches==1&&fixture.Submits==0,
                "Restored real draft was reported as an uncertain delivery or submitted");
        }
        {
            var current=chineseHint;var keys=new List<char>();long tick=0;int painting=0;
            ClaudeNativeTerminal.View ObservePainting(){
                if(painting==1){painting++;return current with{CursorColumn=2};}
                if(painting==2){painting++;throw new IOException("Native composer boundary unavailable");}
                return current;
            }
            ClaudeNativeConsole.CheckPlaceholder(chineseHint,()=>{},ObservePainting,c=>{
                keys.Add(c);current=c=='z'?chineseHint with{Text="z",CursorColumn=3,SuggestionCandidate=false,DimSuggestion=false}:chineseHint;
                if(c=='z')painting=1;
            },()=>tick,ms=>tick+=ms);
            Require(current==chineseHint&&keys.SequenceEqual(new[]{'z','\b'}),
                "A partial terminal paint stranded the sentinel or replayed native input");
        }
        {
            var current=chineseHint;var keys=new List<char>();bool rejected=false;long tick=0;
            try{ClaudeNativeConsole.CheckPlaceholder(chineseHint,()=>{},()=>current,c=>{keys.Add(c);current=chineseHint with{Text="new user edit",CursorColumn=8};},()=>tick,ms=>tick+=ms);}
            catch(IOException){rejected=true;}
            Require(rejected&&current.Text=="new user edit"&&keys.SequenceEqual(new[]{'z'}),"Placeholder probe erased an intervening user edit");
        }
        Require(Parse("> ",previous:new string('─',48)+" agents ─").Empty&&
            Parse("> ordinary task",15,previous:new string('─',48)+" agents ─").Text=="ordinary task",
            "Foreground status embedded in the upper border hid the native prompt");
        Require(!Parse("> [Image #1]").Empty,"Image-only draft was mistaken for an empty composer");
        string[] wrapped=["────────","> @path","  查看照片","────────"];
        var wrap=ClaudeNativeConsole.ParseRows(y=>wrapped[y],(_,_)=>false,0,3,2,10,"test");
        Require(wrap.HasHiddenSpace("@path 查看照片")&&!wrap.HasHiddenSpace("@path  查看照片")&&!wrap.HasHiddenSpace("@path 查看别的"),"A wrapped file reference must match every visible character");
        var coloredHint=ClaudeNativeConsole.ParseRows(y=>y switch{0=>"────────",1=>"> Try a task",_=>"────────"},(_,_)=>false,0,2,1,2,"test");
        Require(!coloredHint.Empty&&coloredHint.SuggestionCandidate&&!coloredHint.DimSuggestion,"A hint's color must not imply an empty composer");
        Require(!wrap.HasHiddenSpace("@path 查\u0301看照片")&&!((wrap with{WrappedText="@path\n查看\n照片"}).HasHiddenSpace("@path 查看 照片")),"Ambiguous glyphs or multiple wraps bypassed exact readback");
        bool Rejects(Func<ClaudeNativeTerminal.View> f){try{_=f();return false;}catch(IOException){return true;}}
        Require(Rejects(()=>Parse("> ",previous:"unrelated output"))&&Rejects(()=>Parse("> ",below:"  more draft")),"Unbounded or multiline prompt was treated as empty");
        var before=Parse("> ");var chip=Parse("> [Image #1]",12);
        long elapsed=0;
        ClaudeNativeTerminal.View AfterDelay(){
            if(elapsed<1000)return before;
            if(elapsed<3000)throw new IOException("Native composer boundary unavailable");
            return chip;
        }
        ClaudeNativeTerminal.View Observe(Func<ClaudeNativeTerminal.View> read,Action? check=null)=>
            ClaudeNativeConsole.WaitForPaste(before,read,check??(()=>{}),()=>elapsed,ms=>elapsed+=ms);
        Require(Observe(AfterDelay)==chip&&elapsed>=3000,"Slow image reader or temporary redraw released the clipboard early");
        elapsed=0;Require(Rejects(()=>Observe(()=>before))&&elapsed==20000,"Missing image was accepted or wait was unbounded");
        elapsed=0;Require(Rejects(()=>Observe(AfterDelay,()=>{if(elapsed>=600)throw new IOException("Clipboard ownership changed");}))&&elapsed<1000,"Changed clipboard continued to wait or was accepted");
        Require(Rejects(()=>Observe(()=>chip with{Text="later draft"}))&&Rejects(()=>Observe(()=>chip with{Target="another console"})),"Changed target or draft accepted as photo acknowledgement");
        var elevated=new Fixture();int elevatedReads=0;
        var blocked=elevated.Calls() with{PreflightAttempts=3,Read=()=>{
            elevatedReads++;throw new ClaudeNativeTerminal.ConsoleFailure("native_console_elevation_required_unconfirmed");}};
        result=await ClaudeNativeSend.SendAsync(blocked,text,default);
        Require(elevatedReads==1&&!result.StagingAttempted&&!result.SubmitAttempted&&elevated.Types==0&&elevated.Submits==0,
            "Elevated terminal triggered retry or input");
        ClaudeWorkspace.ObserveExplicitSend(result);
        Require(ClaudeWorkspace.TakeElevationNotice()&&!ClaudeWorkspace.TakeElevationNotice(),"Expected one notice");
        ClaudeWorkspace.ObserveExplicitSend(result with{StagingAttempted=true});
        Require(!ClaudeWorkspace.TakeElevationNotice(),"Uncertain delivery prompted a resend");
        var photoFailure=new Fixture();var failing=photoFailure.Calls() with{Type=_=>throw new ClaudeNativeTerminal.ConsoleFailure("native_console_clipboard_format_unconfirmed")};
        result=await ClaudeNativeSend.SendAsync(failing,text,default);
        Require(result.FailureStage=="native_console_clipboard_format_unconfirmed"&&result.StagingAttempted&&!result.SubmitAttempted&&photoFailure.Submits==0,"Paste stage was lost or submitted");
        Console.WriteLine($"CLAUDE_NATIVE_SEND_SELF_TEST_OK {count} draft/identity/authorization/single-dispatch/unknown-delivery guards; no native client contacted");
    }

    private static void ProbeCache()
    {
        var cache=new ClaudeNativeTerminal.InputProbe();
        long now=0;
        int calls=0;
        ClaudeNativeTerminal.View Inspect(){
            Interlocked.Increment(ref calls);
            Thread.Sleep(20);
            return new("",0,"test",true);
        }
        var idle=cache.Check(Inspect,false,false,false,()=>now);
        if(idle.Available||calls!=0)throw new InvalidOperationException("A cache-only read spawned a probe");
        Parallel.For(0,12,_=>{
            var result=cache.Check(Inspect,true,false,false,()=>now);
            if(!result.Available||!result.Blank)throw new InvalidOperationException("Shared probe lost blank-console evidence");
        });
        if(calls!=1)throw new InvalidOperationException("Concurrent terminal checks duplicated the helper");
        now=20000;
        if(!cache.Check(Inspect,true,false,false,()=>now).Available||calls!=1)
            throw new InvalidOperationException("Unselected terminal lost readiness or probed before its interval");
        ClaudeNativeTerminal.View Unavailable(){calls++;throw new IOException("synthetic failure");}
        cache.Check(Unavailable,true,true,false,()=>now);
        now+=1000;
        if(cache.Check(Inspect,true,false,false,()=>now).Available||calls!=2||!cache.Check(Inspect,true,true,true,()=>now).Available||calls!=3)
            throw new InvalidOperationException("Background backoff delayed a newly selected terminal");
        now+=60000;
        if(!cache.Check(Inspect,true,false,false,()=>now).Available||calls!=4)
            throw new InvalidOperationException("Unselected terminal never refreshed after its interval");
    }
}
