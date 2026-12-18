using System.Runtime.InteropServices;
using System.Text.Json;
using Receipt=AIBotBridge.Tab5CodexDeliveryReceipt;
using Rejected=AIBotBridge.Tab5CodexDesktop.Rejected;

namespace AIBotBridge;

// Windows desktops without the legacy broker still own their native editor.
// The read-only history is evidence, never a command channel.
internal static class Tab5CodexStoredSend
{
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    private static extern bool WaitNamedPipe(string name,uint timeout);
    internal static bool PipeAbsent()=>!WaitNamedPipe(@"\\.\pipe\codex-ipc",1)&&Marshal.GetLastWin32Error()==2;
    internal static bool Eligible(string operation,string expected,string[]? images,string? request)=>
        (operation=="send"&&expected==""||operation=="steer"&&Guid.TryParseExact(expected,"D",out var turn)&&turn!=Guid.Empty)&&
        images is null or {Length:0}&&Guid.TryParse(request,out var id)&&id!=Guid.Empty;
    internal static bool SendButton(string name)=>name is "Send" or "发送";

    internal static bool ActionAllowed(Receipt? prepared,string name)=>prepared?.StoredOrdinal is null ||
        (prepared.AppendAfter is null ? SendButton(name) : name is "Steer" or "Queue" or "引导" or "排队");

    internal sealed record UserItem(long Ordinal,string Id,string Body){
        internal Receipt.Marker Marker=>new(Ordinal,Receipt.Digest(Id));
    }
    internal sealed record Root(string Turn,long Ordinal,long Started,string Status,long? End,string Message,string Body){
        internal UserItem? Latest {get;init;}
        internal bool Active(long launch,long now)=>launch>0&&Started>=launch&&Started<=now&&
            Status=="inProgress"&&End is null&&Latest is not null;
        internal bool Idle(long launch,long now)=>launch>0&&Started>=launch&&Started<=now&&
            Status is "completed" or "failed" or "interrupted"&&End>=Started&&End<=now;
    }

    private static string? Owner(string task,bool requireWriter=true){
        long launch=Tab5CodexCatalog.DesktopLaunchTime();
        if(launch<=0||WindowsSessionLock.Read()!=false||!Tab5DesktopActivation.IsInteractive())return null;
        var home=Tab5CodexCatalog.HomePath;
        var dir=Path.Combine(home,"thread-writer-locks");
        if(!Guid.TryParseExact(task,"D",out var id)||id==Guid.Empty)return null;
        if(requireWriter&&!CodexLifecycleTracker.HasActiveWriter(dir,Path.Combine(dir,id.ToString("D")+".lock")))return null;
        return launch.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }
    internal static bool Waiting(string task)=>SessionActivityReader.TaskActivities.Any(a=>a.Id==task&&
        (a.State=="waiting"||a.CompanionState=="waiting"||a.WaitingKind.Length>0));

    internal static string? ActiveTurn(string task) {
        if(Tab5CodexReadState.ReadIdentity() is null||!long.TryParse(Owner(task),out long launch))return null;
        var root=Tab5CodexCatalog.ReadSendRoot(task,append:true);
        return root?.Active(launch,DateTimeOffset.UtcNow.ToUnixTimeSeconds())==true?root.Turn:null;
    }

    internal static bool SameRoot(Root root,Receipt before)=>root.Ordinal==before.StoredOrdinal&&
        root.Turn==before.Turn&&root.Started==before.Started&&before.Known.Contains(Receipt.Digest(root.Message));

    internal static bool IsCurrent(Root? root,Receipt before,long launch,long now)=>root is not null&&SameRoot(root,before)&&
        (before.AppendAfter is {} marker?root.Active(launch,now)&&root.Latest?.Marker==marker:CanUseNativeSend(root,launch,now));

    private static bool SameOwner(Receipt before)=>Tab5CodexReadState.ReadIdentity()?.Scope==before.Scope&&Owner(before.TaskId,before.AppendAfter is not null)==before.Owner;
    internal static bool Current(Receipt baseline){
        if(!SameOwner(baseline)||!long.TryParse(baseline.Owner,out var launch)||!PipeAbsent()||Waiting(baseline.TaskId))return false;
        var root=Tab5CodexCatalog.ReadSendRoot(baseline.TaskId,append:baseline.AppendAfter is not null);
        return IsCurrent(root,baseline,launch,DateTimeOffset.UtcNow.ToUnixTimeSeconds());
    }

    internal static bool CanStart(Root root,long launch,long now,string operation,string expected)=>
        operation=="send"&&expected.Length==0&&root.Idle(launch,now)||
        operation=="steer"&&root.Turn==expected&&root.Active(launch,now);

