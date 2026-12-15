using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace AIBotBridge;

// Observes preparation only. It never answers a permission prompt or activates
// another application. A user switch to an unrelated editor revokes recovery.
internal sealed class Tab5VoiceStartupFocus : IDisposable
{
    internal enum Owner { Draft, Previous, Permission, PendingPermission, Other, Unavailable }
    internal enum StopReason { None, NoForeground, PickerTimeout, InputBeforeConsent, UnconfirmedPicker, ForeignWindow, InputChanged, FocusTimeout, PreparationTimeout }
    internal enum Phase { AudioOpen, InputMethod }
    internal enum WindowSource { Unknown, Draft, BridgeOther, SystemPermission, OtherProcess }
    // Use only the two existing permission checks on this same sample. A previous
    // foreground or an unconfirmed picker has no verified attribution here.
    internal static WindowSource Classify(Owner owner,uint first,uint second)=>owner switch {
        Owner.Draft=>WindowSource.Draft,
        Owner.Permission=>WindowSource.SystemPermission,
        Owner.Other when first!=0&&first==second=>first==Environment.ProcessId?WindowSource.BridgeOther:WindowSource.OtherProcess,
        _=>WindowSource.Unknown
    };
    // A failed acquisition alone is not evidence that the user switched targets.
    // This is the existing voice reply's message, never a transcript or an ID.
    internal readonly record struct Failure(Phase Stage,StopReason Reason,long ElapsedMs,int Attempts,
        bool PermissionObserved,WindowSource Source,bool Visible,bool EditorFocused)
    {
        internal string Message(bool english)=>Reason is StopReason.ForeignWindow or StopReason.InputChanged
            ? english?"Voice preparation stopped. The PC input target changed.":"语音准备已停止：电脑输入目标已变化"
            : english?"Voice setup incomplete. The draft field isn't ready. Try again.":"语音准备未完成，草稿输入框未就绪，请重试";
        internal string Diagnostic=>
            $"VOICE_PREPARE phase={(Stage==Phase.AudioOpen?"audio-open":"input-method")} permissionObserved={PermissionObserved} restored=False reason={Reason} "+
            $"elapsedMs={ElapsedMs} attempts={Attempts} windowSource={Source} visible={Visible} draftForeground={Source==WindowSource.Draft} editorFocused={EditorFocused}";
    }
    internal sealed class Policy
    {
        // Only a previously verified interactive desktop may bridge a short gap.
        private bool _known, _draftSeen;
        internal long Interruptions {get;private set;}
        internal void LostFocus()=>Interruptions++;
        private bool _permission;
        private bool _pendingPicker;
        private int _pendingSamples;
        private int _unavailableSamples;
        internal WindowSource Source {get;private set;}
        internal Phase Stage {get;private set;}
        internal bool Revoked {get;private set;}
        internal bool Waiting {get;private set;}
        internal bool SawPermission {get;private set;}
        internal StopReason Reason {get;private set;}
        private void Revoke(StopReason reason){Reason=reason;Revoked=true;Waiting=false;}
        internal void Observe(Owner owner,bool inputHeld,Phase stage=Phase.AudioOpen,WindowSource source=WindowSource.Unknown,bool interactiveGap=false,bool deliberateClick=false)
        {
            if(Revoked)return;
            Stage=stage;Source=source;
            if(owner!=Owner.Draft||inputHeld)Interruptions++;
            if(owner==Owner.Unavailable && !_permission && !_pendingPicker && interactiveGap && _known && !inputHeld){
                if(++_unavailableSamples<=80){Waiting=true;return;}
                Revoke(StopReason.NoForeground);return;
            }
            if(owner==Owner.Unavailable){
                // Separate consent transition. Unknown/secure desktops cannot grant focus.
                if((_permission||_pendingPicker)&&!(_pendingPicker&&inputHeld)&&++_unavailableSamples<=80){Waiting=true;return;}
                Revoke(StopReason.NoForeground);return;
            }
            _unavailableSamples=0;
            if(owner==Owner.PendingPermission){
                // PickerHost first raises an untitled dimming window. It is not
                // proof of consent: wait briefly without activation until the
                // owned microphone dialog appears, otherwise fail closed.
                Waiting=true;
                if(++_pendingSamples>80){Revoke(StopReason.PickerTimeout);return;}
                // PickerHost can expose its blank surface again while the
                // verified Allow click is still held and the dialog closes.
                if(_permission)return;
                _pendingPicker=true;
                if(inputHeld)Revoke(StopReason.InputBeforeConsent);
                return;
            }
            if(owner==Owner.Permission){SawPermission=true;Waiting=true;_permission=true;_pendingPicker=false;_pendingSamples=0;return;}
            if(_pendingPicker){Revoke(StopReason.UnconfirmedPicker);return;}
            // Let the approval click finish before activating our editor. Pointer
            // movement alone is not typing and must not revoke an explicit take.
            bool returned=_permission&&owner is Owner.Draft or Owner.Previous;
            if(returned&&inputHeld){Waiting=true;return;}
            if(owner==Owner.Previous&&_draftSeen&&!returned){Revoke(StopReason.ForeignWindow);return;}
            if(owner==Owner.Draft)_draftSeen=true;
            if(returned&&owner==Owner.Previous)_draftSeen=false;
            _known=owner is Owner.Draft or Owner.Previous;
            if(deliberateClick && inputHeld && _known){Waiting=true;return;}
            Waiting=false;
            if(owner==Owner.Other)Revoke(StopReason.ForeignWindow);
            else if(inputHeld)Revoke(StopReason.InputChanged);
            _permission=false;
            _pendingSamples=0;
        }
    }
    private readonly nint _previous;
    private nint _draft;
    internal void BindDraft(nint draft){
        lock(_gate){
            if(_disposed||_draft!=0||draft==0)throw new InvalidOperationException("Invalid voice draft binding");
            _draft=draft; // One binding only. Never reset the preflight observation or its revocation.
            Sample();
        }
    }
    internal bool PromptStillValid {get{lock(_gate)return !_disposed&&!_policy.Revoked&&_lastOwner==Owner.Previous;}}
    internal bool CanOfferClick(){
        lock(_gate){
            Sample();
            if(_disposed||_draft==0||_previous==0||_policy.Revoked||_policy.Waiting||
               GetForegroundWindow()!=_previous||!Tab5DesktopActivation.IsInteractive())return false;
            using var process=OpenProcess(0x1000,false,_previousPid);
            var image=new StringBuilder(1024);int size=image.Capacity;
            if(process.IsInvalid||!QueryFullProcessImageName(process,0,image,ref size))return false;
            string path=image.ToString(),windows=Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            return !string.IsNullOrEmpty(windows)&&!PermissionProcess(path,windows)&&
                !string.Equals(path,Path.Combine(windows,"System32","PickerHost.exe"),StringComparison.OrdinalIgnoreCase)&&
                GetWindowThreadProcessId(_previous,out uint pid)!=0&&pid!=0&&pid==_previousPid;
        }
    }
    private nint _promptWindow;
    private readonly uint _previousPid;
    internal void OfferClick(nint window){lock(_gate)_promptWindow=window;}
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(System.Drawing.Point point);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out System.Drawing.Point point);
    [DllImport("user32.dll")] private static extern bool IsChild(nint parent,nint child);
    internal void LostEditorFocus(){lock(_gate)_policy.LostFocus();}
    [StructLayout(LayoutKind.Sequential)]
    private struct GuiState {
        public int Size,Flags;
        public nint Active,Focus,Capture,Menu,Move,Caret;
        public int Left,Top,Right,Bottom;
    }
    [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread,ref GuiState info);
    // Called from the audio MTA. Do not marshal a control or recreate its handle.
    internal bool CanOpenMeter(nint editor){
        var state=new GuiState{Size=Marshal.SizeOf<GuiState>()};
        uint thread=GetWindowThreadProcessId(_draft,out uint pid);
        return thread!=0&&pid==Environment.ProcessId&&GetGUIThreadInfo(thread,ref state)&&
            state.Active==_draft&&state.Focus==editor&&IsChild(_draft,editor)&&Current();
    }
    internal bool Current(){
        lock(_gate){Sample();return _draft!=0&&!_disposed&&!_policy.Revoked&&!_policy.Waiting&&
            GetForegroundWindow()==_draft&&_stableVersion==_policy.Interruptions;}
    }
    private long _stableVersion=-1;
    private readonly object _gate=new();
    private readonly Policy _policy=new();
    private readonly System.Threading.Timer _observer;
    private readonly Dictionary<uint,bool> _permissionProcesses=[];
    private readonly Func<nint,bool>? _permissionWindow;
    private bool _disposed;
    internal bool Waiting {get {lock(_gate)return _policy.Waiting;}}
    internal bool Revoked {get {lock(_gate)return _policy.Revoked;}}
    internal bool SawPermission {get {lock(_gate)return _policy.SawPermission;}}
    internal StopReason Reason {get {lock(_gate)return _policy.Reason;}}
    // Reuse the existing observation. Never query another window or log on the timer.
    private Owner? _lastOwner;
    private int _changes;
    internal string TransitionDiagnostic {get{lock(_gate)return $" owner={_lastOwner} changes={_changes}";}}
    private StopReason _timeout;
    private volatile Phase _stage=Phase.AudioOpen;
    internal void BeginInputMethod()=>_stage=Phase.InputMethod;
    internal Failure DescribeFailure(long elapsedMs,int attempts,bool visible,bool editorFocused)
    {
        lock(_gate)return new(_policy.Stage,_policy.Revoked?_policy.Reason:_timeout,elapsedMs,attempts,
            _policy.SawPermission,_policy.Source,visible,editorFocused);
    }
    internal void Activate(Action activation){
        lock(_gate){
            Sample();
            if(_draft==0||_policy.Revoked||_policy.Waiting)return;
            activation();
        }
    }
    internal Tab5VoiceStartupFocus(nint draft,nint previous,Func<nint,bool>? permissionWindow=null)
    {
        _draft=draft;_previous=previous;_permissionWindow=permissionWindow;
        if(previous!=0)GetWindowThreadProcessId(previous,out _previousPid);
        Sample();
        // Wasapi initialization may block the STA. Keep observing that interval.
        _observer=new(_=>Sample(),null,25,25);
    }
    private volatile bool _usbFocus;
    internal void ExpectUsbFocus(bool active)=>_usbFocus=active;
    private void Sample()
    {
        lock(_gate){
            if(_disposed)return;
            Phase stage=_stage;uint first=0,second=0;
            var foreground=GetForegroundWindow();
            Owner owner=foreground==0?Owner.Unavailable:foreground==_draft?Owner.Draft:foreground==_previous&&_previousPid!=0&&GetWindowThreadProcessId(foreground,out var pid)!=0&&pid==_previousPid?Owner.Previous:
                IsPermission(foreground,out first)?Owner.Permission:
                    IsPendingPicker(foreground,out second)?Owner.PendingPermission:Owner.Other;
            // Only the pressed/not-pressed state is observed. No key codes or
            // characters are retained. GetLastInputInfo includes harmless motion.
            bool inputHeld=Enumerable.Range(1,254).Any(key=>(!_usbFocus||key!=Tab5VoiceUsbFocus.Key)&&(GetAsyncKeyState(key)&0x8000)!=0);
            // A click is only tolerated on the explicit prompt of this exact draft.
            bool click=inputHeld&&_promptWindow!=0&&(GetAsyncKeyState(1)&0x8000)!=0&&
                !Enumerable.Range(2,253).Any(k=>(GetAsyncKeyState(k)&0x8000)!=0)&&
                GetWindowThreadProcessId(_promptWindow,out uint promptPid)!=0&&promptPid==Environment.ProcessId&&
                GetCursorPos(out var point)&&WindowFromPoint(point)==_promptWindow;
            bool gap=owner==Owner.Unavailable&&!inputHeld&&
                Tab5DesktopActivation.ReadInputAvailability()==Tab5DesktopActivation.InputAvailability.ForegroundPending;
            if(!_policy.Revoked&&_lastOwner!=owner){
                if(_lastOwner.HasValue)_changes++;
                _lastOwner=owner;
            }
            _policy.Observe(owner,inputHeld,stage,Classify(owner,first,second),gap,click);
        }
    }
    private static bool IsPendingPicker(nint window,out uint pid)
    {
        GetWindowThreadProcessId(window,out pid);if(pid==0)return false;
        using var process=OpenProcess(0x1000,false,pid);if(process.IsInvalid)return false;
        var path=new StringBuilder(1024);int size=path.Capacity;if(!QueryFullProcessImageName(process,0,path,ref size))return false;
        string windows=Environment.GetFolderPath(Environment.SpecialFolder.Windows);var windowClass=new StringBuilder(256);var title=new StringBuilder(512);
        return GetClassName(window,windowClass,windowClass.Capacity)>0&&GetWindowText(window,title,title.Capacity)==0&&
            PendingMicrophonePicker(path.ToString(),windows,windowClass.ToString());
    }
    internal static bool PendingMicrophonePicker(string path,string windows,string windowClass)=>
        !string.IsNullOrEmpty(windows)&&string.Equals(path,Path.Combine(windows,"System32","PickerHost.exe"),StringComparison.OrdinalIgnoreCase)&&
        windowClass is "Shell_SystemDim" or "Shell_SystemDialog";
    private bool IsPermission(nint window,out uint pid)
    {
        pid=0;
        if(_permissionWindow is not null)return _permissionWindow(window);
        GetWindowThreadProcessId(window,out pid);if(pid==0)return false;
        if(_permissionProcesses.TryGetValue(pid,out bool known))return known||OwnedMicrophonePicker(window,pid);
        if(_permissionProcesses.Count>=32)return false;
        string path="";
        using(var process=OpenProcess(0x1000,false,pid)){
            if(!process.IsInvalid){var value=new StringBuilder(1024);int size=value.Capacity;if(QueryFullProcessImageName(process,0,value,ref size))path=value.ToString();}
        }
        bool permission=PermissionProcess(path,Environment.GetFolderPath(Environment.SpecialFolder.Windows));
        _permissionProcesses[pid]=permission;return permission||OwnedMicrophonePicker(window,pid,path);
    }
    private static bool OwnedMicrophonePicker(nint window,uint pid,string? path=null)
    {
        if(path is null){using var process=OpenProcess(0x1000,false,pid);if(process.IsInvalid)return false;
            var value=new StringBuilder(1024);int size=value.Capacity;if(!QueryFullProcessImageName(process,0,value,ref size))return false;path=value.ToString();}
        string windows=Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if(string.IsNullOrEmpty(windows)||!string.Equals(path,Path.Combine(windows,"System32","PickerHost.exe"),StringComparison.OrdinalIgnoreCase))return false;
        var name=new StringBuilder(256);var title=new StringBuilder(512);
        if(GetClassName(window,name,name.Capacity)==0||GetWindowText(window,title,title.Capacity)==0)return false;
        string executable=Environment.ProcessPath??"";var names=new List<string>();
        if(executable.Length>0){names.Add(Path.GetFileNameWithoutExtension(executable));
            try{var info=FileVersionInfo.GetVersionInfo(executable);names.Add(info.FileDescription??"");names.Add(info.ProductName??"");}
            catch(Exception e) when(e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception){}}
        return OwnedMicrophonePicker(path,windows,name.ToString(),title.ToString(),names);
    }
    internal static bool OwnedMicrophonePicker(string path,string windows,string windowClass,string title,IEnumerable<string> names)
    {
        if(string.IsNullOrEmpty(windows)||!string.Equals(path,Path.Combine(windows,"System32","PickerHost.exe"),StringComparison.OrdinalIgnoreCase)||
            windowClass!="Shell_SystemDialog")return false;
        foreach(string name in names.Where(n=>!string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.OrdinalIgnoreCase)){
            string expected=$"允许 {name} 访问你的麦克风";
            if(string.Equals(title,expected+"?",StringComparison.OrdinalIgnoreCase)||
                string.Equals(title,expected+"？",StringComparison.OrdinalIgnoreCase)||
                string.Equals(title,$"Allow {name} to access your microphone?",StringComparison.OrdinalIgnoreCase))return true;
        }
        return false;
    }
    internal static bool PermissionProcess(string path,string windows)
    {
        // These are protected Windows permission hosts, not a title/name match
        // against arbitrary user programs. No elevation or global permission edit.
        if(string.IsNullOrEmpty(path)||string.IsNullOrEmpty(windows))return false;
        string system=Path.Combine(windows,"System32");
        if(new[]{"RuntimeBroker.exe","consent.exe","ConsentUXClient.exe"}.Any(name=>
            string.Equals(path,Path.Combine(system,name),StringComparison.OrdinalIgnoreCase)))return true;
        return string.Equals(path,Path.Combine(windows,"SystemApps","Microsoft.Windows.AppRep.ChxApp_cw5n1h2txyewy","CHXSmartScreen.exe"),StringComparison.OrdinalIgnoreCase);
    }
    // UI thread only. Becoming foreground or observing a pressed mouse button
    // is not consent. Require both native pointer events on this offer.
    internal sealed class ClickGate {
        private long _offered=-1,_accepted=-1;
        private uint _device;
        internal bool Offered=>_offered>=0;
        internal bool Pending=>Offered&&_accepted<0;
        internal bool Accepted=>Offered&&!Pending;
        internal void Begin(long now){if(!Offered)_offered=now;}
        internal void Disarm()=>_device=0;
        internal bool Expired(long now)=>Pending?now-_offered>=8000:Offered&&now-_accepted>=2200;
        internal void Pointer(bool down,uint device,uint origin,bool hit,long now){
            uint prior=_device;Disarm();
            if(!Pending||now<_offered||Expired(now)||!hit||origin!=1||device is not (2 or 4 or 8 or 16))return;
            if(down)_device=device;
            else if(prior==device)_accepted=now;
        }
    }
    // The same draft can win foreground asynchronously. Do not turn normal
    // activation into a click requirement while its acquisition window is open.
    internal sealed class Acquisition(long started,long preparationStart,bool usb) {
        const int NaturalMs=2200;
        // Offer the paired gesture by the first ordinary USB polls. Keep R9's
        // 5 s challenge budget for slow audio opens and the full non-USB wait.
        const int UsbOfferMs=600;
        readonly long _offerAfter=usb?Math.Clamp(3200-(started-preparationStart),300,UsbOfferMs):NaturalMs;
        internal bool RetryWindow(long now)=>usb&&now-started>=300&&!Due(now);
        long _deadline=started+NaturalMs;
        internal bool Due(long now)=>now-started>=_offerAfter;
        internal void UsbOffered(long now)=>_deadline=now+NaturalMs;
        internal bool Expired(long now)=>now>=_deadline;
    }
    internal sealed class Stability {
        private long _since=-1,_version=-1;
        internal bool Ready(long now,long version,bool focused){
            if(!focused){_since=-1;return false;}
            if(_since<0||_version!=version){_since=now;_version=version;}
            return now-_since>=350;
        }
    }
    internal async Task<bool> RestoreAsync(Acquisition acquisition,Func<bool> focused,Action restore,CancellationToken token,Action<bool>? waiting=null,ClickGate? click=null)
    {
        long started=Environment.TickCount64,next=0;
        var stable=new Stability();
        while(Environment.TickCount64-started<60000){
            token.ThrowIfCancellationRequested();Sample();
            if(Revoked)return false;
            bool prompt=Waiting;waiting?.Invoke(prompt);
            long now=Environment.TickCount64;
            long version;lock(_gate)version=_policy.Interruptions;
            if(click?.Expired(now)==true){_timeout=StopReason.FocusTimeout;return false;}
            bool ready=!prompt&&focused()&&click?.Pending!=true;
            if(stable.Ready(now,version,ready)){
                lock(_gate)_stableVersion=version;
                if(Current()&&focused())return true;
            }
            if(!prompt&&!ready){
                // Schedule the deadline even when the last 100 ms retry was late.
                if(now>=next||acquisition.Expired(now)){restore();next=now+100;}
            }
            if(!ready&&click?.Offered!=true&&!SawPermission&&acquisition.Expired(now)&&(prompt||!focused())){
                _timeout=StopReason.FocusTimeout;return false;
            }
            await Task.Delay(50,token);
        }
        _timeout=StopReason.PreparationTimeout;
        return false;
    }
    public void Dispose(){lock(_gate){_disposed=true;}_observer.Dispose();}
    [DllImport("user32.dll")]private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")]private static extern uint GetWindowThreadProcessId(nint window,out uint process);
    [DllImport("user32.dll")]private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]private static extern int GetClassName(nint window,StringBuilder value,int size);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]private static extern int GetWindowText(nint window,StringBuilder value,int size);
    [DllImport("kernel32.dll",SetLastError=true)]private static extern SafeProcessHandle OpenProcess(uint access,bool inherit,uint pid);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]private static extern bool QueryFullProcessImageName(SafeProcessHandle process,int flags,StringBuilder path,ref int size);
}
