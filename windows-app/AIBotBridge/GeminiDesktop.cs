using System.Text;
using System.Text.Json;

namespace AIBotBridge;

// Only the App's primary transcript is eligible. Never enumerate nested agents,
// transcript_full, or paths supplied by the device.
internal sealed class GeminiDesktop(string home,Func<bool>? isRunning=null)
{
    internal static GeminiDesktop Local => new(AppPaths.GetFolderPath(Environment.SpecialFolder.UserProfile));
    private readonly string root=Path.Combine(home,".gemini","antigravity");
    private string Brain=>Path.Combine(root,"brain");
    private const string Prefix="app:";
    internal static bool IsApp(AntigravitySessionChoice choice)=>choice.Id.StartsWith(Prefix,StringComparison.Ordinal);
    private static bool Link(string path)=>(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0;
    private static bool Unreadable(Exception e)=>e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException;
    private FileInfo? Log(string id)
    {
        if(!Guid.TryParseExact(id,"D",out _)||Link(Path.GetDirectoryName(root)!)||Link(root)||Link(Brain))return null;
        string path=Brain;
        foreach(var part in new[]{id,".system_generated","logs","transcript.jsonl"}){
            path=Path.Combine(path,part);
            if(Link(path))return null;
        }
        var file=new FileInfo(path);
        return file.Exists && file.Length>0 ? file:null;
    }
    private string IndexPath=>Path.Combine(root,"conversation_summaries.db");
    private Dictionary<string,GeminiIndex.Entry>? Index(bool names,string? activeId=null){
        if(!Directory.Exists(root)||Link(root)||Link(Path.GetDirectoryName(root)!))return null;
        return GeminiIndex.Read(IndexPath,names,activeId);
    }
    private IEnumerable<(string Id,FileInfo File)> Logs(Dictionary<string,GeminiIndex.Entry>? index)
    {
        if(!Directory.Exists(Brain)||Link(Brain)||Link(root)||Link(Path.GetDirectoryName(root)!))yield break;
        if(index==null&&File.Exists(IndexPath))yield break;
        foreach(var path in Directory.EnumerateDirectories(Brain)){
            var id=Path.GetFileName(path);
            if(index!=null&&!index.ContainsKey(id))continue;
            FileInfo? file;
            try {file=Log(id);}catch(Exception e) when(Unreadable(e)){continue;}
            if(file!=null)yield return (id,file);
        }
    }
    internal bool CanReply(AntigravitySessionChoice choice)
    {
        if(!IsApp(choice))return false;
        string id=choice.Id[Prefix.Length..];
        try {
            return Index(true)?.GetValueOrDefault(id) is {Killed:false,Busy:false,State:"CASCADE_RUN_STATUS_IDLE"} info &&
                AntigravityAcp.SameDirectory(info.Workspace.Length==0?Brain:info.Workspace,choice.Directory) &&
                Log(id) is {} file && choice.UpdatedAt==file.LastWriteTimeUtc;
        }catch(Exception e) when(Unreadable(e)){return false;}
    }

    internal AntigravitySessionList Catalog()
    {
        try {
            var index=Index(true);
            if(index==null&&File.Exists(IndexPath))return new(AntigravitySessionState.Unavailable,[]);
            var choices=Logs(index).OrderByDescending(x=>x.File.LastWriteTimeUtc).Take(96)
                .Select(x=>{
                    var info=index?.GetValueOrDefault(x.Id);
                    var title=AntigravityPreviewText.Safe(info?.Title,AntigravityPreviewText.TitleBytes);
                    return new AntigravitySessionChoice(Prefix+x.Id,info?.Workspace is {Length:>0} path?path:Brain,
                        title??$"Gemini {x.File.LastWriteTime:MM-dd HH:mm}",x.File.LastWriteTimeUtc);
                }).ToArray();
            return new(AntigravitySessionState.Connected,choices);
        }catch(Exception e) when(Unreadable(e)){return new(AntigravitySessionState.Unavailable,[]);}
    }
    // An incomplete last line may still be under construction. Never act on it.
    private static IEnumerable<JsonElement> Read(FileInfo file,int budget,Func<bool>? current=null)
    {
        using var stream=new FileStream(file.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        long end=stream.Length;
        stream.Position=Math.Max(0,end-budget);
        bool skip=stream.Position>0;
        var bytes=new byte[checked((int)(end-stream.Position))];
        stream.ReadExactly(bytes);
        for(int start=0;start<bytes.Length;){
            if(current?.Invoke()==false)yield break;
            int next=Array.IndexOf(bytes,(byte)'\n',start);
            if(next<0)yield break;
            int offset=start;start=next+1;
            if(skip){skip=false;continue;}
            if(next-offset is 0 or > 1024*1024)continue;
            JsonDocument doc;
            try {doc=JsonDocument.Parse(bytes.AsMemory(offset,next-offset));}
            catch(JsonException){continue;}
            using(doc)if(doc.RootElement.ValueKind==JsonValueKind.Object)yield return doc.RootElement;
        }
    }
    private static string Get(JsonElement row,string key)=>row.TryGetProperty(key,out var v)&&v.ValueKind==JsonValueKind.String?v.GetString()!:"";
    private static bool User(JsonElement row)=>Get(row,"source")=="USER_EXPLICIT"&&Get(row,"type")=="USER_INPUT";
    private static bool Answer(JsonElement row)=>Get(row,"source")=="MODEL"&&Get(row,"type")=="PLANNER_RESPONSE"&&
        Get(row,"status")=="DONE"&&Get(row,"content").Length!=0&&
        (!row.TryGetProperty("tool_calls",out var calls)||calls.ValueKind==JsonValueKind.Array&&calls.GetArrayLength()==0);
    private static string? Question(string text)
    {
        const string open="<USER_REQUEST>",close="</USER_REQUEST>";
        int start=text.IndexOf(open,StringComparison.Ordinal),end=text.IndexOf(close,StringComparison.Ordinal);
        if(start<0||end<start+open.Length||start!=text.LastIndexOf(open,StringComparison.Ordinal)||
           end!=text.LastIndexOf(close,StringComparison.Ordinal))return null;
        return text[(start+open.Length)..end].Trim();
    }
    // The App can append USER_INPUT even if its CLI acknowledgement is lost.
    // Only the first NEW explicit step of this exact transcript can confirm it.
    internal long LastStep(Guid id)
    {
        try {
            return Log(id.ToString("D")) is {} file ? Read(file,AntigravityAcp.MaxReplayBytes)
                .Select(Step).DefaultIfEmpty(-1).Max():-1;
        }catch(Exception e) when(Unreadable(e)){return -1;}
    }
    private static long Step(JsonElement row)=>row.TryGetProperty("step_index",out var value)&&
        value.ValueKind==JsonValueKind.Number&&value.TryGetInt64(out long step)?step:-1;
    internal bool ConfirmUserStep(Guid id,long previous,string text)
    {
        if(previous<0)return false;
        try {
            if(Log(id.ToString("D")) is not {} file)return false;
            foreach(var row in Read(file,AntigravityAcp.MaxReplayBytes)){
                if(Step(row)<=previous||!User(row))continue;
                return Get(row,"status")=="DONE"&&
                    (!row.TryGetProperty("truncated_fields",out var fields)||
                        fields.ValueKind==JsonValueKind.Array&&!fields.EnumerateArray().Any(x=>x.ToString()=="content"))&&
                    Question(Get(row,"content"))?.ReplaceLineEndings()==text.Trim().ReplaceLineEndings();
            }
        }catch(Exception e) when(Unreadable(e)){return false;}
        return false;
    }
    internal static async Task<string> ReplyAsync(Guid id,string? message,Func<bool>? current)
    {
        if(message is null)return await GeminiChannel.Exchange();
        var app=Local;
        long previous=app.LastStep(id);
        if(previous<0)return "failed";
        string state=await GeminiChannel.Exchange(id,message,current);
        if(state!="unknown")return state;
        for(int i=0;i<13;i++){
            if(i>0)await Task.Delay(400);
            if(app.ConfirmUserStep(id,previous,message))return "sent";
        }
        return "unknown";
    }

    internal AntigravitySessionReplay? Load(AntigravitySessionChoice choice,Func<bool> current)
    {
        if(!IsApp(choice)||!current())return null;
        try {
            var file=Log(choice.Id[Prefix.Length..]);
            if(file==null)return null;
            var messages=new Queue<AntigravityApprovedMessage>();
            bool filtered=false,truncated=file.Length>AntigravityAcp.MaxReplayBytes;
            int size=0,turn=-1;
            foreach(var row in Read(file,AntigravityAcp.MaxReplayBytes,current)){
                bool user=User(row);
                if(user)turn++;
                else if(!Answer(row))continue;
                if(turn<0)continue;
                string? content=user?Question(Get(row,"content")):Get(row,"content");
                bool clipped=row.TryGetProperty("truncated_fields",out var cut)&&cut.ValueKind==JsonValueKind.Array&&
                    cut.EnumerateArray().Any(x=>x.ToString()=="content");
                string? text;
                if(user){
                    if(clipped){truncated=true;continue;}
                    text=AntigravityPreviewText.SafeHistory(content?.Replace("\r\n","\n"));
                }else{
                    text=AntigravityPreviewText.DesktopAnswer(content!,clipped,out bool omitted,out bool shortened);
                    filtered|=omitted;truncated|=shortened;
                }
                if(text is null){filtered=true;continue;}
                messages.Enqueue(new(user?"user":"assistant",text,turn));
                size+=Encoding.UTF8.GetByteCount(text);
                while(messages.Count>AntigravityPreviewText.HistoryMessages||size>AntigravityPreviewText.HistorySessionBytes){
                    truncated=true;size-=Encoding.UTF8.GetByteCount(messages.Dequeue().Text);
                }
            }
            var visible=messages.GroupBy(m=>m.Turn).SelectMany((g,i)=>g.Select(m=>m with {Turn=i})).ToArray();
            return current()?new(AntigravitySessionState.Connected,choice.Title,visible,filtered||visible.Length==0,truncated):null;
        }catch(Exception e) when(Unreadable(e)){return null;}
    }

    private sealed record Sample(long Length,DateTime Updated,string State,long Step,long EventAt,long PromptAt);
    private readonly Dictionary<string,long> pending=new();
    private readonly HashSet<string> observedBusy=new();
    private long epochStart=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    private readonly Dictionary<string,Sample> previous=new();
    private readonly HashSet<(string Id,long Step,long At)> emitted=[];
    private long sequence,completedAt;

    private static Sample? Tail(FileInfo file)
    {
        Sample? last=null; long prompt=0;
        foreach(var row in Read(file,65536)){
            if(!DateTimeOffset.TryParse(Get(row,"created_at"),out var at)||
               !row.TryGetProperty("step_index",out var idx)||idx.ValueKind!=JsonValueKind.Number||!idx.TryGetInt64(out var step))continue;
            var state=Get(row,"status") switch {
                "CANCELED" or "ERROR" or "FAILED"=>"idle",
                _ when Answer(row)=>"done",
                _ when User(row)||Get(row,"source")=="MODEL"=>"working",
                _=>null
            };
            if(state==null || last!=null && (step<last.Step || at.ToUnixTimeMilliseconds()<last.EventAt ||
               step==last.Step && last.State!="working" && state=="working"))continue;
            if(User(row))prompt=at.ToUnixTimeMilliseconds();
            last=new(file.Length,file.LastWriteTimeUtc,state,step,at.ToUnixTimeMilliseconds(),prompt);
            if(state!="working")prompt=0;
        }
        return last;
    }
    // Hint only. Never project a title, change authorization or publish from file metadata.
    internal bool FocusChanged(Focus focus)
    {
        if(!focus.Id.StartsWith(Prefix,StringComparison.Ordinal))return false;
        var id=focus.Id[Prefix.Length..];
        try{
            if(!previous.TryGetValue(id,out var last))return true;
            var file=Log(id);
            return file==null || file.Length!=last.Length || file.LastWriteTimeUtc!=last.Updated;
        }catch(Exception e) when(Unreadable(e)){return true;}
    }
    // Called exclusively by the existing background scanner, never the UI thread.
    internal sealed record Focus(string Id,string Directory,string Key,string? Title,DateTimeOffset Sampled)
    {
        internal object? Projection(DateTimeOffset now,AntigravitySessionChoice[] menu,string? share)
        {
            if((now-Sampled).TotalSeconds is <0 or >=10)return null;
            bool Match(AntigravitySessionChoice c)=>c.Id==Id && string.Equals(c.Directory,Directory,StringComparison.OrdinalIgnoreCase);
            int row=Array.FindIndex(menu,Match);
            if(row>=0 && Array.FindLastIndex(menu,Match)==row && share is {Length:32})
                return new {key=Key,title=Title,grant=share[..16],row};
            return new {key=Key,title=Title};
        }
    }
    private (string Id,string Directory,string Key)? previousRoot;
    internal ToolState Capture(DateTimeOffset now,Dictionary<string,GeminiIndex.Entry>? suppliedIndex=null)
    {
        emitted.RemoveWhere(x=>now.ToUnixTimeMilliseconds()-x.At>=15000);
        // A quiet foreground client is still present. Transcript age only
        // bounds work evidence, never the lifetime of the desktop app.
        bool online=isRunning?.Invoke()??CodexLifecycleTracker.ClientRunning("Antigravity");
        var last=previousRoot;
        previousRoot=null;
        if(!online){
            pending.Clear();
            observedBusy.Clear();
            epochStart=now.ToUnixTimeMilliseconds();
            return new("offline",null,completedAt,sequence);
        }
        bool inferred=false;
        string? activeId=null;
        int running=0;
        long newest=0;
        var seen=new HashSet<string>();
        try {
            var index=suppliedIndex??Index(false);
            foreach(var (id,file) in Logs(index).OrderByDescending(x=>x.File.LastWriteTimeUtc).Take(96)){
                seen.Add(id);
                var info=index?.GetValueOrDefault(id);
                bool active=info is {Killed:false}&&(info.Busy||info.State=="CASCADE_RUN_STATUS_RUNNING");
                var modified=new DateTimeOffset(file.LastWriteTimeUtc);
                // The last step may be larger than the bounded tail or only partially flushed.
                if(info?.Killed==true){
                    pending.Remove(id);
                    observedBusy.Remove(id);
                }
                bool continuing=active && observedBusy.Contains(id);
                if(!active)observedBusy.Remove(id);
                if(active && now-modified>=TimeSpan.FromSeconds(-5) &&
                   (now-modified<TimeSpan.FromMinutes(10)||continuing)){
                    observedBusy.Add(id);
                    running++;
                    activeId=id;
                    newest=Math.Max(newest,modified.ToUnixTimeSeconds());
                }
                var old=previous.GetValueOrDefault(id);
                var item=old;
                if(old==null||old.Length!=file.Length||old.Updated!=file.LastWriteTimeUtc){
                    try{item=Tail(file);}catch(Exception e) when(Unreadable(e)){continue;}
                    if(item==null)continue;
                    if(item.EventAt>now.ToUnixTimeMilliseconds()+5000)continue;
                    if(old!=null && (item.Step<old.Step || item.EventAt<old.EventAt ||
                       item.Step==old.Step && old.State!="working" && item.State=="working"))continue;
                    previous[id]=item;
                }
                if(item==null||info?.Killed==true)continue;
                long ms=now.ToUnixTimeMilliseconds();
                // Both rows may first become visible in a single flush. Require an
                // advancing transcript, a new user step and a complete answer.
                bool batch=old!=null && item.Step>old.Step && item.Length>old.Length &&
                    item.PromptAt>Math.Max(old.EventAt,epochStart) && item.EventAt>=item.PromptAt &&
                    ms-item.PromptAt is >=0 and <600000 && ms-modified.ToUnixTimeMilliseconds() is >=0 and <15000;
                bool recent=item.EventAt>epochStart && ms-item.EventAt is >=0 and <15000;
                // A fresh explicit user event anchors activity to this exact, indexed root.
                // Neither file mtime nor an arbitrary model/tool row can start a turn.
                if(item.State=="idle")pending.Remove(id);
                if(item.PromptAt>epochStart && (ms-item.PromptAt is >=0 and <15000 || active && ms-item.PromptAt is >=0 and <600000) &&
                   item.State=="working" && info is {Killed:false,State:"CASCADE_RUN_STATUS_IDLE" or "CASCADE_RUN_STATUS_RUNNING"})
                    pending[id]=item.PromptAt;
                bool linked=pending.TryGetValue(id,out var startAt) && item.EventAt>=startAt &&
                    (item.PromptAt==0 || item.PromptAt==startAt);
                if(!active && item.State=="working" && linked && ms-item.EventAt is >=0 and <600000){
                    running++;
                    activeId=id;
                    inferred=true;
                }
                // created_at is the start of generation. A new terminal step on an
                // observed turn may be minutes old at first complete read.
                if(!active && item.State=="done" && ms>=item.EventAt){
                    if((recent || batch || linked && ms-startAt<86400000) && emitted.Add((id,item.Step,item.EventAt))){
                        sequence++;completedAt=now.ToUnixTimeSeconds();
                    }
                    pending.Remove(id);
                }
                newest=Math.Max(newest,item.EventAt/1000);
                if(info==null&&item.State=="working"&&now.ToUnixTimeSeconds()-item.EventAt/1000<600)running++;
            }
            observedBusy.RemoveWhere(id=>!seen.Contains(id));
            foreach(var id in pending.Keys.Where(id=>!seen.Contains(id)).ToArray())pending.Remove(id);
            foreach(var id in previous.Keys.Where(id=>!seen.Contains(id)).ToArray())previous.Remove(id);
        }catch(Exception e) when(Unreadable(e)){return new("idle",null,completedAt,sequence);}
        // Metadata is optional. A missing title column must never change activity sampling.
        Focus? focus=null;
        if(running==1 && activeId!=null){
            try{
                var info=(suppliedIndex??Index(true,activeId))?.GetValueOrDefault(activeId);
                if(info is {Killed:false} && (info.Busy||info.State=="CASCADE_RUN_STATUS_RUNNING"||inferred && info.State=="CASCADE_RUN_STATUS_IDLE")){
                    var id=Prefix+activeId;
                    var directory=info.Workspace.Length>0?info.Workspace:Brain;
                    var key=last is {} root && root.Id==id && root.Directory==directory?root.Key:Guid.NewGuid().ToString("N");
                    previousRoot=(id,directory,key);
                    focus=new(id,directory,key,AntigravityPreviewText.Safe(info.Title,96),now);
                }
            }catch(Exception e) when(Unreadable(e)){ /* Keep the independently proven working state. */ }
        }
        long age=Math.Max(0,now.ToUnixTimeSeconds()-newest);
        return new(running>0?"working":"idle",newest==0?null:age,completedAt,sequence,
            CompletionActive:sequence>0&&now.ToUnixTimeSeconds()-completedAt is >=0 and <8){Running=running,GeminiFocus=focus};
    }
}
