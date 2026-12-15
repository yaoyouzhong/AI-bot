using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace AIBotBridge;

// For the verified IME shortcut on a paired USB take. Never fall through to
// a second start mechanism. An HID acknowledgement isn't a recording receipt.
internal sealed class Tab5DoubaoUsbCapture(Func<Func<bool>,bool> toggle,Func<bool> focused)
{
    private string? _device,_session;
    private int _pid;
    private bool _attempted,_dispatched,_ended,_stopSent,_stopped;
    private long _observedAt;
    private bool? _active;
    internal bool Stopped=>!_dispatched||_stopped||Observe()==false;
    internal bool Confirmed=>_stopSent&&Stopped;
    internal bool? Running=>_session!=null&&!_ended?Observe():false;
    internal static bool Supports(JsonElement voice){
        static bool Flag(JsonElement v,string key,bool value)=>v.TryGetProperty(key,out var f)&&
            f.ValueKind==(value?JsonValueKind.True:JsonValueKind.False);
        return Flag(voice,"enableVoiceShortcut",true)&&Flag(voice,"enableGlobalVoiceShortcut",true)&&
            Flag(voice,"hasShortcutConflict",false)&&voice.TryGetProperty("voiceShortcut",out var map)&&
            map.ValueKind==JsonValueKind.Object&&map.TryGetProperty("keyCode",out var code)&&code.ValueKind==JsonValueKind.Number&&
            code.TryGetInt32(out int key)&&key==32&&map.TryGetProperty("modifierFlags",out var flags)&&
            flags.ValueKind==JsonValueKind.Number&&flags.TryGetInt32(out int mod)&&mod==1025;
    }
    internal static bool Selected(JsonElement list,string target){
        string? selected=list.GetProperty("selectedMicrophoneId").GetString();
        var inputs=list.GetProperty("devices").EnumerateArray().ToArray();
        bool Default(JsonElement d)=>d.TryGetProperty("isDefault",out var flag)&&flag.ValueKind==JsonValueKind.True;
        bool auto=string.IsNullOrEmpty(selected)||selected=="ime_auto_detect_microphone_id";
        return inputs.Count(d=>(auto?Default(d):d.GetProperty("id").GetString()==selected))==1&&
            inputs.Any(d=>d.GetProperty("id").GetString()==target&&(auto?Default(d):selected==target));
    }
    static bool Unavailable(Exception e)=>e is InvalidOperationException or IOException or JsonException or
        UnauthorizedAccessException or OperationCanceledException or COMException or KeyNotFoundException or
        ArgumentException or System.ComponentModel.Win32Exception;
    static JsonElement Settings(string method)=>Tab5DoubaoMicrophone.CallAsync("settings."+method,null).GetAwaiter().GetResult();
    bool Configured()=>Supports(Settings("get").GetProperty("snapshot").GetProperty("voice"))&&
        _device!=null&&Selected(Settings("getMicrophoneList"),_device);
    // Observe the IME's own audio session, excluding the bridge level meter.
    // Never record or persist endpoint, process, session or transcript identifiers.
    string? Session()=>Task.Run(()=>{
        using var devices=new MMDeviceEnumerator();
        using var device=devices.GetDevice(_device!);
        if(device.State!=DeviceState.Active)throw new InvalidOperationException();
        var sessions=device.AudioSessionManager.Sessions;
        string? found=null;
        for(int i=0;i<sessions.Count;i++){
            using var s=sessions[i];
            if(s.State!=AudioSessionState.AudioSessionStateActive||s.GetProcessID!=_pid)continue;
            if(found!=null||string.IsNullOrEmpty(s.GetSessionInstanceIdentifier))throw new InvalidOperationException();
            found=s.GetSessionInstanceIdentifier;
        }
        return found;
    }).GetAwaiter().GetResult();
    bool? Observe(){
        if(_stopped)return false;
        if(Environment.TickCount64-_observedAt<200)return _active;
        _observedAt=Environment.TickCount64;
        try{
            var active=Session();
            if(active==null){_stopped=true;return _active=false;}
            return _active=_session==active?true:null;
        }catch(Exception ex) when(Unavailable(ex)){return _active=null;}
    }
    internal static void RequireIdle(){
        using var self=Process.GetCurrentProcess();
        var services=Process.GetProcessesByName("ImeService");
        try{
            var pid=services.Single(p=>p.SessionId==self.SessionId).Id;
            using var enumerator=new MMDeviceEnumerator();
            foreach(var device in enumerator.EnumerateAudioEndPoints(DataFlow.Capture,DeviceState.Active)){
                using(device){
                    var sessions=device.AudioSessionManager.Sessions;
                    for(int i=0;i<sessions.Count;i++){
                        using var s=sessions[i];
                        if(s.State==AudioSessionState.AudioSessionStateActive&&s.GetProcessID==pid)
                            throw new InvalidOperationException("豆包正在处理其他语音，请先结束后重试");
                    }
                }
            }
        }finally{foreach(var p in services)p.Dispose();}
    }
    internal void Prepare(string? physical){
        using var self=Process.GetCurrentProcess();
        var services=Process.GetProcessesByName("ImeService");
        try{_pid=services.Single(p=>p.SessionId==self.SessionId).Id;}
        finally{foreach(var p in services)p.Dispose();}
        var devices=Settings("getMicrophoneList").GetProperty("devices").EnumerateArray();
        _device=physical??devices.Single(d=>Tab5VoiceAudio.IsCableCapture(d.GetProperty("name").GetString()??"")).GetProperty("id").GetString();
        if(!Configured()||Session()!=null)throw new InvalidOperationException("请检查豆包语音快捷键和麦克风选择");
    }
    internal bool Start(Func<bool> valid,Action releaseObserver){
        if(_attempted)return false;
        _attempted=true;
        try{
            long now=Environment.TickCount64;
            bool sent=toggle(()=>{
                if(_dispatched||!Configured()||Session()!=null||!focused()||!valid())return false;
                releaseObserver();
                _dispatched=true;return true;
            });
            if(sent&&_dispatched){
                for(int i=0;i<5&&focused();i++){
                    if(Session() is {} active&&focused()){
                        _session=active;_active=true;_observedAt=Environment.TickCount64;
                        Tab5VoiceTiming.Log("usb-voice capture-confirmed",now);
                        return true;
                    }
                    Thread.Sleep(70);
                }
            }
            Tab5VoiceTiming.Log($"usb-voice capture-unconfirmed sent={sent}",now);
        }catch(Exception e) when(Unavailable(e)){Tab5VoiceTiming.Log("usb-voice capture-unavailable",Environment.TickCount64);}
        throw new InvalidOperationException("豆包未确认开始录音，请检查网络及输入法状态");
    }
    internal bool Stop(){
        if(_ended||_session==null||_stopped||!focused())return false;
        _ended=true;
        try{
            long now=Environment.TickCount64;
            // A late stop after automatic termination would start another take.
            _stopSent=toggle(()=>Configured()&&Session()==_session&&focused());
            _observedAt=0;
            Tab5VoiceTiming.Log($"usb-voice stop-confirmed={_stopSent}",now);
            return _stopSent;
        }catch(Exception e) when(Unavailable(e)){return false;}
    }
}
