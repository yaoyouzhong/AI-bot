using System.Runtime.InteropServices;
using System.Text.Json;
using NAudio.CoreAudioApi;

namespace AIBotBridge;

internal sealed record Tab5VoiceSettings(bool Enabled=true,string DjiId="",string Shortcut="LeftAltSpace",string Provider="doubao")
{
    private static string PathName=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"AIBotBridge","tab5-voice.json");
    internal static Tab5VoiceSettings Load() {
        try{return JsonSerializer.Deserialize<Tab5VoiceSettings>(File.ReadAllText(PathName))??new();}
        catch(Exception ex) when(ex is IOException or JsonException or UnauthorizedAccessException){return new();}
    }
    internal void Save(){Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);File.WriteAllText(PathName,JsonSerializer.Serialize(this));}
}

// Owns a private draft box. Never reads clipboard contents or types into Codex/other windows.
internal sealed class Tab5VoiceDraft(Func<string> shortcut,Func<string,bool>? physicalToggle=null,
    Tab5DoubaoMicrophone? microphone=null,Func<Tab5DoubaoVoice?>? voiceFactory=null) : Form, ITab5VoiceEditor
{
    private readonly TextBox _text=new(){Multiline=true,Dock=DockStyle.Fill,MaxLength=10000,Font=new Font("Microsoft YaHei UI",14),ImeMode=ImeMode.On};
    private bool _allowClose;
    private string _speechPrefix="";
    private bool _normalizeSpeech;
    private IntPtr _previousWindow;
    private uint _previousProcess;
    private Tab5DoubaoVoice? _doubao;
    private Func<Func<bool>,bool>? _usbToggle;
    private Tab5DoubaoUsbCapture? _usbCapture;
    private bool CaptureStopped=>_usbCapture?.Stopped??_doubao?.CaptureStopped??true;
    internal void BindUsbVoice(Func<Func<bool>,bool>? toggle){
        if(!CaptureStopped)throw new InvalidOperationException("豆包正在处理其他语音，请先结束后重试");
        _usbToggle=toggle;_usbCapture=null;
    }
    private readonly Tab5DoubaoMicrophone _microphone=microphone??new();
    private bool _completionHandled;
    private Tab5VoiceFocusRecovery? _focusRecovery;
    private string _focusEvent="none";
    private int _textUpdates,_textPeak;
    private readonly Label _status=new(){Name="voice-status",Text="使用豆包识别，回到 TAB5 检查后手动发送。",AutoSize=true,Padding=new Padding(0,0,0,8),Margin=Padding.Empty,Dock=DockStyle.Fill};
    private readonly TableLayoutPanel _layout=new(){Dock=DockStyle.Fill,ColumnCount=1,RowCount=2,Padding=new Padding(8)};
    internal string TriggerMode=>_usbCapture!=null?"verified USB shortcut":_doubao is null?"native control not yet checked":"native control (runtime checked)";
    internal string MicrophoneDiagnostic=>_microphone.Diagnostic+$"; focusRecovery={_focusRecovery?.Outcome??"not-started"}; focusAttempts={_focusRecovery?.Attempts??0}; recognizerState={_doubao?.LastState.ToString()??"unknown"}; recognizerStates={_doubao?.StateDiagnostic??""}; textUpdates={_textUpdates}; textPeakChars={_textPeak}; lastFocusEvent={_focusEvent}";
    internal void MaintainMicrophone(bool captureFinished) {
        if(captureFinished&&CaptureStopped)_microphone.Release();
        else _microphone.RetryRestore();
    }
    protected override CreateParams CreateParams {
        get{var cp=base.CreateParams;cp.ExStyle|=0x80;return cp;} // TOOLWINDOW: no task switcher preview
    }
    internal void InitializeDraft() {
        SuspendLayout();AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;Font=SettingsWindow.BodyFont();
        Text="TAB5 语音输入";ClientSize=new Size(440,190);StartPosition=FormStartPosition.Manual;
        FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;Opacity=0;
        _text.KeyDown+=(_,e)=>{if(!e.Alt&&!e.Control)_normalizeSpeech=false;};
        _text.TextChanged+=(_,_)=>{_textUpdates++;_textPeak=Math.Max(_textPeak,_text.TextLength);};
        _text.Name="voice-transcript";_text.Margin=Padding.Empty;
        _layout.ColumnStyles.Add(new(SizeType.Percent,100));
        _layout.RowStyles.Add(new(SizeType.AutoSize));_layout.RowStyles.Add(new(SizeType.Percent,100));
        _layout.Controls.Add(_status,0,0);_layout.Controls.Add(_text,0,1);Controls.Add(_layout);
        SettingsWindow.FitScreen(this);ResumeLayout(true);
    }
    string ITab5VoiceEditor.Text=>_normalizeSpeech?Tab5SpeechTranscript.Project(_text.Text,_speechPrefix):_text.Text;
    internal string InputLayout=>Tab5InputMethod.CurrentName();
    public bool SafeFocus=>Visible&&GetForegroundWindow()==Handle&&_text.Focused;
    public bool FocusRecoveryPending=>_focusRecovery?.Pending==true;
    public bool CanResumeCapture=>_usbCapture==null&&_doubao?.CanRestoreFocus==true;
    public bool? CaptureRunning=>_usbCapture!=null?_usbCapture.Running:_doubao?.CaptureRunning;
    public bool TryRestoreFocus() {
        if(IsDisposed||!Visible||_completionHandled){_focusRecovery?.Finish();return false;}
        string? before=_focusRecovery?.Outcome;
        var foreground=GetForegroundWindow();
        bool restored=_focusRecovery?.TryRestore()==true;
        if(before!=_focusRecovery?.Outcome)RecordFocusEvent(foreground);
        return restored;
    }
    private void RecordFocusEvent(IntPtr foreground) {
        GetWindowThreadProcessId(foreground,out uint process);
        string owner=foreground==IntPtr.Zero?"none":foreground==Handle?"draft":process==Environment.ProcessId?
            Control.FromHandle(foreground)?.GetType().Name??"bridge-native":"other-process";
        // Retain the last transition across takes, never window titles or text.
        _focusEvent=$"{DateTimeOffset.Now:HH:mm:ss}/{_focusRecovery?.Outcome}/foreground={owner}/editFocused={_text.Focused}/ime={_doubao?.LastState}/attempts={_focusRecovery?.Attempts}";
    }
    private bool RestoreDraftFocus() {
        // Restore only this owned draft while the same take is still recording.
        // No toggle/restart, shortcut, text mutation or global input-method change.
        Tab5DesktopActivation.Raise(Handle,allowInput:false);
        if(GetForegroundWindow()!=Handle)return false;
        ActiveControl=_text;_text.Select();
        return SafeFocus&&IsDoubaoLayout()&&_doubao?.CanRestoreFocus==true;
    }
    internal void Prepare() {
        _completionHandled=false;_status.Text="使用豆包识别，回到 TAB5 检查后手动发送。";
        // The IME still needs a real focused edit control, but normal TAB5
        // dictation must never expose a second desktop editor, including on failure.
        ShowInTaskbar=false;Opacity=0;Show();ActiveControl=_text;Activate();_text.Select();
    }
    internal void NoteFailure(string message){_status.Text=message;}
    // Keep the verified window pair and the same observer through the final idle RPC.
    private Tab5VoiceStartupFocus? _startup;
    private Func<bool>? _startAllowed;
    private Tab5DoubaoVoice.IdleProbe? _idleProbe;
    internal Task ObserveIdleAsync(CancellationToken token)=>_idleProbe?.ObserveAsync(token)??Task.CompletedTask;
    private long _closeGeneration;
    private void LostDuringStartup(object? sender,EventArgs e)=>_startup?.LostEditorFocus();
    internal void EndStartup(){
        _startAllowed=null;_idleProbe=null;
        if(_startup is not {} focus)return;
        _startup=null;
        _text.LostFocus-=LostDuringStartup;
        focus.Dispose();
    }
    internal async Task PrepareAsync(CancellationToken token,Func<Task<string?>>? prepareInput=null,Func<bool>? leasePhysical=null,Action<bool>? permissionWaiting=null,
        Func<bool>? bound=null,Func<Func<bool>,Task>? startMeter=null,Func<bool>? commit=null,bool observeIdle=false,Tab5VoicePreparation? usbTake=null,string? usbPort=null) {
        if(_startup!=null)throw new InvalidOperationException("语音正在准备，请稍候");
        try{await PrepareCoreAsync(token,prepareInput,leasePhysical,permissionWaiting,bound,startMeter,commit,observeIdle,usbTake,usbPort);}
        catch{EndStartup();throw;}
    }
    private async Task PrepareCoreAsync(CancellationToken token,Func<Task<string?>>? prepareInput,Func<bool>? leasePhysical,Action<bool>? permissionWaiting,
        Func<bool>? bound,Func<Func<bool>,Task>? startMeter,Func<bool>? commit,bool observeIdle,Tab5VoicePreparation? usbTake,string? usbPort) {
        long opened=_closeGeneration;
        bool Bound()=>!token.IsCancellationRequested&&opened==Interlocked.Read(ref _closeGeneration)&&(bound?.Invoke()??true);
        void CheckRequest(){
            if(!Bound()||IsDisposed||_text.IsDisposed)throw new OperationCanceledException(token);
        }
        CheckRequest();
        // A network request can arrive while this user's desktop is locked.
        // Stop before loading the IME, leasing an input or showing the draft.
        if(WindowsSessionLock.Read()!=false||!Tab5DesktopActivation.IsInteractive()){
            Tab5VoiceTiming.Log("desktop-unavailable",Environment.TickCount64);
            throw new OperationCanceledException(token);
        }
        var foreground=GetForegroundWindow();
        // Observe switches during recovery without materializing either WinForms handle.
        var focus=_startup=new Tab5VoiceStartupFocus(0,foreground);
        long prepareStarted=Environment.TickCount64;
        await _microphone.Recovery.WaitAsync(token);
        Tab5VoiceTiming.Log("prepare-recovery",prepareStarted);
        // Check BEFORE activating the hidden editor: a focus change can itself
        // end the user's desktop IME recording. Unknown state must fail closed.
        long controlStarted=Environment.TickCount64;
        _doubao??=voiceFactory is null?Tab5DoubaoVoice.TryCreate(()=>SafeFocus&&IsDoubaoLayout(),()=>_focusRecovery?.CanStopOwnedCapture==true):voiceFactory();
        if(_doubao is null)throw new InvalidOperationException(Tab5DoubaoAvailability.UnavailableMessage());
        if(!_doubao.IsIdle)throw new InvalidOperationException(_doubao.LastState<0?Tab5DoubaoAvailability.UnavailableMessage():"豆包正在处理其他语音，请先结束后重试");
        Tab5VoiceTiming.Log("prepare-control",controlStarted);
        CheckRequest();
        // Busy and unavailable paths must leave the draft completely uncreated.
        nint draft=Handle, editor=_text.Handle;
        focus.BindDraft(draft);
        void Validate(){
            CheckRequest();
            if(!IsHandleCreated||Handle!=draft||!_text.IsHandleCreated||_text.Handle!=editor)
                throw new OperationCanceledException(token);
        }
        Validate();
        // A retry may already be focused after an error. Show() is not a take boundary.
        _completionHandled=false;
        if(foreground==draft&&commit!=null){
            // Never restore another take's previous foreground. A source switch stays in the same take.
            _previousWindow=IntPtr.Zero;_previousProcess=0;
        }
        if(foreground!=draft) {
            _previousWindow=foreground;
            GetWindowThreadProcessId(foreground,out _previousProcess);
        }
        var area=Screen.FromPoint(Cursor.Position).WorkingArea;
        Location=new Point(area.Right-Width-20,area.Bottom-Height-20);
        if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;
        Validate();
        _text.LostFocus+=LostDuringStartup;
        Tab5VoiceClickPrompt? prompt=null;
        bool offered=false;
        void Dismiss(){
            if(prompt==null)return;
            focus.OfferClick(0);
            prompt.Dispose();prompt=null;
        }
        try {
            // Prepare resources only. The physical meter starts after the final focus gate.
            long inputStarted=Environment.TickCount64;
            string? input=prepareInput is null?null:await prepareInput();bool physical=leasePhysical?.Invoke()==true;
            Tab5VoiceTiming.Log("prepare-input",inputStarted);
            long leaseStarted=Environment.TickCount64;
            Validate();
            if(!focus.Revoked){
                if(_usbToggle!=null)await Task.Run(Tab5DoubaoUsbCapture.RequireIdle,token);
                Validate();
                await _microphone.AcquireAsync(input,physical);
                if(_usbToggle!=null){
                    var capture=new Tab5DoubaoUsbCapture(_usbToggle,()=>SafeFocus&&Tab5DesktopActivation.IsInteractive()&&WindowsSessionLock.Read()==false);
                    await Task.Run(()=>capture.Prepare(input),token);
                    _usbCapture=capture;
                }
            }
            Validate();
            Tab5VoiceTiming.Log("prepare-microphone-lease",leaseStarted);
            bool activated=false;
            bool recheckAfterPermission=false;
            async Task RestoreSameEditor() {
                int attempts=0;
                var click=new Tab5VoiceStartupFocus.ClickGate();
                Tab5VoiceUsbFocus? usb=null;
                long phaseStart=Environment.TickCount64;
                void ReleaseUsb(){
                    if(usb==null)return;
                    Tab5VoiceTiming.Log($"usb-focus proof {usb.Gate.Diagnostic}",phaseStart);
                    usbTake!.Offer=null;focus.ExpectUsbFocus(false);
                    usb.Dispose();usb=null;
                }
                var acquisition=new Tab5VoiceStartupFocus.Acquisition(phaseStart,prepareStarted,usbTake!=null);
                uint? retryInput=null;
                bool Focused(){
                    Validate();
                    if(usb!=null){
                        if(!usb.Gate.Live(Environment.TickCount64)||!Tab5DesktopActivation.IsInteractive()||
                           WindowsSessionLock.Read()!=false||(GetForegroundWindow()!=draft&&!focus.CanOfferClick()))throw new OperationCanceledException(token);
                        if(!usb.Gate.Complete(Environment.TickCount64)||Tab5VoiceUsbFocus.Held)return false;
                        ReleaseUsb();
                        focus.Activate(()=>{
                            Validate();
                            // A delayed grant can race the USB reply. Still require
                            // the full proof, but do not raise an already owned draft.
                            if(GetForegroundWindow()==draft){ActiveControl=_text;_text.Select();return;}
                            if(!focus.CanOfferClick())throw new OperationCanceledException(token);
                            attempts++;
                            var granted=Tab5DesktopActivation.Raise(draft,allowInput:false).Foreground;
                            Tab5VoiceTiming.Log($"usb-focus verified=True granted={granted}",phaseStart);
                            if(GetForegroundWindow()==draft){ActiveControl=_text;_text.Select();}
                        });
                    }
                    if(prompt!=null){
                        if(!Tab5DesktopActivation.IsInteractive())throw new OperationCanceledException(token);
                        if(click.Pending)return false;
                        if(!click.Accepted||!focus.CanOfferClick())throw new OperationCanceledException(token);
                        Dismiss();Validate();
                        // Exactly one normal activation in response to this offer. If Windows
                        // refuses, do not keep pulling focus or follow a different window.
                        focus.Activate(()=>{
                            Validate();
                            if(!focus.CanOfferClick())throw new OperationCanceledException(token);
                            attempts++;Activate();
                            if(GetForegroundWindow()==draft){ActiveControl=_text;_text.Select();}
                        });
                    }
                    return SafeFocus;
                }
                void Restore(){
                    Validate();
                    focus.Activate(()=>{
                        if(!Tab5DesktopActivation.IsInteractive())return;
                        if(click.Pending)return;
                        if(!activated){
                            activated=true;attempts++;
                            if(!Visible){
                                Opacity=0;Show();
                            }
                            Validate();
                            // Show may pump messages. Re-sample before any explicit activation.
                            if(GetForegroundWindow()!=draft)focus.Activate(()=>{
                                Validate();
                                if(!Tab5DesktopActivation.IsInteractive()||!focus.CanOfferClick())return;
                                var input=usbTake!=null&&!offered&&!focus.SawPermission?LastDesktopInput():null;
                                var request=Tab5DesktopActivation.Raise(draft,allowInput:false);
                                if(!request.Foreground&&!request.InputBlocked)retryInput=input;
                                Tab5VoiceTiming.Log($"foreground-request granted={request.Foreground}",phaseStart);
                            });
                        }else if(!offered&&retryInput is uint previousInput&&acquisition.RetryWindow(Environment.TickCount64)){
                            // One ordinary retry for a transient refusal, only while the
                            // original foreground is unchanged and the desktop stayed idle.
                            retryInput=null;
                            if(GetForegroundWindow()!=draft&&!focus.SawPermission&&focus.CanOfferClick()&&
                               WindowsSessionLock.Read()==false&&LastDesktopInput()==previousInput){
                                Validate();
                                attempts++;
                                var retry=Tab5DesktopActivation.Raise(draft,allowInput:false);
                                Tab5VoiceTiming.Log($"foreground-retry granted={retry.Foreground}",phaseStart);
                            }
                        }
                        if(GetForegroundWindow()==draft){
                            if(!_text.Focused){ActiveControl=_text;_text.Select();}
                        }else if(!offered&&acquisition.Due(Environment.TickCount64)&&focus.CanOfferClick()){
                            Validate();
                            offered=true;
                            if(usbTake!=null){
                                usb=usbTake.OpenFocus(usbPort!,foreground);
                                Tab5VoiceTiming.Log($"usb-focus armed={usb!=null}",phaseStart);
                                if(usb==null)throw new OperationCanceledException(token);
                                acquisition.UsbOffered(Environment.TickCount64);
                                focus.ExpectUsbFocus(true);usbTake.Offer=usb.Gate;
                                return;
                            }
                            prompt=new Tab5VoiceClickPrompt(click);
                            focus.OfferClick(prompt.Present());
                            Validate();
                            click.Begin(Environment.TickCount64);
                        }
                    });
                }
                void Waiting(bool waiting){
                    if(prompt!=null){
                        Validate();
                        if(!Tab5DesktopActivation.IsInteractive()||!focus.PromptStillValid)throw new OperationCanceledException(token);
                        return; // A held click is not a second permission dialog.
                    }
                    if(waiting&&focus.SawPermission)recheckAfterPermission=true;
                    if(!waiting&&recheckAfterPermission){activated=false;recheckAfterPermission=false;}
                    permissionWaiting?.Invoke(waiting&&focus.SawPermission);
                }
                try{
                    if(await focus.RestoreAsync(acquisition,Focused,Restore,token,Waiting,click)){
                        Validate();
                        return;
                    }
                }finally{ReleaseUsb();}
                var failure=focus.DescribeFailure(Environment.TickCount64-phaseStart,attempts,Visible,_text.Focused);
                Tab5LocalDiagnostics.Write(failure.Diagnostic+focus.TransitionDiagnostic+Tab5VoiceTiming.Stamp);
                throw new InvalidOperationException(failure.Message(UiText.Language=="en"));
            }
            long started=Environment.TickCount64;
            await RestoreSameEditor();
            Tab5VoiceTiming.Log("prepare-focus-stable",started);
            focus.BeginInputMethod();
            long imeStarted=Environment.TickCount64;
            _=Tab5InputMethod.Ensure(()=>SafeFocus,IsDoubaoLayout,()=>Tab5InputMethod.ActivateDoubao(()=>SafeFocus));
            // TSF can open its permission UI asynchronously. Yield and recheck
            // the same editor before the one and only StartCapture operation.
            await RestoreSameEditor();
            if(!IsDoubaoLayout())throw new InvalidOperationException(Tab5DoubaoAvailability.SwitchInput);
            Tab5VoiceTiming.Log("prepare-input-method",imeStarted);
            if(!_doubao.IsIdle)throw new InvalidOperationException(_doubao.LastState<0?Tab5DoubaoAvailability.UnavailableMessage():"豆包正在处理其他语音，请先结束后重试");
            Validate();
            if(!focus.Current()||!SafeFocus||!Tab5DesktopActivation.IsInteractive()||commit?.Invoke()==false)
                throw new OperationCanceledException(token);
            if(startMeter!=null){
                long meterStarted=Environment.TickCount64;
                await startMeter(()=>Bound()&&focus.CanOpenMeter(editor));
                Tab5VoiceTiming.Log("prepare-meter",meterStarted);
                Validate();
                if(!focus.Current()||!SafeFocus)await RestoreSameEditor();
            }
            Validate();
            if(!focus.Current()||!SafeFocus||!IsDoubaoLayout()||!_doubao.IsIdle||!Tab5DesktopActivation.IsInteractive())
                throw new OperationCanceledException(token);
            // Worker rechecks the same no-UI binding as the physical meter.
            if(observeIdle)_idleProbe=new(()=>Bound()&&Tab5DesktopActivation.IsInteractive()&&focus.CanOpenMeter(editor),
                Tab5VoiceHost.ClaimIdleDiagnostic);
            _startAllowed=()=>ReferenceEquals(_startup,focus)&&Bound()&&!IsDisposed&&!_text.IsDisposed&&
                IsHandleCreated&&Handle==draft&&_text.IsHandleCreated&&_text.Handle==editor&&
                Tab5DesktopActivation.IsInteractive()&&focus.CanOpenMeter(editor)&&SafeFocus;
            Tab5LocalDiagnostics.Write($"VOICE_PREPARE permissionObserved={focus.SawPermission} restored={SafeFocus}"+focus.TransitionDiagnostic+Tab5VoiceTiming.Stamp);
        }catch{_microphone.Release();throw;}
        finally{
            Dismiss();
        }
    }
    internal async Task PrepareSwitchAsync(CancellationToken token,Func<Task<string?>> prepareInput) {
        if(!SafeFocus||!((ITab5VoiceEditor)this).RecognitionComplete)
            throw new InvalidOperationException("请先等待大疆识别结束，原文字已保留");
        _microphone.Release();
        await PrepareAsync(token,prepareInput);
        // A second IME segment appends to the committed first segment.
        _text.SelectionStart=_text.TextLength;_text.SelectionLength=0;
    }
    internal void CompleteReview() {
        if(!Visible||_completionHandled)return;
        if(!CaptureStopped)return;
        _completionHandled=true;
        _focusRecovery?.Finish();
        _microphone.Release();
        var previous=_previousWindow;_previousWindow=IntPtr.Zero;
        // Restore only while we still own the foreground. Do not interrupt a
        // window the user deliberately switched to during recognition.
        if(GetForegroundWindow()==Handle&&previous!=IntPtr.Zero&&IsWindow(previous)&&IsWindowVisible(previous)) {
            GetWindowThreadProcessId(previous,out var process);
            if(process==_previousProcess)SetForegroundWindow(previous);
        }
        Hide();
    }
    bool ITab5VoiceEditor.Start() {
        var allowed=_startAllowed;
        _startAllowed=null;
        try{return allowed!=null&&allowed()&&StartBound(allowed);}
        finally{
            // Only a failed 0/0 observation temporarily retains the original
            // focus observer. No reusable start permission survives this call.
            if(_idleProbe?.Pending!=true)EndStartup();
        }
    }
    private bool StartBound(Func<bool> allowed) {
        if(_normalizeSpeech)_text.Text=Tab5SpeechTranscript.Project(_text.Text,_speechPrefix);
        _speechPrefix=_text.Text;_normalizeSpeech=true;
        if(!SafeFocus)throw new InvalidOperationException("语音草稿窗口未获得输入焦点");
        if(!IsDoubaoLayout())throw new InvalidOperationException(Tab5DoubaoAvailability.SwitchInput);
        _doubao??=Tab5DoubaoVoice.TryCreate(()=>SafeFocus&&IsDoubaoLayout());
        if(_doubao is not null) {
            if(_usbCapture!=null){
                _focusRecovery=null;
                return _usbCapture.Start(()=>allowed()&&IsDoubaoLayout(),EndStartup);
            }
            bool started=_doubao.Start(allowed,_idleProbe);
            if(started) {
                _focusRecovery=new(()=>SafeFocus,()=>_doubao.CanRestoreFocus,Tab5DesktopActivation.IsInteractive,LastDesktopInput,RestoreDraftFocus);
                _focusRecovery.Begin();
            }
            return started;
        }
        if(!allowed())return false;
        if(!(physicalToggle?.Invoke(shortcut())??false))throw new InvalidOperationException("此豆包版本尚未支持无线触发，USB 键盘也未连接");
        return true;
    }
    bool ITab5VoiceEditor.Stop()=>_usbCapture!=null?_usbCapture.Stop():_doubao is not null?_doubao.Stop():SafeFocus&&(physicalToggle?.Invoke(shortcut())??false);
    bool ITab5VoiceEditor.CaptureStopped=>CaptureStopped;
    bool ITab5VoiceEditor.RecognitionComplete=>_usbCapture?.Confirmed??_doubao?.CaptureStopped==true;
    void ITab5VoiceEditor.ObserveSafeFocus() {
        _doubao?.ObserveCapture();
        bool pending=_focusRecovery?.Pending==true;
        _focusRecovery?.ObserveSafeFocus();
        if(pending)RecordFocusEvent(GetForegroundWindow());
    }
    void ITab5VoiceEditor.Clear(){_normalizeSpeech=false;_speechPrefix="";_text.Clear();_textUpdates=_textPeak=0;}
    private static bool IsDoubaoLayout() {
        return Tab5InputMethod.IsDoubao(Tab5InputMethod.CurrentName());
    }
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] [return:MarshalAs(UnmanagedType.Bool)] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window,out uint process);
    [DllImport("user32.dll")] [return:MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindow(IntPtr window);
    [DllImport("user32.dll")] [return:MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindowVisible(IntPtr window);
    [StructLayout(LayoutKind.Sequential)] private struct LastInputInfo {public uint Size,Time;}
    [DllImport("user32.dll")] [return:MarshalAs(UnmanagedType.Bool)] private static extern bool GetLastInputInfo(ref LastInputInfo info);
    private static uint? LastDesktopInput() {
        var info=new LastInputInfo{Size=(uint)Marshal.SizeOf<LastInputInfo>()};
        return GetLastInputInfo(ref info)?info.Time:null;
    }
    protected override void OnFormClosing(FormClosingEventArgs e){if(!_allowClose&&e.CloseReason==CloseReason.UserClosing){e.Cancel=true;Interlocked.Increment(ref _closeGeneration);Hide();}base.OnFormClosing(e);}
    internal void Shutdown(){
        EndStartup();
        try {
            _microphone.Recovery.GetAwaiter().GetResult();
            if(CaptureStopped)_microphone.RestoreAsync().GetAwaiter().GetResult();
        } catch(Exception ex) when(Tab5DoubaoMicrophone.IsRestoreError(ex)) { /* Startup recovery retains the journal. */ }
        finally {_allowClose=true;Close();Dispose();}
    }
}

internal interface ITab5VoiceEndpoint : IDisposable
{
    Task<Tab5VoiceReply> HandleAsync(JsonElement request,CancellationToken token);
    Task<Tab5VoiceReply> HandleAsync(JsonElement request,CancellationToken token,bool waitForFinal)=>HandleAsync(request,token);
    void ShowSettings(IWin32Window owner);
}
internal sealed class Tab5VoiceHost : ITab5VoiceEndpoint
{
    internal string Diagnostic=>_session.Diagnostic+(_native is not null?"; recognizer=Windows SAPI; directPcm=true":"; trigger="+_draft.TriggerMode+"; "+_draft.MicrophoneDiagnostic);
    internal bool Busy => _preparing || _session.Active;
    internal bool SettingsEnabled => true;
    private readonly Control _dispatcher=new();
    private readonly System.Windows.Forms.Timer _timer=new(){Interval=100};
    private Tab5VoiceSettings _settings;
    private readonly Tab5VoiceDraft _draft;
    private Tab5VoiceSession _session;
    private ITab5VoiceAudio _audio;
    private WindowsSpeechBackend? _native;
    private readonly bool _allowNativeBackend;
    private readonly Func<Tab5VoiceSettings,bool,bool>? _guidePermission;
    private bool _disposed;
    private readonly bool _usesDraft;
    private bool _preparing;
    // Reserve only on an actual authenticated 0/0 reply. Focus failures and normal starts cost nothing.
    private static int _idleOnce=Environment.GetEnvironmentVariable("AIBOT_TAB5_DOUBAO_IDLE_ONCE")=="1"?1:0;
    internal static bool ClaimIdleDiagnostic()=>Interlocked.CompareExchange(ref _idleOnce,0,1)==1;
    private Tab5VoicePreparation? _preparation;
    internal Tab5VoiceHost(Tab5VoiceSettings? settings=null,ITab5VoiceAudio? audio=null,ITab5VoiceEditor? editor=null,Func<string,bool>? physicalToggle=null,
        Func<Tab5VoiceSettings,bool,bool>? guidePermission=null) {
        // Retain the legacy field for file compatibility; recording is explicitly
        // initiated by the user and no longer needs a second enable switch.
        _settings=(settings??Tab5VoiceSettings.Load()) with {Enabled=true};
        _usesDraft=editor is null;
        _allowNativeBackend=audio is null&&editor is null;
        _guidePermission=guidePermission??(_allowNativeBackend?Tab5VoicePermission.GuideRecording:null);
        _dispatcher.CreateControl();
        _draft=new(()=>_settings.Shortcut,physicalToggle);_draft.InitializeDraft();
        _audio=audio??new Tab5VoiceAudio(()=>_settings.DjiId);
        _session=new(_audio,editor??_draft);
        _timer.Tick+=(_,_)=> {try{
            using var timing=new Tab5UiWorkTiming("voice");
            _preparation?.Tick();
            _session.Tick();
            timing.Step("session");
            // Keep the selected input until text delivery finishes as well as
            // capture. Native idle alone must not reconfigure a pending result.
            _draft.MaintainMicrophone(!_preparing&&!_session.Active);
            timing.Step("microphone");
            if(_native is null&&!_preparing&&_session.Snapshot().State is "review" or "cancelled")_draft.CompleteReview();
            if(_native is null&&!_preparing&&_session.Snapshot().State=="error") {
                _draft.NoteFailure(_session.Snapshot().Message);
                if(((ITab5VoiceEditor)_draft).CaptureStopped)_draft.CompleteReview();
            }
            timing.Step("review");
        }catch(Exception ex) when(IsAudioError(ex)){_session.Fail("音频设备已断开，请重新开始");}};
        _timer.Start();
        // Populate metadata off the UI thread, without opening capture or
        // changing the IME. Cold enumeration need not wait for a microphone tap.
        if(_audio is Tab5VoiceAudio actual)_=actual.PrefetchAsync(false);
        if(_usesDraft)_=Tab5CodexComposer.PrepareReaderAsync();
    }
    internal static bool IsAudioError(Exception ex)=>ex is InvalidOperationException or NAudio.MmException or COMException;
    private void SelectBackend(){
        if(!_allowNativeBackend)return;
        if(_settings.Provider is not ("windows" or "doubao"))throw new InvalidOperationException("语音识别方式无效，请在语音设置中重新选择。");
        bool windows=_settings.Provider=="windows";
        if(windows==(_native is not null))return;
        _session.Dispose();
        if(windows){_native=new(()=>_settings.DjiId);_audio=_native;_session=new(_native,_native);}
        else{_native=null;_audio=new Tab5VoiceAudio(()=>_settings.DjiId);_session=new(_audio,_draft);}
    }
    public Task<Tab5VoiceReply> HandleAsync(JsonElement request,CancellationToken token)=>HandleAsync(request,token,false);
    public Task<Tab5VoiceReply> HandleAsync(JsonElement request,CancellationToken token,bool waitForFinal)=>
        HandleBoundAsync(request,token,waitForFinal,null,()=>true);
    internal Task<Tab5VoiceReply> HandleBoundAsync(JsonElement request,CancellationToken token,bool waitForFinal,object? binding,Func<bool> authorized,string transport="local",string? usbPort=null,Func<Func<bool>,bool>? usbToggle=null,Func<string,nint,Action,Tab5VoiceUsbFocus?>? claudeFocus=null) {
        var completion=new TaskCompletionSource<Tab5VoiceReply>(TaskCreationOptions.RunContinuationsAsynchronously);
        if(_disposed){completion.SetException(new InvalidOperationException("语音服务已关闭"));return completion.Task;}
        long queued=Environment.TickCount64;
        _dispatcher.BeginInvoke(async ()=> {
            if(token.IsCancellationRequested){completion.TrySetCanceled(token);return;}
            bool ownsPreparation=false;
            Tab5VoicePreparation? preparing=null;
            Tab5VoiceTiming.Attempt? trace=null;
            string outcome="interrupted";
            try {
                if(request.ValueKind==JsonValueKind.Object&&request.TryGetProperty("op",out var requestOp)&&requestOp.ValueKind==JsonValueKind.String&&requestOp.GetString()=="start")Tab5VoiceTiming.Log("ui-dispatch",queued);
                if(!authorized())throw new Tab5VoiceRequestException("语音会话已失效");
                if(_preparation is {} pending&&pending.Matches(request,binding)&&(_preparing||pending.Snapshot().State is "error" or "cancelled")){
                    completion.TrySetResult(pending.Handle(request,binding,transport=="USB"));return;
                }
                if(_preparing&&_preparation is {} current&&current.SameStart(request,binding)){
                    completion.TrySetResult(current.Snapshot());return;
                }
                if(_preparing&&_preparation is {Finished:false} old&&old.Superseded(request,binding))
                    old.Cancel("语音会话已变化，已停止准备");
                if(_preparing)throw new Tab5VoiceRequestException("语音正在准备，请稍候");
                bool starts=!_session.Active&&request.TryGetProperty("op",out var startOp)&&startOp.GetString()=="start"&&
                    request.TryGetProperty("taskId",out var startTask)&&startTask.ValueKind==JsonValueKind.String&&Guid.TryParseExact(startTask.GetString(),"D",out _);
                if(starts&&_guidePermission?.Invoke(_settings,Tab5VoiceSession.ForceTab5(request))==true){
                    completion.TrySetResult(new("",request.GetProperty("taskId").GetString()!,"","error",Tab5VoicePermission.RecordingHint,""));return;
                }
                if(starts)SelectBackend();
                if(_native is {} native){
                    if(starts){_preparing=true;ownsPreparation=true;await native.PrepareAsync(token);}
                    else if(_session.NeedsSourcePreparation(request)){_preparing=true;ownsPreparation=true;}
                    var nativeResult=await _session.HandleAsync(request,token,prepareTab5:native.PrepareAsync,waitForFinal:waitForFinal);
                    if(_disposed)throw new OperationCanceledException(token);
                    completion.TrySetResult(nativeResult);return;
                }
                if(_usesDraft&&_session.NeedsSourcePreparation(request)) {_preparing=true;ownsPreparation=true;}
                if(_usesDraft&&!_session.Active&&request.TryGetProperty("op",out var op)&&op.GetString()=="start"&&
                    request.TryGetProperty("taskId",out var task)&&task.ValueKind==JsonValueKind.String&&Guid.TryParseExact(task.GetString(),"D",out _)) {
                    _preparing=true;ownsPreparation=true;
                    _preparation?.Dispose();preparing=_preparation=new(request,token,binding:binding);token=preparing.Token;
                    trace=new();
                    string route=transport is "USB" or "BLE" or "Wi-Fi"?transport:"local";
                    Tab5VoiceTiming.Log($"request-route transport={route}",Environment.TickCount64);
                    bool observeIdle=binding!=null&&Volatile.Read(ref _idleOnce)==1;
                    // Clone before acknowledging: the transport owns the original
                    // JsonDocument and may dispose it as soon as the reply returns.
                    request=request.Clone();
                    _=PublishPreparingAsync(preparing,completion);
                    long focusStarted=Environment.TickCount64;
                    var metadata=(_audio as Tab5VoiceAudio)?.PrefetchAsync(Tab5VoiceSession.ForceTab5(request))??Task.CompletedTask;
                    var settings=_settings;
                    bool Bound()=>!_disposed&&ReferenceEquals(preparing,_preparation)&&ReferenceEquals(settings,_settings)&&authorized();
                    if(settings.Shortcut=="LeftAltSpace"&&usbToggle!=null)preparing.ClaudeFocus=claudeFocus;
                    _draft.BindUsbVoice(transport=="USB"&&binding!=null&&settings.Shortcut=="LeftAltSpace"?usbToggle:null);
                    await _draft.PrepareAsync(token,async ()=> {
                        await metadata;token.ThrowIfCancellationRequested();
                        if(_audio is not Tab5VoiceAudio actual)return null;
                        return await Tab5VoicePreparation.RunAudioAsync(()=>{
                            actual.Prepare(Tab5VoiceSession.ForceTab5(request));return actual.ExistingInputId;
                        },token);
                    },()=>_audio is Tab5VoiceAudio {LeasePhysicalInput:true},value=>preparing.PermissionWaiting=value,
                        Bound,_audio is Tab5VoiceAudio meter && !Tab5VoiceSession.ForceTab5(request)
                            ?allowed=>Task.Run(()=>meter.StartPreparedMeter(allowed)):null,
                        ()=>{preparing.Tick();return preparing.TryCommit(Bound());},observeIdle,
                        binding!=null&&transport=="USB"&&usbPort!=null?preparing:null,usbPort);
                    preparing.Tick();
                    if(!Bound())throw new OperationCanceledException(token);
                    token.ThrowIfCancellationRequested();
                    Tab5VoiceTiming.Log("focus",focusStarted);
                    if(_disposed)throw new OperationCanceledException(token);
                }
                long handleStarted=Environment.TickCount64;
                var result=await _session.HandleAsync(request,token,prepareTab5:_usesDraft?async ct=> {
                    var metadata=(_audio as Tab5VoiceAudio)?.PrefetchAsync(true)??Task.CompletedTask;
                    await _draft.PrepareSwitchAsync(ct,async ()=> {
                        await metadata;ct.ThrowIfCancellationRequested();
                        if(_audio is not Tab5VoiceAudio actual)return null;
                        return await Tab5VoicePreparation.RunAudioAsync(()=>{
                            actual.Prepare(true);return actual.ExistingInputId;
                        },ct);
                    });
                    if(_disposed)throw new OperationCanceledException(ct);
                }:null,waitForFinal:waitForFinal,preparedVoiceId:preparing?.VoiceId);
                if(_disposed)throw new OperationCanceledException(token);
                if(ownsPreparation)Tab5VoiceTiming.Log("audio-and-shortcut",handleStarted);
                // Restore the owned foreground before releasing a review reply:
                // automatic staging may arrive before the next 100ms UI tick.
                if(_usesDraft&&result.State is "review" or "cancelled")_draft.CompleteReview();
                outcome=result.State=="recording"?"recording":"not-recording";
                preparing?.Complete(result);
                completion.TrySetResult(result);
            }catch(OperationCanceledException){
                outcome="cancelled";
                if(preparing is not null){preparing.Cancel("已取消");completion.TrySetResult(preparing.Snapshot());}
                else completion.TrySetCanceled();
            }catch(Tab5VoiceRequestException ex){
                outcome="rejected";
                // A delayed request for an old voice session must not stop the current one.
                completion.TrySetResult(new("","","","error",ex.Message,""));
            }catch(Exception ex) when(IsAudioError(ex)||ex is ArgumentException or IOException or JsonException or TimeoutException or UnauthorizedAccessException){
                outcome="error";
                _session.Fail(ex is ArgumentException or InvalidOperationException?ex.Message:
                    ex is IOException or JsonException or TimeoutException or UnauthorizedAccessException?"语音音源确认失败，请检查电脑语音设置":"音频设备不可用，请检查电脑");
                // Session.Handle already stopped audio in its failed-start catch.
                // Yield the STA so the original cancel and invalidation paths remain live.
                if(preparing!=null){
                    await _draft.ObserveIdleAsync(token);
                    if(token.IsCancellationRequested&&!preparing.Finished)preparing.Cancel("已取消");
                }
                preparing?.Complete(_session.Snapshot());
                completion.TrySetResult(preparing?.Snapshot()??_session.Snapshot());
            }finally{
                bool finished=false,handedOff=false,closeFailed=false;
                try {
                    if(ownsPreparation) {
                        if(_usesDraft)_draft.EndStartup();
                        if(!_session.Active) {
                            try{_audio.Stop();}catch(Exception ex) when(IsAudioError(ex)){closeFailed=true;Tab5VoiceTiming.Log("voice-preparation-audio-close-failed",Environment.TickCount64);}
                            if(_native is null)_draft.CompleteReview();
                        }else handedOff=true;
                    }
                    finished=true;
                }finally{
                    // Hide and cleanup may pump UI messages. Do not admit the next take until done.
                    if(ownsPreparation)_preparing=false;
                    if(trace!=null){
                        // Handler cleanup only. Microphone settings recovery can finish asynchronously.
                        string end=!finished?"interrupted":handedOff?"handoff":closeFailed?"close-failed":"cleanup-returned";
                        try{Tab5LocalDiagnostics.Write($"VOICE_END outcome={outcome} handler={end}{trace.Stamp}");}
                        finally{trace.Dispose();}
                    }
                }
            }
        });
        return completion.Task;
    }
    private async Task PublishPreparingAsync(Tab5VoicePreparation pending,TaskCompletionSource<Tab5VoiceReply> completion){
        await Task.Delay(650);
        if(!_disposed&&ReferenceEquals(_preparation,pending)&&_preparing&&!pending.Finished){
            pending.Published();completion.TrySetResult(pending.Snapshot());
        }
    }
    private Form? _settingsWindow;
    internal Form? SettingsWindowForm=>_settingsWindow is {IsDisposed:false}?_settingsWindow:null;
    public void ShowSettings(IWin32Window owner)=>ShowNamedSettings(owner,"TAB5 · 语音设置");
    internal void ShowNamedSettings(IWin32Window owner,string title) {
        if(_session.Active){MessageBox.Show(owner,"请先结束当前语音输入。","TAB5 语音");return;}
        if(_settingsWindow is null||_settingsWindow.IsDisposed){_settingsWindow=CreateSettings();_settingsWindow.Text=title;UnsavedChanges.Track(_settingsWindow);}
        if(owner is Form parent){while(parent.Owner is {} ancestor)parent=ancestor;_settingsWindow.Owner=parent;}
        SettingsWindow.Present(_settingsWindow);
    }
    internal Form CreateSettings(bool preview=false,Form? embeddedOwner=null) => new Tab5VoiceSettingsForm(
        _settings,()=>Busy,Tab5VoiceSettings.Load,value=>{value.Save();_settings=value;},preview,embeddedOwner);
    public void Dispose(){
        if(_disposed)return;_disposed=true;_preparation?.Cancel("语音服务已关闭");_timer.Stop();_timer.Dispose();
        try{_session.Dispose();}finally{try{_draft.Shutdown();}finally{_dispatcher.Dispose();}}
    }
}
