using System.Text;
using System.Text.Json;

namespace AIBotBridge;

internal static class GeminiDesktopSelfTest
{
    internal static void Inspect()
    {
        var app=GeminiDesktop.Local;
        var items=app.Catalog().Choices;
        var pages=Tab5Service.GeminiPages(items);
        var replies=items.Select(c=>app.Load(c,()=>true)).ToArray();
        var status=app.Capture(DateTimeOffset.UtcNow);
        int turns=0,paired=0,userOnly=0,readPages=0,answerPages=0,missing=0;
        foreach(var reply in replies){
            if(reply is null||reply.Messages.Count==0)continue;
            var frozen=new AntigravityTab5ReviewedShare();
            object owner=new(),pair=new();
            var preview=new AntigravityApprovedPreview("Gemini",reply.Messages,reply.Filtered,reply.Truncated);
            if(!frozen.Begin(owner,pair,"local",true,[preview],10))throw new InvalidOperationException("Invalid App replay");
            var catalog=frozen.ReadCatalog(pair,"local",10)!;
            var entry=catalog.Sessions.Single();
            foreach(var group in reply.Messages.GroupBy(m=>m.Turn)){
                turns++;
                bool user=group.Any(m=>m.Role=="user"),answer=group.Any(m=>m.Role=="assistant");
                if(user&&answer)paired++;
                if(user&&!answer)userOnly++;
                var text=new StringBuilder();
                for(int page=0;;page++){
                    var history=frozen.ReadHistory(pair,"local",catalog.Share,entry.Id,entry.Snapshot,group.Key,page,10)!;
                    readPages++;
                    if(history.Entries.Any(e=>e.Role=="assistant"))answerPages++;
                    foreach(var fragment in history.Entries)text.Append(fragment.Text);
                    if(page+1==history.PageCount)break;
                }
                if(text.ToString()!=string.Concat(group.Select(m=>m.Text)))missing++;
            }
        }
        Console.WriteLine(JsonSerializer.Serialize(new {sessions=items.Count,pages=pages.Length,turns,paired,userOnly,readPages,answerPages,missing,
            loaded=replies.Count(x=>x?.Messages.Count>0),users=replies.Sum(x=>x?.Messages.Count(m=>m.Role=="user")??0),
            assistants=replies.Sum(x=>x?.Messages.Count(m=>m.Role=="assistant")??0),status.State,status.CompletionSequence}));
    }
    internal static void Run()
    {
        static void Check(bool ok,string stage){if(!ok)throw new InvalidOperationException(stage);}
        var home=AppPaths.GetFolderPath(Environment.SpecialFolder.UserProfile);
        bool online=true;
        var app=new GeminiDesktop(home,()=>online);
        Check(app.Capture(DateTimeOffset.UtcNow).State=="idle","open app with no history");
        Check(SessionActivityReader.ClaudeState(true,false,40000)=="idle"&&
              SessionActivityReader.ClaudeState(false,false,10)=="offline"&&
              SessionActivityReader.ClaudeState(true,true,5)=="idle"&&
              SessionActivityReader.ClaudeState(true,false,5)=="working","Claude presence and explicit idle");
        var now=DateTimeOffset.UtcNow.AddSeconds(2);
        string FileFor()=>Path.Combine(Directory.CreateDirectory(Path.Combine(home,".gemini","antigravity","brain",
            Guid.NewGuid().ToString(),".system_generated","logs")).FullName,"transcript.jsonl");
        var one=FileFor();var two=FileFor();
        string Row(int step,string type,string text,string status="DONE")=>JsonSerializer.Serialize(new{
            step_index=step,created_at=now.AddSeconds(step).ToString("O"),source=type=="USER_INPUT"?"USER_EXPLICIT":"MODEL",
            type,content=text,status,thinking="PRIVATE"})+"\n";
        var prompt=Row(0,"USER_INPUT","<USER_REQUEST>问题</USER_REQUEST><ADDITIONAL_METADATA>PRIVATE");
        File.WriteAllText(one,prompt+Row(1,"GENERIC","PRIVATE"));File.WriteAllText(two,prompt);
        Check(app.Capture(now.AddSeconds(1)).State=="working","working");
        var answer=Row(2,"PLANNER_RESPONSE","公开回复");
        File.AppendAllText(one,answer.TrimEnd());
        Check(app.Capture(now.AddSeconds(2)).CompletionSequence==0,"partial");
        File.AppendAllText(one,"\n");
        var s=app.Capture(now.AddSeconds(3));
        Check(s.State=="working"&&s.CompletionSequence==1&&s.CompletionActive,"concurrent");
        File.AppendAllText(two,Row(3,"GENERIC","PRIVATE","CANCELED"));
        Check(app.Capture(now.AddSeconds(4)) is {State:"idle",CompletionSequence:1},"cancel");
        File.AppendAllText(one,Row(4,"PLANNER_RESPONSE","password PRIVATE"));
        var item=app.Catalog().Choices.Single(c=>c.Id.Contains(new FileInfo(one).Directory!.Parent!.Parent!.Name));
        var replay=app.Load(item,()=>true);
        Check(replay is {Filtered:true}&&replay.Messages.Select(m=>m.Text).SequenceEqual(new[]{"问题","公开回复"}),"privacy");
        Check(app.Load(item,()=>false)==null && app.Load(new("app:..",home,null),()=>true)==null,"revoked");
        Check(app.Capture(now.AddSeconds(30)).CompletionActive==false,"expiry");
        Check(GeminiIndex.Workspace("file:///c%3A/Work/My%20Demo")=="C:/Work/My Demo"&&
            GeminiIndex.Workspace("file://remote/share/private")==""&&GeminiIndex.Workspace("https://example.com")=="","local workspace only");
        var id=item.Id[4..];
        var isolated=FileFor();
        var target=Guid.Parse(Directory.GetParent(isolated)!.Parent!.Parent!.Name);
        File.WriteAllText(isolated,prompt+answer);
        long marker=app.LastStep(target);
        Check(marker==2&&!app.ConfirmUserStep(target,marker,"问题"),"old text cannot confirm");
        File.AppendAllText(isolated,Row(3,"USER_INPUT","<USER_REQUEST>问题</USER_REQUEST>").TrimEnd());
        Check(!app.ConfirmUserStep(target,marker,"问题"),"partial input cannot confirm");
        File.AppendAllText(isolated,"\n"+Row(4,"USER_INPUT","<USER_REQUEST>other</USER_REQUEST>"));
        Check(app.ConfirmUserStep(target,marker,"问题")&&!app.ConfirmUserStep(target,marker,"other")&&
            !app.ConfirmUserStep(Guid.NewGuid(),marker,"问题"),"same target, first new user step only");
        File.Delete(isolated);
        var indexed=new GeminiDesktop(home,()=>online);
        var meta=new Dictionary<string,GeminiIndex.Entry>{{id,new("Demo","","CASCADE_RUN_STATUS_RUNNING",false,false)}};
        File.AppendAllText(one,Row(5,"PLANNER_RESPONSE","Ready"));
        var working=indexed.Capture(now.AddSeconds(6),meta);
        var focus=working.GeminiFocus??throw new InvalidOperationException("Missing active root");
        var same=new AntigravitySessionChoice("app:"+Guid.NewGuid(),item.Directory,"Demo");
        var view=JsonSerializer.SerializeToElement(focus.Projection(now.AddSeconds(7),[same,item],new string('a',32)));
        Check(view.GetProperty("row").GetInt32()==1 && view.GetProperty("title").GetString()=="Demo" &&
            !view.ToString().Contains(id) && !JsonSerializer.Serialize(working,JsonDefaults.Options).Contains(focus.Key),"opaque exact active row");
        Check(!JsonSerializer.SerializeToElement(focus.Projection(now.AddSeconds(7),[same],new string('a',32))).TryGetProperty("row",out _) &&
            focus.Projection(now.AddSeconds(20),[item],new string('a',32))==null,"no title matching or stale selection");
        Check(indexed.Capture(now.AddSeconds(6),meta) is {Running:1,CompletionSequence:0},"indexed busy");
        meta[id]=meta[id] with {State="CASCADE_RUN_STATUS_IDLE",Busy=true};
        Check(indexed.Capture(now.AddSeconds(7),meta).Running==1,"not fully idle");
        meta[id]=meta[id] with {Busy=false};
        Check(indexed.Capture(now.AddSeconds(8),meta) is {Running:0,GeminiFocus:null,CompletionSequence:1,CompletionActive:true},"indexed completion");
        Check(indexed.Capture(now.AddSeconds(9),meta).CompletionSequence==1,"no repeated alert");
        meta[id]=meta[id] with {Killed=true};
        File.AppendAllText(one,Row(10,"PLANNER_RESPONSE","Canceled"));
        Check(indexed.Capture(now.AddSeconds(11),meta).CompletionSequence==1,"killed");
        Check(indexed.Capture(now.AddSeconds(12),new()) is {State:"idle",Running:0,AgeSeconds:null},"archived sessions hidden, app still ready");
        Check(indexed.Capture(now.AddHours(12),meta).State=="idle","long idle is not offline");
        online=false;
        Check(indexed.Capture(now.AddHours(12),meta).State=="offline","client exit");
        online=true;
        Check(indexed.Capture(now.AddHours(12),meta).State=="idle","quiet restart");
        // All times are simulated. The completion timestamp is the step start.
        var slow=new GeminiDesktop(home,()=>online);
        var root=FileFor();
        var keyId=new FileInfo(root).Directory!.Parent!.Parent!.Name;
        var roots=new Dictionary<string,GeminiIndex.Entry>{
            [keyId]=new("Demo","","CASCADE_RUN_STATUS_IDLE",false,false),
            [id]=new("Demo","","CASCADE_RUN_STATUS_IDLE",false,true)};
        ToolState Tick(int second,string append=""){
            if(append.Length>0){
                File.AppendAllText(root,append);
                File.SetLastWriteTimeUtc(root,now.AddSeconds(second).UtcDateTime);
            }
            return slow.Capture(now.AddSeconds(second),roots);
        }
        Check(Tick(20,Row(20,"USER_INPUT","test")).GeminiFocus?.Id=="app:"+keyId,"idle index user event");
        Check(Tick(39).Running==1,"quiet turn");
        Check(Tick(41,Row(21,"PLANNER_RESPONSE","test")) is {Running:0,CompletionSequence:1,CompletionActive:true},"20s reply");
        Check(Tick(80).CompletionSequence==1,"no replay after TTL");
        Check(Tick(90,Row(89,"USER_INPUT","test")+Row(90,"PLANNER_RESPONSE","test")).CompletionSequence==2,"batched rows");
        Check(Tick(150,Row(91,"PLANNER_RESPONSE","late")).CompletionSequence==2,"unrelated delayed row");
        Check(Tick(155,Row(155,"USER_INPUT","test")).Running==1,"next turn");
        roots[keyId]=roots[keyId] with {Busy=true};
        Check(Tick(156).Running==1 && Tick(850).Running==1,"observed long busy");
        Check(Tick(851,Row(156,"PLANNER_RESPONSE","end")).CompletionSequence==2,"busy waits");
        roots[keyId]=roots[keyId] with {Busy=false};
        Check(Tick(852).CompletionSequence==3,"long completion");
        Check(Tick(855,Row(855,"USER_INPUT","test")).Running==1,"new activity");
        online=false;
        Check(Tick(856).State=="offline","offline clears activity");
        online=true;
        Check(Tick(857).GeminiFocus==null,"no resurrection");
        Check(Tick(885,Row(856,"PLANNER_RESPONSE","late")).CompletionSequence==3,"offline late event");
        Check(Tick(886,Row(886,"USER_INPUT","test")).Running==1,"resume");
        Check(Tick(888,Row(887,"GENERIC","","CANCELED")).Running==0,"cancel fallback");
        Check(Tick(890,Row(890,"USER_INPUT","test")).Running==1,"repeat");
        roots[id]=roots[id] with {Killed=false,Busy=true};
        File.SetLastWriteTimeUtc(one,now.AddSeconds(891).UtcDateTime);
        Check(Tick(891) is {Running:2,GeminiFocus:null},"same title two active roots");
        roots[id]=roots[id] with {Busy=false,Killed=true};
        Check(Tick(892).GeminiFocus?.Id=="app:"+keyId,"exact root recovered");
        Check(Tick(895,Row(893,"PLANNER_RESPONSE","done")).CompletionSequence==4,"newer step");
        Check(Tick(896,Row(891,"USER_INPUT","out of order")).Running==0,"old step cannot restart");
        Check(Tick(920,Row(899,"USER_INPUT","prompt")+Row(900,"PLANNER_RESPONSE","ok")).CompletionSequence==5,"one flush after 20 seconds");
        Check(Tick(960).CompletionSequence==5,"no stale batch");
        Check(Tick(970,Row(902,"GENERIC","tool")).Running==0,"tool alone");
        Check(Tick(980,Row(980,"USER_INPUT","test")).Running==1,"before revoke");
        roots[keyId]=roots[keyId] with {Killed=true};
        Check(Tick(981).GeminiFocus==null,"revoked during inference");
        File.Delete(root);
        var mixed=Row(5,"USER_INPUT","<USER_REQUEST>第二轮</USER_REQUEST>")+
            Row(6,"PLANNER_RESPONSE","开头\n请看 [项目](https://example.test/private) 和 `README.md`。\n"+
                "password: SECRET\n```\nHIDDEN\n```\n结尾\n本地 `C:\\PRIVATE\\data` 已检查")+
            Row(7,"USER_INPUT","<USER_REQUEST>第三轮</USER_REQUEST>")+
            JsonSerializer.Serialize(new {source="MODEL",type="PLANNER_RESPONSE",status="DONE",
                content="可见段落\n尚未完成的 PRIVATE",truncated_fields=new[]{"content"}})+"\n"+
            JsonSerializer.Serialize(new {source="MODEL",type="PLANNER_RESPONSE",status="DONE",
                content="PRIVATE",tool_calls=new[]{"private"}})+"\n";
        var path=FileFor();
        File.WriteAllText(path,prompt+answer+mixed);
        var choice=app.Catalog().Choices.Single(c=>c.Id.EndsWith(new FileInfo(path).Directory!.Parent!.Parent!.Name));
        var history=app.Load(choice,()=>true)!;
        Check(history.Filtered&&history.Truncated&&history.Messages.Select(m=>m.Turn).SequenceEqual(new[]{0,0,1,1,2,2})&&
            history.Messages.Select(m=>m.Role).SequenceEqual(new[]{"user","assistant","user","assistant","user","assistant"}),"paired user and model turns");
        string shown=history.Messages[3].Text;
        Check(shown.Contains("开头")&&shown.Contains("项目")&&shown.Contains("README.md")&&shown.Contains("结尾")&&
            history.Messages[5].Text.StartsWith("可见段落")&&
            history.Messages.All(m=>new[]{"SECRET","HIDDEN","private","PRIVATE","example.test"}.All(s=>!m.Text.Contains(s))&&
                AntigravityPreviewText.SafeHistory(m.Text)==m.Text),"safe prose survives mixed content and clipping");
        Check(AntigravityPreviewText.DesktopAnswer("password:\nABC123\n普通结论",false,out _,out _) is {} tail&&
              tail.Contains("普通结论")&&!tail.Contains("ABC123"),"separate sensitive value");
        Check(AntigravityPreviewText.DesktopAnswer("开头\n"+new string('界',6000),false,out _,out bool shortened) is {} bounded&&
            bounded.StartsWith("开头")&&shortened&&Encoding.UTF8.GetByteCount(bounded)<=AntigravityPreviewText.HistoryMessageBytes,"UTF8 bound");
        Directory.CreateDirectory("artifacts");
        for(int i=0;i<3;i++){
            var stamp=DateTimeOffset.FromUnixTimeMilliseconds(1700000000410);
            var idle=new ToolState("idle",null);
            var preview=new StatusSnapshot(1,"12:00",stamp.ToUnixTimeSeconds(),0,stamp,idle,idle,
                Gemini:new(i==0?"idle":"working",0));
            if(i==2)preview=preview with {Gemini=new("idle",0,CompletionActive:true)};
            using var bitmap=new Bitmap(240,240);
            using(var graphics=Graphics.FromImage(bitmap)){graphics.Clear(Color.Black);MirrorForm.DrawPet(graphics,preview);}
            bitmap.Save(Path.Combine("artifacts",$"orbit-{i}.png"),System.Drawing.Imaging.ImageFormat.Png);
        }
        Console.WriteLine("Gemini desktop passed");
    }
}
