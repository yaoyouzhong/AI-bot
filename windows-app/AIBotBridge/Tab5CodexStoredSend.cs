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
        operation=="send"&&expected==""&&images is null or {Length:0}&&Guid.TryParse(request,out var id)&&id!=Guid.Empty;
    internal static bool SendButton(string name)=>name is "Send" or "发送";

    internal sealed record Root(string Turn,long Ordinal,long Started,string Status,long? End,string Message,string Body){
        internal bool Idle(long launch,long now)=>launch>0&&Started>=launch&&Started<=now&&
            Status is "completed" or "failed" or "interrupted"&&End>=Started&&End<=now;
    }

    private static string? Owner(string task){
        long launch=Tab5CodexCatalog.DesktopLaunchTime();
        if(launch<=0||WindowsSessionLock.Read()!=false||!Tab5DesktopActivation.IsInteractive())return null;
        var home=Tab5CodexCatalog.HomePath;
        var dir=Path.Combine(home,"thread-writer-locks");
        if(!Guid.TryParseExact(task,"D",out var id)||!CodexLifecycleTracker.HasActiveWriter(dir,Path.Combine(dir,id.ToString("D")+".lock")))return null;
        return launch.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }
    internal static bool Current(Receipt baseline){
        if(baseline.StoredOrdinal is not long n || baseline.Scope!=Tab5CodexReadState.ReadIdentity()?.Scope ||
            Owner(baseline.TaskId)!=baseline.Owner||!long.TryParse(baseline.Owner,out var launch))return false;
        var root=Tab5CodexCatalog.ReadSendRoot(baseline.TaskId);
        return root is not null&&root.Ordinal==n&&root.Turn==baseline.Turn&&root.Started==baseline.Started&&
            root.Idle(launch,DateTimeOffset.UtcNow.ToUnixTimeSeconds())&&baseline.Known.Contains(Receipt.Digest(root.Message));
    }

    internal static async Task<string> SendAsync(string task,string text,Action dispatch,Action<Receipt> capture,
        CancellationToken token,Func<bool>? authorized){
        if(authorized?.Invoke()!=true)throw new Rejected("unauthorized");
        string? owner=Owner(task),scope=Tab5CodexReadState.ReadIdentity()?.Scope;
        var root=Tab5CodexCatalog.ReadSendRoot(task);
        if(owner is null||scope is null||root is null||!long.TryParse(owner,out var launch)||
            !root.Idle(launch,DateTimeOffset.UtcNow.ToUnixTimeSeconds()))throw new Rejected("task_busy_or_state_unknown");
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(token);limit.CancelAfter(4500);
        var local=Receipt.ReadLocal(task,text);
        var server=await Receipt.ReadServerAsync(task,text,limit.Token);
        if(local is null||server is null)throw new Rejected("delivery_baseline_unavailable");
        if(local.Known.Count!=0||server.Known.Count!=0)throw new Rejected("task_busy_or_state_unknown");
        var baseline=new Receipt(task,owner,scope,Receipt.Digest(text),root.Turn,root.Started,
            [Receipt.Digest(root.Message)],[],local,server){StoredOrdinal=root.Ordinal};
        if(!Current(baseline))throw new Rejected("turn_changed");
        Task<bool> Same(CancellationToken ct)=>Task.FromResult(!ct.IsCancellationRequested&&Current(baseline));
        return await Tab5CodexComposer.AppendTaskAsync(task,text,root.Turn,dispatch,Same,capture,token,authorized,baseline);
    }

    internal static Receipt? After(string task,string text,Receipt before,CancellationToken token){
        token.ThrowIfCancellationRequested();
        if(task!=before.TaskId||Owner(task)!=before.Owner||Tab5CodexReadState.ReadIdentity()?.Scope!=before.Scope||
            before.StoredOrdinal is not long ordinal)return null;
        return Match(Tab5CodexCatalog.ReadSendRoot(task,ordinal),text,before);
    }
    internal static Receipt? Match(Root? root,string text,Receipt before){
        if(root is null||before.StoredOrdinal is not long n||root.Ordinal<=n||root.Turn==before.Turn||
            root.Started<before.Started||Receipt.Digest(text)!=before.TextHash||root.Body.Length==0)return null;
        try {
            using var json=JsonDocument.Parse(root.Body);
            var item=json.RootElement;
            if(Tab5CodexDesktop.Text(item,"type")!="userMessage"||Tab5CodexDesktop.Text(item,"id")!=root.Message||
                !Receipt.MatchesInput(Tab5CodexDesktop.Child(item,"content"),text))return null;
            var ids=Receipt.Aliases(item,"clientId","clientUserMessageId","serverUserMessageId","serverClientUserMessageId");
            if(ids is null)return null;
            var after=before with {StoredOrdinal=root.Ordinal,Turn=root.Turn,Started=root.Started,Accepted=[ids],Local=null,Server=null};
            return after.Confirm(before) is not null?after:null;
        }catch(JsonException){return null;}
    }
}

internal static partial class Tab5CodexCatalog
{
    // Read exactly one root and its first user item in one SQLite snapshot.
    // No message body is read before submission or for a pre-existing root.
    internal static Tab5CodexStoredSend.Root? ReadSendRoot(string task,long? after=null){
        if(!Guid.TryParseExact(task,"D",out var id))return null;
        nint db=0,statement=0;
        try {
            var path=Path.Combine(HomePath,"thread_history_1.sqlite");
            if(!File.Exists(path)||(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0||
                sqlite3_open_v2(path,out db,1,0)!=0)return null;
            sqlite3_busy_timeout(db,100);
            var body=after is long ordinal&&ordinal>=0?$"CASE WHEN t.rollout_ordinal>{ordinal} THEN i.item_json END":"NULL";
            string query=$"""
                SELECT t.turn_id,t.rollout_ordinal,t.started_at,t.status,t.completed_at,t.first_user_item_id,{body}
                FROM (SELECT * FROM thread_turns WHERE thread_id='{id:D}' AND root_turn_id=turn_id
                      ORDER BY rollout_ordinal DESC LIMIT 1) t
                JOIN thread_items i ON t.thread_id=i.thread_id AND t.turn_id=i.turn_id
                    AND t.first_user_item_id=i.item_id AND i.item_type='userMessage'
                """;
            if(sqlite3_prepare_v2(db,query,-1,out statement,0)!=0||sqlite3_step(statement)!=100)return null;
            string turn=Column(statement,0),message=Column(statement,5);
            if(!Guid.TryParse(turn,out _)||!Guid.TryParse(message,out _)||
                !long.TryParse(Column(statement,1),out long n)||n<0||!long.TryParse(Column(statement,2),out long started)||started<=0)return null;
            return new(turn,n,started,Column(statement,3),long.TryParse(Column(statement,4),out long end)?end:null,message,Column(statement,6));
        }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or DllNotFoundException or EntryPointNotFoundException){return null;}
        finally{if(statement!=0)sqlite3_finalize(statement);if(db!=0)sqlite3_close(db);}
    }
}
