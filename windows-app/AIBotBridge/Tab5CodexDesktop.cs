using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;

namespace AIBotBridge;

// Desktop IPC is versioned but not a public API. Fail closed on an incompatible
// owner; never start an independent CLI agent for a desktop conversation.
internal sealed class Tab5CodexDesktop(string pipeName = "codex-ipc", Func<string, bool>? openThread = null,
    Func<Tab5CodexReadState.Identity?>? readIdentity=null,Func<Tab5CodexReadState.Snapshot?>? readState=null,
    Func<Tab5CodexDesktop.NativeAppendRequest,Task<string>>? nativeAppend=null,
    Func<string,string,CancellationToken,Task<Tab5CodexDeliveryReceipt?>>? nativeReceiptReader=null)
{
    internal sealed record NativeAppendRequest(string Task,string Text,string Turn,Action Dispatch,
        Func<CancellationToken,Task<bool>> Current,Action<Tab5CodexDeliveryReceipt> Capture,CancellationToken Token,Func<bool>? Authorized);
    internal bool CanReadStoredControl => pipeName=="codex-ipc" && !AppPaths.IsPublicSelfTest && Tab5CodexStoredSend.PipeAbsent();
    private readonly Tab5NativeReceiptCache _nativeReceipts=new();
    internal void ForgetNativeReceipt(string id)=>_nativeReceipts.Remove(id);
    internal bool UsesNativeAppend(string operation,string[] images)=>(pipeName=="codex-ipc"||nativeAppend is not null)&&operation is "send" or "steer"&&images.Length==0;
    internal async Task<string?> RecoverNativeAsync(Tab5SendRecord record,string text,CancellationToken token) {
        var before=_nativeReceipts.Get(record.Id);
        if(before is null||before.TaskId!=record.TaskId||before.TextHash!=Tab5CodexDeliveryReceipt.Digest(text))return null;
        var after=nativeReceiptReader is null?await Tab5CodexDeliveryReceipt.ReadAfterAsync(record.TaskId,text,before,token):
            await nativeReceiptReader(record.TaskId,text,token);
        if(after?.Confirm(before) is null)return null;
        return after.Turn;
    }
    private readonly Func<Tab5CodexReadState.Identity?> _readIdentity=readIdentity??Tab5CodexReadState.ReadIdentity;
    private readonly Func<Tab5CodexReadState.Snapshot?> _readState=readState??Tab5CodexReadState.ReadLocal;
    internal Tab5CodexReadState.Identity? ReadIdentity()=>_readIdentity();
    internal async Task<bool> MarkReadAsync(string taskId,Tab5CodexReadState.Identity identity,CancellationToken token) {
        if(!Guid.TryParse(taskId,out _)||_readIdentity()?.Scope!=identity.Scope)return false;
        await using var connection=new Connection(pipeName);
        await connection.InitializeAsync(token);
        if(_readIdentity()?.Scope!=identity.Scope)return false;
        await connection.ReadStateChangedAsync(taskId,identity.Context,token);
        // Broadcast delivery alone is not confirmation. The desktop owns the
        // persisted state and its account/host validation; never edit its file.
        for(int i=0;i<15;i++) {
            await Task.Delay(100,token);
            if(_readIdentity()?.Scope!=identity.Scope)return false;
            var state=_readState();
            if(state?.Scope==identity.Scope&&!state.Unread.Contains(taskId))return true;
        }
        return false;
    }
    private readonly Func<string,bool> _openThread=openThread??(pipeName=="codex-ipc"?OpenThread:_=>false);
    private readonly SemaphoreSlim _loadGate=new(1,1);
    private readonly Dictionary<string,long> _loadAttempts=new();
    internal static string ThreadUri(string id)=>$"codex://threads/{Guid.Parse(id):D}";
    private static bool OpenThread(string id) {
        try {using var process=Process.Start(new ProcessStartInfo(ThreadUri(id)){UseShellExecute=true,WindowStyle=ProcessWindowStyle.Hidden});return true;}
        catch(Exception ex) when(ex is System.ComponentModel.Win32Exception or InvalidOperationException) {return false;}
    }
    private async Task LoadAsync(string id,CancellationToken token) {
        await _loadGate.WaitAsync(token);
        try {
            long now=Environment.TickCount64;
            if(_loadAttempts.TryGetValue(id,out var last)&&now-last<30000)return;
            // Only invoked by an explicit device read/send, never by background watchers.
            token.ThrowIfCancellationRequested();
            _loadAttempts[id]=now;
            if(!_openThread(id))throw new Rejected("desktop_load_failed");
        }finally{_loadGate.Release();}
    }
    internal sealed class Rejected(string code) : IOException(code) { internal string Code => Message; }
    internal sealed record State(string Runtime, string Path, JsonElement Turn, bool Waiting)
    {
        internal string WaitingKind {get;init;}="";
        internal JsonElement LatestTurn {get;init;}
        internal bool IsHistory {get;init;}
        internal bool HasPrevious {get;init;}
        internal bool HasNext {get;init;}
        internal string PreviousTurnId {get;init;}="";
        internal string NextTurnId {get;init;}="";
        internal State[] NeighborTurns {get;init;}=[];
        internal State Current=>LatestTurn.ValueKind==JsonValueKind.Object?this with {Turn=LatestTurn,IsHistory=false}:this;
        internal string TurnId => Text(Turn,"turnId");
        internal string Status => Text(Turn,"status");
        internal bool CanSend => Runtime == "idle" && !Waiting &&
            Status is "completed" or "interrupted" or "failed";
        internal string Receipt => IsHistory ? "历史 · "+(Status=="completed"?"已完成":Status=="interrupted"?"已中断":Status=="failed"?"任务失败":"执行记录") : Waiting ? "等待电脑端确认" : Runtime == "active" ? "运行中" :
            Status switch { "completed" => "已完成", "failed" => "任务失败，请在电脑查看", "interrupted" => "已中断", "stored" => "已保存记录", _ => "暂无动态" };
    }

    internal async Task<State> ReadAsync(string taskId,CancellationToken token,string? turnId=null,bool ensureLoaded=false,int turnOffset=0)
    {
        await using var connection = new Connection(pipeName);
        await connection.OpenAsync(taskId,token,ensureLoaded?LoadAsync:null);
        var snapshot=await connection.ReadySnapshotAsync(taskId,token);
        if(turnId is {Length:>0}) {
            var turns=Turns(snapshot);int index=turns.FindIndex(t=>Text(t,"turnId")==turnId);
            bool older=HasOlder(snapshot);
            if(index<0||(turnOffset<0&&index==0&&older)) {
                // Load through the desktop owner so obsolete/orphan rollout turns cannot appear.
                var loaded=await connection.RequestAsync("thread-follower-load-complete-history",1,new {conversationId=taskId},token,connection.Owner,10000);
                CheckResponse(loaded);snapshot=await connection.SnapshotAsync(taskId,token);
            }
        }
        return ParseState(snapshot,turnId,turnOffset);
    }

    internal async Task<State> ReadActivityAsync(string taskId,CancellationToken token)
    {
        await using var connection=new Connection(pipeName);
        await connection.OpenAsync(taskId,token);
        var snapshot=await connection.SnapshotAsync(taskId,token);
        var state=ParseState(snapshot);
        if(state.Runtime is not ("active" or "idle" or "systemError"))
            throw new Rejected("desktop_activity_unavailable");
        return state;
    }

    internal async Task<string> SendAsync(string taskId,string text,Action dispatch,CancellationToken token,
        string? requestId=null,string operation="send",string expectedTurn="",string[]? imagePaths=null,Func<bool>? authorized=null)
    {
        await using var connection = new Connection(pipeName);
        bool canUseNative=pipeName=="codex-ipc"&&Tab5CodexStoredSend.Eligible(operation,expectedTurn,imagePaths,requestId);
        Task<string> UseNative() {
            token.ThrowIfCancellationRequested();
            Tab5LocalDiagnostics.Write("CODEX_SEND stage=stored_preflight reason=legacy_pipe_absent");
            return Tab5CodexStoredSend.SendAsync(taskId,text,operation,expectedTurn,dispatch,
                baseline=>_nativeReceipts.Put(requestId!,baseline),token,authorized);
        }
        if(canUseNative&&Tab5CodexStoredSend.PipeAbsent())return await UseNative();
        try {await connection.OpenAsync(taskId,token,operation=="send"?LoadAsync:null);}
        catch(TimeoutException) when(!connection.Connected && pipeName=="codex-ipc" &&
            Tab5CodexStoredSend.Eligible(operation,expectedTurn,imagePaths,requestId) && Tab5CodexStoredSend.PipeAbsent()) {
            // Never fall back after connecting, discovery or a submission attempt.
            return await UseNative();
        }
        var snapshot=await connection.ReadySnapshotAsync(taskId,token);
        var state=ParseState(snapshot);
        if(UsesNativeAppend(operation,imagePaths??[])) {
            if(state.Waiting)throw new Rejected("task_waiting_for_input");
            if(operation=="send"&&!state.CanSend)throw new Rejected("task_busy_or_state_unknown");
            if(operation=="steer"&&state.TurnId!=expectedTurn)throw new Rejected("turn_changed");
            if(!Guid.TryParse(state.TurnId,out _))throw new Rejected("turn_changed");
            async Task<bool> Current(CancellationToken ct) {
                var now=await ReadAsync(taskId,ct);
                return now.TurnId==state.TurnId&&!now.Waiting&&(now.CanSend||now.Runtime=="active"&&now.Status=="inProgress");
            }
            string receiptId=requestId??Guid.NewGuid().ToString();
            var request=new NativeAppendRequest(taskId,text,state.TurnId,dispatch,Current,baseline=>_nativeReceipts.Put(receiptId,baseline),token,authorized);
            string turn=nativeAppend is null?await Tab5CodexComposer.AppendTaskAsync(taskId,text,state.TurnId,dispatch,Current,
                request.Capture,token,authorized):await nativeAppend(request);
            if(!Guid.TryParse(turn,out _))throw new IOException("Incomplete native acknowledgement");
            return turn;
        }
        if(operation=="send"&&!state.CanSend)throw new Rejected("task_busy_or_state_unknown");
        if(operation is "steer" or "interrupt") {
            if(state.Status!="inProgress"||state.Runtime!="active"||state.TurnId!=expectedTurn)throw new Rejected("turn_changed");
            if(state.Waiting&&operation=="steer")throw new Rejected("task_waiting_for_input");
        } else if(operation!="send")throw new Rejected("invalid_operation");
        string messageId=requestId is null?Guid.NewGuid().ToString():Guid.Parse(requestId).ToString();
        var input=new List<object>();
        if(!string.IsNullOrWhiteSpace(text))input.Add(new {type="text",text,text_elements=Array.Empty<object>()});
        foreach(string path in imagePaths??[])input.Add(new {type="localImage",path});
        string method="thread-follower-start-turn";int version=2;
        object parameters=new {
            conversationId=taskId,
            turnStart=new { request=new {threadId=taskId,input,clientUserMessageId=messageId},context=new {inheritThreadSettings=true} }
        };
        if(operation=="steer") {
            method="thread-follower-steer-turn";version=1;
            string cwd=Text(snapshot,"cwd");
            parameters=new {conversationId=taskId,input,clientUserMessageId=messageId,attachments=Array.Empty<object>(),
                restoreMessage=new {id=messageId,text,cwd,createdAt=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                    context=new{prompt=text,addedFiles=Array.Empty<object>(),fileAttachments=Array.Empty<object>(),imageAttachments=Array.Empty<object>(),workspaceRoots=new[]{cwd}}}};
        }else if(operation=="interrupt") {
            method="thread-follower-interrupt-turn";version=4;
            parameters=new{conversationId=taskId,mode="user-stop",expectedTurnId=expectedTurn};
        }
        token.ThrowIfCancellationRequested();
        if(authorized?.Invoke()==false)throw new Rejected("unauthorized");
        dispatch();
        var response=await connection.RequestAsync(method,version,parameters,token,connection.Owner,20000);
        // Router transport errors after writing do not prove rejection.
        CheckResponse(response,true);
        var result=Child(Child(response,"result"),"result");
        string id=operation=="interrupt"?Text(Child(response,"result"),"interruptedTurnId"):
            operation=="steer"?Text(result,"turnId"):Text(Child(result,"turn"),"id");
        if(operation=="interrupt"&&string.IsNullOrEmpty(id))throw new Rejected("turn_changed");
        if(!Guid.TryParse(id,out _))throw new IOException("Incomplete desktop acknowledgement");
        return id;
    }

    internal async Task<(string Owner,JsonElement State)> SubmissionSnapshotAsync(string taskId,CancellationToken token) {
        await using var connection=new Connection(pipeName);
        await connection.OpenAsync(taskId,token);
        return(connection.Owner,await connection.SnapshotAsync(taskId,token));
    }
    internal async Task<string?> FindAcceptedAsync(string taskId,string requestId,CancellationToken token) {
        await using var connection=new Connection(pipeName);await connection.OpenAsync(taskId,token);
        var snapshot=await connection.ReadySnapshotAsync(taskId,token);
        string messageId=Guid.Parse(requestId).ToString();
        foreach(var turn in Turns(snapshot)) {
            if(Text(Child(turn,"params"),"clientUserMessageId")==messageId)return Text(turn,"turnId");
            var items=Child(turn,"items");
            if(items.ValueKind!=JsonValueKind.Array)continue;
            foreach(var item in items.EnumerateArray()) {
                bool matches=Text(item,"clientId")==messageId||Text(item,"clientUserMessageId")==messageId;
                if(matches&&(Text(item,"type")=="userMessage"||Text(item,"type")=="steeringUserMessage"&&Text(item,"status")=="accepted"))
                    return Text(turn,"turnId");
            }
        }
        return null; // Absence is not proof of rejection; history may be paginated.
    }

    internal static State ParseState(JsonElement state,string? turnId=null,int turnOffset=0)
    {
        var turns=Turns(state);
        int selected=string.IsNullOrEmpty(turnId)?turns.Count-1:turns.FindIndex(t=>Text(t,"turnId")==turnId);
        if(!string.IsNullOrEmpty(turnId)&&selected<0)throw new Rejected("history_turn_unavailable");
        if(turns.Count>0)selected=Math.Clamp(selected+turnOffset,0,turns.Count-1);
        var requests=Child(state,"requests");
        State At(int index)=>new(Text(Child(state,"threadRuntimeStatus"),"type"),Text(state,"rolloutPath"),index>=0?turns[index]:default,
            requests.ValueKind==JsonValueKind.Array&&requests.GetArrayLength()>0) {
                WaitingKind=CodexCompanionActivity.WaitingKind(requests),LatestTurn=turns.LastOrDefault(),IsHistory=index>=0&&index<turns.Count-1,
                HasPrevious=index>0||HasOlder(state),HasNext=index>=0&&index<turns.Count-1,
                PreviousTurnId=index>0?Text(turns[index-1],"turnId"):"",
                NextTurnId=index>=0&&index+1<turns.Count?Text(turns[index+1],"turnId"):""
            };
        // Reuse the one owner snapshot; prefetching must not open extra IPC requests.
        return At(selected) with {NeighborTurns=new[]{selected-1,selected+1,selected-2,selected-3}.Where(i=>i>=0&&i<turns.Count).Select(At).ToArray()};
    }
    private static bool HasOlder(JsonElement state) {
        var canonical=Child(Child(Child(state,"turnHistory"),"history"),"isComplete");
        return canonical.ValueKind is JsonValueKind.True or JsonValueKind.False ? !canonical.GetBoolean() : Child(Child(state,"turnsPagination"),"hasLoadedOldest").ValueKind==JsonValueKind.False;
    }
    private static List<JsonElement> Turns(JsonElement state) {
        var turns=new List<JsonElement>();
        var legacy=Child(state,"turns");
        if(legacy.ValueKind==JsonValueKind.Array)turns.AddRange(legacy.EnumerateArray());
        var entities=Child(Child(Child(state,"turnHistory"),"history"),"entitiesByKey");
        if(entities.ValueKind==JsonValueKind.Object)turns.AddRange(entities.EnumerateObject().Select(p=>p.Value));
        return turns.Where(t=>Text(t,"turnId").Length>0).GroupBy(t=>Text(t,"turnId")).Select(g=>g.Last()).OrderBy(t=>Child(t,"turnStartedAtMs").TryGetDoubleSafe()).ToList();
    }
    internal static JsonElement Child(JsonElement value,string key)=>value.ValueKind==JsonValueKind.Object&&value.TryGetProperty(key,out var child)?child:default;
    internal static string Text(JsonElement value,string key)=>Child(value,key) is var child&&child.ValueKind==JsonValueKind.String?child.GetString()!:"";
    private static void CheckResponse(JsonElement response,bool dispatched=false)
    {
        if(Text(response,"resultType")=="success")return;
        string failure=Text(response,"error");
        if(!dispatched)throw new Rejected(failure=="no-client-found"?"desktop_owner_unavailable":"desktop_unavailable");
        // Only router pre-dispatch errors prove that no turn was delivered.
        // A handler timeout/exception may happen after the owner starts a turn.
        if(failure is "no-client-found" or "no-handler-for-request")throw new Rejected("desktop_owner_unavailable");
        if(failure=="request-version-mismatch")throw new Rejected("desktop_version_unsupported");
        throw new IOException("Desktop delivery unconfirmed");
    }

    private sealed class Connection(string name) : IAsyncDisposable
    {
        private readonly NamedPipeClientStream _pipe=new(".",name,PipeDirection.InOut,PipeOptions.Asynchronous);
        internal bool Connected {get;private set;}
        private string _client="initializing-client";
        internal string Owner {get;private set;}="";
        internal async Task OpenAsync(string taskId,CancellationToken token,Func<string,CancellationToken,Task>? load=null)
        {
            await InitializeAsync(token);
            await FindOwnerAsync(taskId,token,load);
        }
        internal async Task InitializeAsync(CancellationToken token) {
            await _pipe.ConnectAsync(1500,token);
            Connected=true;
            var init=await RequestAsync("initialize",0,new {clientType="tab5-bridge"},token);
            CheckResponse(init);_client=Text(Child(init,"result"),"clientId");
            if(!Guid.TryParse(_client,out _))throw new IOException("Missing IPC identity");
        }
        internal Task ReadStateChangedAsync(string taskId,object context,CancellationToken token)=>
            WriteAsync(new {type="broadcast",sourceClientId=_client,version=3,method="thread-read-state-changed",
                @params=new {hostId="local",conversationId=taskId,hasUnreadTurn=false,context}},token);
        private async Task FindOwnerAsync(string taskId,CancellationToken token,Func<string,CancellationToken,Task>? load) {
            var owner=await RequestAsync("thread-owner-discovery",1,new {hostId="local",conversationId=taskId},token);
            if(Text(owner,"resultType")!="success"&&Text(owner,"error")=="no-client-found"&&load is not null) {
                await load(taskId,token);
                long began=Environment.TickCount64;
                do {
                    await Task.Delay(350,token);
                    owner=await RequestAsync("thread-owner-discovery",1,new {hostId="local",conversationId=taskId},token,timeoutMs:1500);
                }while(Text(owner,"resultType")!="success"&&Text(owner,"error")=="no-client-found"&&Environment.TickCount64-began<8000);
                if(Text(owner,"resultType")!="success"&&Text(owner,"error")=="no-client-found") {
                    Tab5LocalDiagnostics.Write($"CODEX_LOAD phase=owner result=timeout ms={Environment.TickCount64-began}");
                    throw new Rejected("desktop_load_timeout");
                }
                Tab5LocalDiagnostics.Write($"CODEX_LOAD phase=owner result=ready ms={Environment.TickCount64-began}");
            }
            CheckResponse(owner);Owner=Text(owner,"handledByClientId");
            if(!Guid.TryParse(Owner,out _)||Child(Child(owner,"result"),"supportsUntrustedAppInput").ValueKind!=JsonValueKind.True)
                throw new Rejected("desktop_owner_unavailable");
        }
        internal async Task<JsonElement> ReadySnapshotAsync(string taskId,CancellationToken token) {
            long began=Environment.TickCount64;int reads=0;
            do {
                var snapshot=await SnapshotAsync(taskId,token);reads++;
                var state=ParseState(snapshot);
                if(state.Runtime is "idle" or "active" && state.TurnId.Length>0 && state.Status.Length>0) {
                    if(reads>1)Tab5LocalDiagnostics.Write($"CODEX_LOAD phase=snapshot result=ready reads={reads} ms={Environment.TickCount64-began}");
                    return snapshot;
                }
                await Task.Delay(250,token);
            }while(Environment.TickCount64-began<8000);
            Tab5LocalDiagnostics.Write($"CODEX_LOAD phase=snapshot result=timeout reads={reads} ms={Environment.TickCount64-began}");
            throw new Rejected("desktop_load_timeout");
        }
        internal async Task<JsonElement> SnapshotAsync(string taskId,CancellationToken token)
        {
            await WriteAsync(new {type="broadcast",sourceClientId=_client,version=1,method="thread-stream-following-changed",
                @params=new {conversationId=taskId,hostId="local",following=true},targetClientIds=new[]{Owner}},token);
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);timeout.CancelAfter(5000);
            while(true) {
                var msg=await ReceiveAsync(timeout.Token);
                if(Text(msg,"method")!="thread-stream-state-changed"||Text(msg,"sourceClientId")!=Owner)continue;
                var p=Child(msg,"params");var change=Child(p,"change");
                if(Text(p,"conversationId")!=taskId||Text(p,"hostId")!="local"||Text(change,"type")!="snapshot")continue;
                // The envelope version is independent of the fields an exact
                // task snapshot must provide before it can authorize control.
                var state=Child(change,"conversationState");
                // A loading marker is not ready for history or commands.
                if(Text(state,"resumeState")=="resuming"&&Child(state,"threadRuntimeStatus").ValueKind==JsonValueKind.Undefined)
                    return state;
                if(!string.Equals(Text(state,"id"),taskId,StringComparison.OrdinalIgnoreCase)||
                   Child(state,"requests").ValueKind!=JsonValueKind.Array)throw new Rejected("desktop_snapshot_incompatible");
                return state;
            }
        }
        internal async Task<JsonElement> RequestAsync(string method,int version,object parameters,CancellationToken token,string? target=null,int timeoutMs=5000)
        {
            string id=Guid.NewGuid().ToString();
            await WriteAsync(new {type="request",requestId=id,sourceClientId=_client,version,method,@params=parameters,targetClientId=target,timeoutMs},token);
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);timeout.CancelAfter(timeoutMs+1000);
            while(true) {
                var msg=await ReceiveAsync(timeout.Token);
                if(Text(msg,"type")=="response"&&Text(msg,"requestId")==id)return msg;
            }
        }
        private async Task<JsonElement> ReceiveAsync(CancellationToken token)
        {
            while(true) {
                byte[] header=new byte[4];await _pipe.ReadExactlyAsync(header,token);
                uint length=BinaryPrimitives.ReadUInt32LittleEndian(header);
                if(length==0||length>32*1024*1024)throw new IOException("Invalid IPC frame size");
                byte[] bytes=new byte[length];await _pipe.ReadExactlyAsync(bytes,token);
                using var doc=JsonDocument.Parse(bytes);var value=doc.RootElement.Clone();
                if(Text(value,"type")=="client-discovery-request") {
                    await WriteAsync(new {type="client-discovery-response",requestId=Text(value,"requestId"),response=new{canHandle=false}},token);
                    continue;
                }
                return value;
            }
        }
        private async Task WriteAsync(object value,CancellationToken token)
        {
            byte[] bytes=JsonSerializer.SerializeToUtf8Bytes(value),header=new byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(header,(uint)bytes.Length);
            await _pipe.WriteAsync(header,token);await _pipe.WriteAsync(bytes,token);await _pipe.FlushAsync(token);
        }
        public ValueTask DisposeAsync()=>_pipe.DisposeAsync();
    }
}

internal static class Tab5JsonNumber
{
    internal static double TryGetDoubleSafe(this JsonElement value)=>value.ValueKind==JsonValueKind.Number&&value.TryGetDouble(out double n)?n:0;
}
