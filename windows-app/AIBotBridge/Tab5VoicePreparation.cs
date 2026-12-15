using System.Text.Json;

namespace AIBotBridge;

// Keeps a single recording request alive while the desktop initializes. Existing
// firmware renders recording/ready=false as preparation and can poll or cancel it.
internal sealed class Tab5VoicePreparation : IDisposable
{
    // Never cancel the worker task itself: an OS permission dialog may still
    // own the microphone open. Wait for it to finish before touching the audio
    // object again, then honor cancellation without starting the recognizer.
    internal static async Task<T> RunAudioAsync<T>(Func<T> prepare,CancellationToken token){
        T result=await Task.Run(prepare);
        token.ThrowIfCancellationRequested();return result;
    }
    private readonly Func<long> _clock;
    private readonly long _started;
    private long _seen;
    private bool _published;
    private int _committed;
    internal object? Binding {get;}
    internal bool TryCommit(bool valid)=>valid&&!Finished&&!Token.IsCancellationRequested&&
        Interlocked.CompareExchange(ref _committed,1,0)==0;
    private readonly CancellationTokenSource _cancel;
    internal string VoiceId {get;}=Guid.NewGuid().ToString("N");
    internal string TaskId {get;}
    internal string Client {get;}
    private readonly string _requestedSource;
    internal bool Superseded(JsonElement request,object? binding)=>ReferenceEquals(binding,Binding)&&
        Text(request,"op")=="start"&&Guid.TryParseExact(Text(request,"taskId"),"D",out _)&&
        (Text(request,"client") is "" or "codex" or "claude")&&!SameStart(request,binding);
    internal bool SameStart(JsonElement request,object? binding)=>!Finished&&!Token.IsCancellationRequested&&
        ReferenceEquals(binding,Binding)&&Text(request,"op")=="start"&&Text(request,"taskId")==TaskId&&
        Text(request,"source")==_requestedSource&&(Text(request,"client") is ""?"codex":Text(request,"client"))==Client;
    internal CancellationToken Token=>_cancel.Token;
    internal bool PermissionWaiting {get;set;}
    internal bool Finished {get;private set;}
    private Tab5VoiceReply? _result;
    internal Tab5VoicePreparation(JsonElement request,CancellationToken token,Func<long>? clock=null,object? binding=null)
    {
        Binding=binding;_requestedSource=Text(request,"source");TaskId=Text(request,"taskId");Client=Text(request,"client");if(Client.Length==0)Client="codex";
        if(!Guid.TryParseExact(TaskId,"D",out _)||Client is not ("codex" or "claude"))throw new Tab5VoiceRequestException("请选择有效会话");
        _clock=clock??(()=>Environment.TickCount64);_started=_seen=_clock();
        _cancel=CancellationTokenSource.CreateLinkedTokenSource(token);
    }
    private static string Text(JsonElement request,string name)=>request.TryGetProperty(name,out var v)&&v.ValueKind==JsonValueKind.String?v.GetString()!:"";
    internal bool Matches(JsonElement request,object? binding=null)=>ReferenceEquals(binding,Binding)&&Text(request,"voiceId")==VoiceId&&
        (!request.TryGetProperty("taskId",out _)||Text(request,"taskId")==TaskId)&&
        (Text(request,"client") is ""?"codex":Text(request,"client"))==Client;
    internal void Published(){_published=true;_seen=_clock();}
    internal Func<string,nint,Action,Tab5VoiceUsbFocus?>? ClaudeFocus {private get;set;}
    internal Tab5VoiceUsbFocus? OpenFocus(string port,nint foreground)=>
        Client=="claude"&&ClaudeFocus!=null?ClaudeFocus(port,foreground,()=>
            Cancel("Claude Code 管理员终端需要授权\n请在电脑上确认，再点一次语音")):Tab5VoiceUsbFocus.Open(port);
    internal Tab5VoiceUsbFocus.Proof? Offer {get;set;}
    internal Tab5VoiceReply Snapshot()=>_result??new(VoiceId,TaskId,"","recording",
        PermissionWaiting?"请处理电脑上的权限提示，完成后继续录音":"正在准备语音",""){
            UsbFocus=Token.IsCancellationRequested?null:Offer?.Advertise(_clock())
        };
    internal Tab5VoiceReply Handle(JsonElement request,object? binding=null,bool usb=false)
    {
        if(!Matches(request,binding))throw new Tab5VoiceRequestException("语音会话已失效");
        string op=Text(request,"op");
        if(op is not ("poll" or "cancel" or "stop"))throw new Tab5VoiceRequestException("语音正在准备，请稍候");
        _seen=_clock();
        if(op is "cancel" or "stop")Cancel("已取消");
        else if(Offer is {} gate){
            if(!usb)Cancel("已取消");
            else if(request.TryGetProperty("usbFocusAck",out _))gate.Ack(Text(request,"usbFocusAck"));
        }
        Tick();return Snapshot();
    }
    internal void Tick()
    {
        if(Finished)return;
        if(_clock()-_started>=60000)Cancel("语音准备超时，已停止");
        else if(_published&&_clock()-_seen>=5000)Cancel("语音连接已中断，准备已停止");
    }
    internal void Cancel(string message)
    {
        if(Finished)return;
        _result=new(VoiceId,TaskId,"","cancelled",message,"");Finished=true;_cancel.Cancel();
    }
    internal void Complete(Tab5VoiceReply result)
    {
        if(Finished||Token.IsCancellationRequested)return;
        _result=result with {VoiceId=VoiceId,TaskId=TaskId};Finished=true;
    }
    public void Dispose()=>_cancel.Dispose();
}
