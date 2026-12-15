using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace AIBotBridge;

// Local interoperability with the installed Doubao service. No vendor binary
// is distributed or modified. Validate actual replies, not a version allowlist.
// Keep explicit start/stop separate: a repeated toggle can start recording.
internal sealed class Tab5DoubaoVoice(Func<int,int> send,Func<bool> safeFocus,Func<bool>? ownedInputUnchanged=null)
{
    internal const int Query=1006,StartCapture=1007,StopCapture=1008,ShowCapture=1012;
    private bool _ownsCapture;
    private bool _stopRequested;
    internal int LastState {get;private set;}=-1;
    private readonly Queue<string> _states=new();
    private long _observedAt,_takeStarted;
    internal string StateDiagnostic=>string.Join(",",_states);
    private int QueryState() {
        int state=send(Query);
        if(state!=LastState||_states.Count==0) {
            if(_states.Count==12)_states.Dequeue();
            _states.Enqueue($"{Math.Max(0,Environment.TickCount64-_takeStarted)}:{state}");
        }
        return LastState=state;
    }
    internal void ObserveCapture() {
        long now=Environment.TickCount64;
        if(_ownsCapture&&!_stopRequested&&now-_observedAt>=250){_observedAt=now;QueryState();}
    }
    internal bool? CaptureRunning {
        get {
            if(!_ownsCapture||_stopRequested)return false;
            ObserveCapture();
            return LastState<0?null:(LastState&1)!=0;
        }
    }
    internal bool IsIdle=>QueryState()==0;
    internal bool CanRestoreFocus {
        get {
            if(!_ownsCapture||_stopRequested)return false;
            int state=QueryState();
            return state>=0&&(state&1)!=0;
        }
    }
    internal bool CaptureStopped {
        get {
            if(!_stopRequested&&!_ownsCapture)return true;
            // The IME can also stop itself after a focus change. Confirm that
            // case without sending another control to a different input owner.
            int state=QueryState();
            if(state!=0)return false;
            _ownsCapture=false;_stopRequested=false;return true;
        }
    }
    // Optional, one failed start only. Keep global observations separate from
    // QueryState, ownership and stop/recovery. No transport command is supplied
    // to the sampler other than a closure over Query.
    internal sealed class IdleProbe(Func<bool> workerBound,Func<bool>? claim=null)
    {
        private Func<int>? _query;
        private Func<bool>? _current;
        private long _zero;
        internal long Origin=>_zero;
        internal bool Pending=>_query!=null;
        internal void Arm(long zero,Func<int> query,Func<bool> current){
            if(claim!=null&&!claim())return;
            _zero=zero;_query=query;_current=current;
        }
        internal async Task ObserveAsync(CancellationToken token,Func<long>? clock=null,
            Func<int,CancellationToken,Task>? delay=null,Action<string>? report=null){
            var query=Interlocked.Exchange(ref _query,null);
            var current=_current;_current=null;
            if(query==null||current==null)return;
            long Elapsed()=>(clock?.Invoke()??Environment.TickCount64)-_zero;
            void Log(int slot,string status)=> (report??(line=>Tab5VoiceTiming.Log(line,_zero)))(
                $"doubao-idle-sample slotMs={slot} actualMs={(slot==0?0:Elapsed())} state={status}");
            bool Valid()=>!token.IsCancellationRequested&&current();
            int slot=0;
            try{
                Log(0,"idle"); // reuse the immediate query, do not read it twice
                foreach(int due in new[]{50,150,350}){
                    slot=due;
                    if(!Valid()){Log(slot,"interrupted");return;}
                    long wait=due-Elapsed();
                    if(wait>0)await (delay?.Invoke((int)wait,token)??Task.Delay((int)wait,token));
                    if(!Valid()){Log(slot,"interrupted");return;}
                    // Never make a burst of catch-up queries after a delayed UI dispatch.
                    if(Elapsed()>due+45){Log(slot,"missed");return;}
                    // The native RPC has no cancellation argument. Bound the wait,
                    // abandon an in-flight read on timeout, never issue a follow-up.
                    int? state=await Task.Run<int?>(()=>{
                        if(token.IsCancellationRequested||!workerBound()||Elapsed()>due+45||token.IsCancellationRequested)return null;
                        return query();
                    },token).WaitAsync(TimeSpan.FromMilliseconds(80),token);
                    if(!Valid()){Log(slot,"interrupted");return;}
                    if(state==null){Log(slot,"skipped");return;}
                    if(Elapsed()>due+90){Log(slot,"timeout");return;}
                    Log(slot,state<0?"query-error":state==0?"idle":(state&1)!=0?"late-active":"late-other");
                    if(state!=0)return;
                }
            }catch(OperationCanceledException){Log(slot,"interrupted");}
            catch(TimeoutException){Log(slot,"timeout");}
            catch(Exception){Log(slot,"query-error");} // never replace the original failed-start result
        }
    }
    internal bool Start(Func<bool>? stillBound=null,IdleProbe? diagnostic=null) {
        if(!safeFocus())return false;
        _takeStarted=Environment.TickCount64;_states.Clear();
        int before=QueryState();
        if(before!=0)throw new InvalidOperationException(before<0?"无法连接豆包语音服务":"豆包正在处理其他语音，请先结束后重试");
        _stopRequested=false;
        if(!safeFocus())return false;
        if(stillBound!=null&&!stillBound()){
            Tab5VoiceTiming.Log("start-binding-lost",_takeStarted);
            return false;
        }
        long sentAt=Environment.TickCount64;
        int result=send(StartCapture);
        long returnedAt=Environment.TickCount64;
        int after=QueryState();
        if(result==0&&after==0&&diagnostic!=null&&stillBound!=null)
            diagnostic.Arm(Environment.TickCount64,()=>send(Query),()=>stillBound()&&safeFocus());
        Tab5VoiceTiming.Log($"doubao-rpc-start result={result} state={after} callMs={returnedAt-sentAt} queryMs={Environment.TickCount64-returnedAt}",sentAt);
        // A synchronous RPC can outlive the verified foreground interval.
        // An active/unknown global bit after an interruption is not proof
        // of ownership. Only observe idle for cleanup, never show or stop it.
        if(result>=0&&(after<0||(after&1)!=0)&&stillBound!=null&&(!safeFocus()||!stillBound())){
            _ownsCapture=false;_stopRequested=true;
            Tab5VoiceTiming.Log("start-return-binding-lost",_takeStarted);
            throw new InvalidOperationException("语音输入焦点已变化，请先检查电脑上的录音");
        }
        _ownsCapture=result>=0&&after>=0&&(after&1)!=0;
        if(result>=0&&after<0&&safeFocus())send(StopCapture); // explicit cleanup, never toggle/retry
        if(!_ownsCapture)throw new InvalidOperationException("豆包未确认开始录音，请检查网络及输入法状态");
        // PRESS_START only pre-arms the recorder. SHOW_WAVE materializes the
        // voice session and notifies TSF; otherwise PRESS_STOP discards it.
        if(!safeFocus())throw new InvalidOperationException("语音输入焦点已变化，请先结束电脑上的录音");
        int shown=send(ShowCapture);
        Tab5VoiceTiming.Log($"doubao-rpc-show result={shown}",Environment.TickCount64);
        if(shown!=0) {
            send(StopCapture);_stopRequested=true;
            throw new InvalidOperationException("豆包识别窗口未就绪，请结束后重试");
        }
        return true;
    }
    internal bool Stop() {
        if(!_ownsCapture||_stopRequested)return false;
        // The IME may already have stopped on focus loss. Query before gating
        // control, so acknowledged idle/processing is not reported as recording.
        int before=QueryState();
        if(before<0)return false;
        if((before&1)==0){_ownsCapture=false;_stopRequested=before!=0;return true;}
        // Explicit stop only for our take. A focus transition with no new
        // desktop input can be cleaned up; user input/secure desktop fails closed.
        if(!safeFocus()&&ownedInputUnchanged?.Invoke()!=true)return false;
        int result=send(StopCapture),after=QueryState();
        Tab5VoiceTiming.Log($"doubao-rpc-stop result={result} state={after}",Environment.TickCount64);
        if(result<0||after<0)return false;
        // The service acknowledges before its recording worker has finished.
        // Keep polling through the UI timer; never resend/toggle or block TSF.
        _stopRequested=true;
        return true;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int SimpleMessage([MarshalAs(UnmanagedType.LPUTF8Str)]string address,int message,int wparam,int lparam);
    private static SimpleMessage? _native;
    private static readonly object Gate=new();
    private const string Pipe=@"\\.\pipe\ObricIme\oime-server";
    internal static Tab5DoubaoVoice? TryCreate(Func<bool> safeFocus,Func<bool>? ownedInputUnchanged=null) {
        lock(Gate) {
            if(_native is null) {
                try {
                    // Probe the running service before taking focus.
                    // A focused TSF control is still required for actual capture.
                    string? service=null;
                    foreach(var process in Process.GetProcessesByName("ImeService")) {
                        using(process) {
                            try {service=ProcessImage(process.Id);}
                            catch(Exception ex) when(ex is System.ComponentModel.Win32Exception or InvalidOperationException) {continue;}
                        }
                        if(service is not null)break;
                    }
                    if(service is null)return null;
                    string directory=Path.GetDirectoryName(service)!;
                    // Load dependencies only beside the installed service and in normal
                    // system locations, never from the current working directory.
                    IntPtr module=LoadLibraryEx(Path.Combine(directory,"rpc.dll"),IntPtr.Zero,0x1100);
                    if(module==IntPtr.Zero)return null;
                    if(!NativeLibrary.TryGetExport(module,"RpcPipe_SimpleMessage",out var address)){NativeLibrary.Free(module);return null;}
                    _native=Marshal.GetDelegateForFunctionPointer<SimpleMessage>(address);
                    // Deliberately retain the module for the delegate's process lifetime.
                }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or ArgumentException){return null;}
            }
            var call=_native;
            return new(message=>call(Pipe,message,0,0),safeFocus,ownedInputUnchanged);
        }
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    private static extern IntPtr LoadLibraryEx(string path,IntPtr file,uint flags);
    private static string? ProcessImage(int id) {
        // UIAccess/elevated IME workers need not grant PROCESS_VM_READ, which
        // Process.MainModule requires. Query only their executable path.
        using var process=OpenProcess(0x1000,false,id);
        if(process.IsInvalid)return null;
        var path=new StringBuilder(32768);int length=path.Capacity;
        return QueryFullProcessImageName(process,0,path,ref length)?path.ToString():null;
    }
    [DllImport("kernel32.dll",SetLastError=true)]
    private static extern SafeProcessHandle OpenProcess(uint access,[MarshalAs(UnmanagedType.Bool)]bool inherit,int id);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageName(SafeProcessHandle process,int flags,StringBuilder name,ref int length);
}
