using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace AIBotBridge;

internal sealed record Tab5AudioDevice(string Id,string Name,bool IsDefault=false) { public override string ToString()=>Name; }
internal sealed record Tab5VoiceAvailability(bool CableReady,bool DjiAvailable,string Message,bool SelectedMissing=false,string UiKey="",string? DeviceName=null) {
    internal bool Ready=>!SelectedMissing&&(CableReady||DjiAvailable);
    internal string DisplayMessage=>UiKey.Length==0?Message:UiText.Format(UiKey,DeviceName);
}
internal sealed class Tab5VoiceAudio(Func<string> djiId) : ITab5VoiceAudio
{
    private readonly Tab5AudioEndpointCache _endpoints=new();
    private readonly object _lifecycle=new();
    internal Task PrefetchAsync(bool forceTab5) {
        string selected=djiId();
        return Task.Run(()=> {
            long started=Environment.TickCount64;
            // Physical input needs no render endpoint. Capture and render
            // metadata are prepared while the owned editor acquires focus.
            try {
                var inputs=_endpoints.Get(DataFlow.Capture);
                if(forceTab5||selected==Tab5Selection||SelectInput(inputs,selected) is null)_endpoints.Get(DataFlow.Render);
            }catch(Exception ex) when(ex is System.Runtime.InteropServices.COMException or InvalidOperationException or NAudio.MmException){_endpoints.Invalidate();}
            finally{Tab5VoiceTiming.Log("audio-metadata-prefetch",started);}
        });
    }
    internal const string Tab5Selection="@tab5";
    internal const string SystemSelection="@system-default";
    internal bool LeasePhysicalInput=>_source=="dji"&&djiId().Length>0&&!IsDji(SourceName);
    private WasapiCapture? _capture;
    private WasapiOut? _output;
    private BufferedWaveProvider? _buffer;
    private MMDevice? _inputDevice,_outputDevice;
    private long _lastData;
    private volatile bool _captureFailed;
    private volatile bool _outputFailed;
    private string _source="";
    private string? _inputId;
    private volatile bool _prepared;
    private bool _meterStarted;
    internal string? ExistingInputId=>_source=="dji"?_inputId:null;
    public bool CanSwitchToTab5=>_source!="dji";
    public string SourceName {get;private set;}="";
    private bool _hasInputData;
    private string _cableOutputId="";
    private int _inputLevel;
    private long _levelAt;
    private readonly Tab5CaptureActivity _activity=new();
    private int _tab5Samples;
    private int _peakBufferedMs;
    private bool _focusPaused;
    private static int BufferedMs(BufferedWaveProvider buffer)=>(int)(1000L*buffer.BufferedBytes/buffer.WaveFormat.AverageBytesPerSecond);
    // Admit one <=200ms TAB5 block only below the 200ms low watermark.
    // Delayed network bursts stay upstream instead of filling two seconds here.
    internal static bool HasPlaybackRoom(BufferedWaveProvider buffer)=>
        buffer.BufferedBytes<=buffer.WaveFormat.AverageBytesPerSecond/5&&buffer.BufferLength-buffer.BufferedBytes>=6400;
    public bool CanAcceptAudio {
        get {
            if(_focusPaused)return false;
            if(_outputFailed||_source!="tab5"||_buffer is null||_output?.PlaybackState!=PlaybackState.Playing)
                throw new InvalidOperationException("TAB5 音频播放未就绪");
            return HasPlaybackRoom(_buffer);
        }
    }
    public void PauseForFocus(bool paused) {
        if(_focusPaused==paused)return;
        AudioOperation(()=>{
            if(_output is not null) {
                if(paused)_output.Pause();
                else _output.Play();
            }
            _focusPaused=paused;
        });
    }
    public string PlaybackDiagnostic=>$"playbackBufferedMs={(_buffer is null?0:BufferedMs(_buffer))}; playbackPeakMs={_peakBufferedMs}; output={_output?.PlaybackState.ToString()??"closed"}";
    public bool? CapturedSound=>_activity.Sound;
    public int InputLevel => Environment.TickCount64-Interlocked.Read(ref _levelAt)>600?0:Volatile.Read(ref _inputLevel);
    private void Meter(byte[] bytes,int count,WaveFormat format,bool readyCueWindow=false) {
        bool floating=format.Encoding==WaveFormatEncoding.IeeeFloat || format is WaveFormatExtensible extended&&extended.SubFormat==new Guid("00000003-0000-0010-8000-00aa00389b71");
        int level=Tab5AudioMeter.Measure(bytes.AsSpan(0,count),format.BitsPerSample,floating,out bool valid);
        Volatile.Write(ref _inputLevel,level);
        // Latch every received block, including speech between UI timer ticks
        // and the final tail. Use the existing very low silence threshold;
        // uncertain/noisy input keeps the normal recognition grace period.
        bool cue=readyCueWindow&&valid&&level>=8&&Tab5ReadyCue.IsTone(bytes.AsSpan(0,count));
        _activity.Observe(cue?0:level,valid);
        Interlocked.Exchange(ref _levelAt,Environment.TickCount64);
    }
    internal static bool IsDji(string name)=>name.Contains("DJI",StringComparison.OrdinalIgnoreCase)||name.Contains("Wireless Mic Rx",StringComparison.OrdinalIgnoreCase);
    internal static Tab5AudioDevice[] Devices(DataFlow flow) {
        using var enumerator=new MMDeviceEnumerator();
        string defaultId="";
        try {using var device=enumerator.GetDefaultAudioEndpoint(flow,Role.Multimedia);defaultId=device.ID;}
        catch(System.Runtime.InteropServices.COMException) { }
        return enumerator.EnumerateAudioEndPoints(flow,DeviceState.Active).Select(d=>{using(d)return new Tab5AudioDevice(d.ID,d.FriendlyName,d.ID==defaultId);}).ToArray();
    }
    internal static bool IsCable(string name)=>name.StartsWith("CABLE Input",StringComparison.OrdinalIgnoreCase)&&name.Contains("VB-Audio",StringComparison.OrdinalIgnoreCase);
    internal static bool IsCableCapture(string name)=>name.StartsWith("CABLE Output",StringComparison.OrdinalIgnoreCase)&&name.Contains("VB-Audio",StringComparison.OrdinalIgnoreCase);
    internal static Tab5AudioDevice? SelectInput(Tab5AudioDevice[] inputs,string selectedId) {
        var physical=inputs.Where(d=>!IsCableCapture(d.Name));
        if(selectedId==SystemSelection)return physical.FirstOrDefault(d=>d.IsDefault);
        if(selectedId.Length>0)return physical.FirstOrDefault(d=>d.Id==selectedId);
        var dji=physical.Where(d=>IsDji(d.Name)).ToArray();
        return dji.Length==1?dji[0]:null;
    }
    internal static Tab5VoiceAvailability Inspect(Tab5AudioDevice[] inputs,Tab5AudioDevice[] outputs,string selectedId) {
        bool render=outputs.Any(d=>IsCable(d.Name));
        bool capture=inputs.Any(d=>IsCableCapture(d.Name));
        var selected=SelectInput(inputs,selectedId);
        bool ambiguous=selectedId.Length==0&&inputs.Count(d=>!IsCableCapture(d.Name)&&IsDji(d.Name))>1;
        bool missing=ambiguous||selectedId.Length>0&&selectedId!=Tab5Selection&&selected is null;
        bool available=selected is not null&&selectedId!=Tab5Selection;
        string message=ambiguous?"已连接多个 DJI 麦克风，请明确选择一个。":
            missing?(selectedId==SystemSelection?"Windows 系统默认麦克风不可用，请连接设备或重新选择。":"所选麦克风当前不可用，请连接原设备或重新选择；未改用其他麦克风。"):
            available?(IsDji(selected!.Name)?"与电脑豆包共用：":"本次录音使用：")+selected!.Name:
            render&&capture?"使用 TAB5 内置麦克风，用完恢复电脑原音源。":"TAB5 内置麦克风的音频通路未就绪。";
        string uiKey=ambiguous?"voice.route_ambiguous":missing?(selectedId==SystemSelection?"voice.route_system_win":"voice.route_missing_win"):
            available?(IsDji(selected!.Name)?"voice.shared_doubao":"voice.capture_device"):render&&capture?"voice.tab5_route_ready":"voice.tab5_route_missing";
        return new(render&&capture,available,message,missing,uiKey,selected?.Name);
    }
    public string Start(bool forceTab5) {
        lock(_lifecycle){
            if(_prepared){
                if(_source=="dji"&&!_meterStarted)throw new InvalidOperationException("语音准备未完成");
                _prepared=false;return _source;
            }
        }
        return AudioOperation(()=>StartCore(forceTab5));
    }
    public void ValidateTab5() {
        var availability=Inspect(Devices(DataFlow.Capture),Devices(DataFlow.Render),djiId());
        if(!availability.CableReady)throw new InvalidOperationException("TAB5 内置麦克风的音频通路未就绪，请检查 VB-CABLE");
    }
    internal string Prepare(bool forceTab5)=>AudioOperation(()=>{
        string source=StartCore(forceTab5,prepareOnly:true);_prepared=true;return source;
    });
    // NAudio's IMMDevice cannot be marshalled from the background MTA to the
    // voice UI's STA on every driver. Keep capture/render calls, including
    // shutdown, in the MTA. Polling the UI only reads managed capture state.
    private T AudioOperation<T>(Func<T> operation) {
        T Run(){lock(_lifecycle)try{return operation();}
            catch(InvalidCastException ex) when(ex.HResult==unchecked((int)0x80004002)) {
                throw new InvalidOperationException("Windows 音频设备接口不可用，请检查麦克风连接",ex);
            }}
        return Thread.CurrentThread.GetApartmentState()==ApartmentState.MTA?Run():Task.Run(Run).GetAwaiter().GetResult();
    }
    private void AudioOperation(Action operation)=>AudioOperation(()=>{operation();return true;});
    internal void StartPreparedMeter(Func<bool> allowed) {
        AudioOperation(()=>{
            if(!_prepared)throw new InvalidOperationException("语音准备已失效");
            if(_capture is null)return; // TAB5 supplies PCM only after the recording reply.
            if(_meterStarted||!allowed())throw new OperationCanceledException();
            _meterStarted=true;
            _lastData=Environment.TickCount64;
            _capture.StartRecording();
        });
    }
    private string StartCore(bool forceTab5,bool prepareOnly=false) {
        StopCore();
        _activity.Reset();
        _tab5Samples=0;
        _peakBufferedMs=0;
        long phaseStarted=Environment.TickCount64;
        var inputs=_endpoints.Get(DataFlow.Capture);var selectedId=djiId();
        Tab5VoiceTiming.Log("audio-enumerate-input",phaseStarted);
        var availability=Inspect(inputs,[],selectedId);
        _cableOutputId="";
        var selected=SelectInput(inputs,selectedId);
        forceTab5|=selectedId==Tab5Selection;
        if(!forceTab5&&availability.SelectedMissing)throw new InvalidOperationException(availability.Message);
        if(!forceTab5&&selected is not null) {
            try {
                phaseStarted=Environment.TickCount64;
                using var enumerator=new MMDeviceEnumerator();
                _inputDevice=enumerator.GetDevice(selected.Id);
                if(_inputDevice.State!=DeviceState.Active){_endpoints.Invalidate();throw new InvalidOperationException("所选麦克风当前不可用");}
                _capture=new WasapiCapture(_inputDevice);
                // Shared-mode capture meters the selected endpoint. The IME hears the same
                // physical endpoint directly; do not replay it into VB-CABLE.
                _captureFailed=_outputFailed=false;_lastData=Environment.TickCount64;
                var inputFormat=_capture.WaveFormat;
                _capture.DataAvailable+=(_,e)=> {
                    if(_prepared||e.BytesRecorded<=0)return; // discard until the session consumes this preparation
                    Meter(e.Buffer,e.BytesRecorded,inputFormat);
                    Interlocked.Exchange(ref _lastData,Environment.TickCount64);Volatile.Write(ref _hasInputData,true);
                };
                _capture.RecordingStopped+=(_,_)=>_captureFailed=true;
                if(!prepareOnly)_capture.StartRecording();
                _source="dji";_inputId=selected.Id;SourceName=selected.Name;
                Tab5VoiceTiming.Log(prepareOnly?"audio-prepare-physical":"audio-start-physical",phaseStarted);return _source;
            } catch(Exception ex) when(ex is System.Runtime.InteropServices.COMException or InvalidOperationException or NAudio.MmException) {
                _endpoints.Invalidate();
                StopCore();if(selectedId.Length>0)throw new InvalidOperationException("所选麦克风无法打开，请检查连接和占用状态",ex);
            }
        }
        // A physical input goes straight to the IME and needs no playback
        // endpoint. Enumerate render devices only for an actual TAB5 path,
        // including automatic fallback after a physical open failure.
        phaseStarted=Environment.TickCount64;
        var outputs=_endpoints.Get(DataFlow.Render);
        Tab5VoiceTiming.Log("audio-enumerate-output",phaseStarted);
        availability=Inspect(inputs,outputs,selectedId);
        _cableOutputId=outputs.FirstOrDefault(d=>IsCable(d.Name))?.Id??"";
        if(!availability.CableReady)throw new InvalidOperationException(availability.Message);
        using(var enumerator=new MMDeviceEnumerator())
        using(var capture=enumerator.GetDevice(inputs.First(d=>IsCableCapture(d.Name)).Id))
            if(capture.State!=DeviceState.Active){_endpoints.Invalidate();throw new InvalidOperationException("虚拟麦克风已断开");}
        OpenTab5Output();return _source;
    }
    private void OpenOutput(WaveFormat format) {
        if(_cableOutputId.Length==0)throw new InvalidOperationException("虚拟麦克风未连接");
        using var enumerator=new MMDeviceEnumerator();_outputDevice=enumerator.GetDevice(_cableOutputId);
        if(_outputDevice.State!=DeviceState.Active){_endpoints.Invalidate();throw new InvalidOperationException("虚拟麦克风已断开");}
        _buffer=new BufferedWaveProvider(format){BufferDuration=TimeSpan.FromSeconds(2),DiscardOnBufferOverflow=false};
        _outputFailed=false;
        _output=new WasapiOut(_outputDevice,AudioClientShareMode.Shared,true,80);
        _output.PlaybackStopped+=(_,e)=>{if(e.Exception is not null)_outputFailed=true;};
        _output.Init(_buffer);_output.Play();
    }
    public bool DjiHealthy {
        get {
            if(_outputFailed)throw new InvalidOperationException("虚拟麦克风已断开");
            // RecordingStopped or a missing PCM callback detects a lost input
            // without querying a live COM endpoint from the UI timer.
            return _source=="dji"&&!_captureFailed&&Environment.TickCount64-Interlocked.Read(ref _lastData)<2000;
        }
    }
    public bool InputReady {
        get {
            if(_source=="dji")return DjiHealthy&&Volatile.Read(ref _hasInputData);
            return !_outputFailed&&_output?.PlaybackState==PlaybackState.Playing&&_source=="tab5";
        }
    }
    public void UseTab5()=>AudioOperation(()=>{if(_source!="tab5"){StopCore();OpenTab5Output();}});
    private void OpenTab5Output(){OpenOutput(new WaveFormat(16000,16,1));_source="tab5";SourceName="TAB5 内置麦克风";}
    public void Feed(byte[] pcm){
        if(_outputFailed||_source!="tab5"||_buffer is null)throw new InvalidOperationException("TAB5 音频未就绪");
        if(pcm.Length>_buffer.BufferLength-_buffer.BufferedBytes)throw new InvalidOperationException("电脑音频缓冲已满，本段未完整送达");
        Meter(pcm,pcm.Length,_buffer.WaveFormat,_tab5Samples<16000);_tab5Samples+=pcm.Length/2;
        _buffer.AddSamples(pcm,0,pcm.Length);_peakBufferedMs=Math.Max(_peakBufferedMs,BufferedMs(_buffer));
    }
    public void Drain()=>AudioOperation(()=>{var capture=_capture;_capture=null;try{capture?.StopRecording();}finally{capture?.Dispose();}});
    public bool Drained {
        get {
            if(_outputFailed)throw new InvalidOperationException("虚拟麦克风已断开");
            return _buffer is null||_buffer.BufferedBytes==0;
        }
    }
    public void Stop()=>AudioOperation(StopCore);
    private void StopCore() {
        // Detach first so a failure disposing one endpoint cannot strand the other
        // endpoint or make the next start reuse half-disposed capture state.
        var capture=_capture;var output=_output;var inputDevice=_inputDevice;var outputDevice=_outputDevice;
        _capture=null;_output=null;_buffer=null;_inputDevice=null;_outputDevice=null;_inputId=null;_source=SourceName="";
        _hasInputData=false;_prepared=false;_meterStarted=false;_focusPaused=false;
        Volatile.Write(ref _inputLevel,0);Interlocked.Exchange(ref _levelAt,0);
        try {try{capture?.StopRecording();}finally{capture?.Dispose();}}
        finally {
            try {try{output?.Stop();}finally{output?.Dispose();}}
            finally {try{inputDevice?.Dispose();}finally{outputDevice?.Dispose();}}
        }
    }
    public void Dispose(){try{Stop();}finally{_endpoints.Dispose();}}
}