    // Stored history is a receipt cursor, not a live composer state. For
    // ordinary Send the bound native button decides the action type at Invoke.
    internal static bool CanUseNativeSend(Root root,long launch,long now)=>
        launch>0&&root.Started<=now&&!(root.Started>=launch&&root.Status=="inProgress"&&root.End is null);

    internal static bool CanUseStoredRequest(Root root,long launch,long now,string operation,string expected)=>
        operation=="send"&&expected.Length==0&&CanUseNativeSend(root,launch,now)||
        operation=="steer"&&CanStart(root,launch,now,operation,expected);

    internal static async Task<string> SendAsync(string task,string text,string operation,string expected,Action dispatch,Action<Receipt> capture,
        CancellationToken token,Func<bool>? authorized){
        if(authorized?.Invoke()!=true)throw new Rejected("unauthorized");
        bool append=operation=="steer";
        string? owner=Owner(task,append),scope=Tab5CodexReadState.ReadIdentity()?.Scope;
        var root=Tab5CodexCatalog.ReadSendRoot(task,append:append);
        if(owner is null||scope is null||root is null||!long.TryParse(owner,out var launch)||
            !CanUseStoredRequest(root,launch,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),operation,expected)) {
            if(!append&&owner is not null&&long.TryParse(owner,out long ownerLaunch)&&root?.Active(ownerLaunch,DateTimeOffset.UtcNow.ToUnixTimeSeconds())==true)
                throw new Rejected("turn_changed");
            throw new Rejected(append?"turn_changed":"delivery_baseline_unavailable");
        }
        if(Waiting(task))throw new Rejected("task_waiting_for_input");
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(token);limit.CancelAfter(4500);
        var local=Receipt.ReadLocal(task,text);
        var server=await Receipt.ReadServerAsync(task,text,limit.Token);
        if(local is null||server is null)throw new Rejected("delivery_baseline_unavailable");
        if(local.Known.Count!=0||server.Known.Count!=0)throw new Rejected("desktop_queue_not_empty");
        var baseline=new Receipt(task,owner,scope,Receipt.Digest(text),root.Turn,root.Started,
            [Receipt.Digest(root.Message)],[],local,server){StoredOrdinal=root.Ordinal,AppendAfter=root.Latest?.Marker};
        if(!Current(baseline))throw new Rejected("turn_changed");
        Task<bool> Same(CancellationToken ct)=>Task.FromResult(!ct.IsCancellationRequested&&Current(baseline));
        return await Tab5CodexComposer.AppendTaskAsync(task,text,root.Turn,dispatch,Same,capture,token,authorized,baseline);
    }

    internal static async Task<bool> QueuesStillEmptyAsync(string task,string text,CancellationToken token) {
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);deadline.CancelAfter(2000);
        return (await Receipt.ReadServerAsync(task,text,deadline.Token))?.Known.Count==0&&
            Receipt.ReadLocal(task,text)?.Known.Count==0;
    }

    internal static async Task<Receipt?> AfterAsync(string task,string text,Receipt before,CancellationToken token){
        token.ThrowIfCancellationRequested();
        if(task!=before.TaskId||!SameOwner(before)||before.StoredOrdinal is not long ordinal||
            Receipt.Digest(text)!=before.TextHash)return null;
        if(before.AppendAfter is not {} marker)return Match(Tab5CodexCatalog.ReadSendRoot(task,ordinal),text,before);
        var root=Tab5CodexCatalog.ReadSendRoot(task,marker.Ordinal,append:true);
        var after=await MatchAppendAsync(root,text,before,()=>Receipt.ReadLocal(task,text),
            ct=>Receipt.ReadServerAsync(task,text,ct),token);
        if(after is null||!SameOwner(before))return null;
        // The queue read can outlive the turn. Never attribute a later task's
        // queue entry to this request, or ignore a competing user message.
        var check=Tab5CodexCatalog.ReadSendRoot(task,append:true);
        return check is not null&&SameRoot(check,before)&&check.Latest?.Marker==root?.Latest?.Marker?after:null;
    }
    internal static async Task<Receipt?> MatchAppendAsync(Root? root,string text,Receipt before,
        Func<Receipt.Queue?> local,Func<CancellationToken,Task<Receipt.Queue?>> server,CancellationToken token) {
        if(before.AppendAfter is not {} marker||root?.Latest is not {} item||!SameRoot(root,before)||
            Receipt.Digest(text)!=before.TextHash)return null;
        if(item.Ordinal>marker.Ordinal)return MatchItem(item.Id,item.Body,text,before,before);
        if(item.Marker!=marker)return null;
        var after=await Receipt.CompleteAfterAsync(before with {Local=local(),Server=null},before,server,token);
        return after?.Confirm(before) is null?null:after;
    }
    internal static Receipt? Match(Root? root,string text,Receipt before){
        if(root is null||before.AppendAfter is not null||before.StoredOrdinal is not long n||root.Ordinal<=n||root.Turn==before.Turn||
            root.Started<before.Started||Receipt.Digest(text)!=before.TextHash||root.Body.Length==0)return null;
        return MatchItem(root.Message,root.Body,text,before,before with {StoredOrdinal=root.Ordinal,Turn=root.Turn,Started=root.Started});
    }
    private static Receipt? MatchItem(string id,string body,string text,Receipt before,Receipt observation){
        try {
            using var json=JsonDocument.Parse(body);
            var item=json.RootElement;
            if(Tab5CodexDesktop.Text(item,"type")!="userMessage"||Tab5CodexDesktop.Text(item,"id")!=id||
                !Receipt.MatchesInput(Tab5CodexDesktop.Child(item,"content"),text))return null;
            var ids=Receipt.Aliases(item,"clientId","clientUserMessageId","serverUserMessageId","serverClientUserMessageId");
            if(ids is null)return null;
            var after=observation with {Accepted=[ids],Local=null,Server=null};
            return after.Confirm(before) is not null?after:null;
        }catch(JsonException){return null;}
    }
}

