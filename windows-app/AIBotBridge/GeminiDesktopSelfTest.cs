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
        Console.WriteLine(JsonSerializer.Serialize(new {sessions=items.Count,pages=pages.Length,
            loaded=replies.Count(x=>x?.Messages.Count>0),users=replies.Sum(x=>x?.Messages.Count(m=>m.Role=="user")??0),
            assistants=replies.Sum(x=>x?.Messages.Count(m=>m.Role=="assistant")??0),status.State,status.CompletionSequence}));
    }
    internal static void Run()
    {
        static void Check(bool ok,string stage){if(!ok)throw new InvalidOperationException(stage);}
        var home=AppPaths.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var app=new GeminiDesktop(home);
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
        var indexed=new GeminiDesktop(home);
        var meta=new Dictionary<string,GeminiIndex.Entry>{{id,new("Demo","","CASCADE_RUN_STATUS_RUNNING",false,false)}};
        File.AppendAllText(one,Row(5,"PLANNER_RESPONSE","Ready"));
        Check(indexed.Capture(now.AddSeconds(6),meta) is {Running:1,CompletionSequence:0},"indexed busy");
        meta[id]=meta[id] with {State="CASCADE_RUN_STATUS_IDLE",Busy=true};
        Check(indexed.Capture(now.AddSeconds(7),meta).Running==1,"not fully idle");
        meta[id]=meta[id] with {Busy=false};
        Check(indexed.Capture(now.AddSeconds(8),meta) is {Running:0,CompletionSequence:1,CompletionActive:true},"indexed completion");
        Check(indexed.Capture(now.AddSeconds(9),meta).CompletionSequence==1,"no repeated alert");
        meta[id]=meta[id] with {Killed=true};
        File.AppendAllText(one,Row(10,"PLANNER_RESPONSE","Canceled"));
        Check(indexed.Capture(now.AddSeconds(11),meta).CompletionSequence==1,"killed");
        Check(indexed.Capture(now.AddSeconds(12),new()).State=="offline","archived");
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