internal static partial class Tab5CodexCatalog
{
    // Root and user marker share one read-only SQLite snapshot. Before a
    // press select metadata only. Afterwards expose only a newer user body.
    internal static Tab5CodexStoredSend.Root? ReadSendRoot(string task,long? after=null,bool append=false,string? home=null){
        if(!Guid.TryParseExact(task,"D",out var id)||id==Guid.Empty)return null;
        nint db=0,statement=0;
        try {
            var path=Path.Combine(home??HomePath,"thread_history_1.sqlite");
            if(!File.Exists(path)||(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0||
                sqlite3_open_v2(path,out db,1,0)!=0)return null;
            sqlite3_busy_timeout(db,100);
            var sequence=append?"u.rollout_ordinal":"t.rollout_ordinal";
            var body=after is long ordinal&&ordinal>=0?$"CASE WHEN {sequence}>{ordinal} THEN u.item_json END":"NULL";
            var selector=append?"""
                u.rollout_ordinal=(SELECT MAX(x.rollout_ordinal) FROM thread_items x
                    WHERE x.thread_id=t.thread_id AND x.turn_id=t.turn_id AND x.item_type='userMessage')
                """:"u.item_id=t.first_user_item_id";
            string query=$"""
                SELECT t.turn_id,t.rollout_ordinal,t.started_at,t.status,t.completed_at,t.first_user_item_id,
                       {body},{sequence},u.item_id,t.completed_at IS NULL
                FROM (SELECT * FROM thread_turns WHERE thread_id='{id:D}' AND root_turn_id=turn_id
                      ORDER BY rollout_ordinal DESC LIMIT 1) t
                JOIN thread_items u ON t.thread_id=u.thread_id AND t.turn_id=u.turn_id
                    AND u.item_type='userMessage' AND {selector}
                WHERE EXISTS (SELECT 1 FROM thread_items i WHERE i.thread_id=t.thread_id AND i.turn_id=t.turn_id
                    AND i.item_type='userMessage' AND i.item_id=t.first_user_item_id)
                """;
            if(sqlite3_prepare_v2(db,query,-1,out statement,0)!=0||sqlite3_step(statement)!=100)return null;
            string turn=Column(statement,0),message=Column(statement,5);
            if(!Guid.TryParseExact(turn,"D",out var turnId)||turnId==Guid.Empty||
                !Guid.TryParse(message,out var firstId)||firstId==Guid.Empty||
                !long.TryParse(Column(statement,1),out long n)||n<0||!long.TryParse(Column(statement,2),out long started)||started<=0)return null;
            long? end=null;
            if(Column(statement,9)!="1"){
                if(!long.TryParse(Column(statement,4),out long completed))return null;
                end=completed;
            }
            string json=Column(statement,6);
            Tab5CodexStoredSend.UserItem? latest=null;
            if(append){
                string item=Column(statement,8);
                if(!Guid.TryParseExact(item,"D",out var user)||user==Guid.Empty||
                    !long.TryParse(Column(statement,7),out long position)||position<0)return null;
                latest=new(position,item,json);
            }
            var result=new Tab5CodexStoredSend.Root(turn,n,started,Column(statement,3),end,message,append?"":json){Latest=latest};
            return sqlite3_step(statement)==101?result:null;
        }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or DllNotFoundException or EntryPointNotFoundException){return null;}
        finally{if(statement!=0)sqlite3_finalize(statement);if(db!=0)sqlite3_close(db);}
    }
}
