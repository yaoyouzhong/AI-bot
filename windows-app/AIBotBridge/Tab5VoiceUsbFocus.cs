using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace AIBotBridge;

// One short-lived offer, issued only while the physical USB voice start is preparing.
// Require the registered hotkey, a release from the CDC device's keyboard,
// and the same authenticated USB voiceId's acknowledgement.
internal sealed class Tab5VoiceUsbFocus : NativeWindow, IDisposable
{
    internal const int Key=0x87; // F24
    const int Id=0x5A24;
    readonly uint _parent;
    bool _raw,_hot;
    internal sealed class Proof(long issued) {
        internal string Nonce {get;}=Guid.NewGuid().ToString("N");
        bool announced,down,up,hotkey;
        volatile bool ack,invalid;
        // Delegation never turns a transport acknowledgement into keyboard proof.
        internal bool Pending;
        internal bool RemoteOnly {get;init;}
        internal long AnnouncedAt {get;private set;}
        internal bool Acknowledged=>ack&&!invalid;
        internal void Reject()=>invalid=true;
        internal bool AcceptVerified(string nonce,long now,bool rawDown){
            if(!RemoteOnly||!Live(now)||!announced||!ack||Pending||nonce!=Nonce||down||up||hotkey)return false;
            down=rawDown;hotkey=up=true;
            return true;
        }
        internal string? Advertise(long now){
            if(Pending||!Live(now)||ack)return null;
            if(!announced)AnnouncedAt=now;
            announced=true;
            return Nonce;
        }
        internal string Diagnostic=>$"announced={announced} rawDown={down} pairedUp={up} hotkey={hotkey} ack={ack} invalid={invalid}";
        internal bool Live(long now)=>!invalid&&now>=issued&&now-issued<1650;
        internal void Hotkey(){if(!announced||hotkey)invalid=true;hotkey=true;}
        internal void Edge(bool paired,bool released){
            // Windows may consume the make for WM_HOTKEY. In that case the
            // notification must already be present when the paired break arrives.
            if(!announced||!paired||up||(released ? !down&&!hotkey : down)){
                invalid=true;return;
            }
            if(released)up=true;else down=true;
        }
        internal void Ack(string nonce){
            if(!announced||ack||nonce!=Nonce){invalid=true;return;}
            ack=true;
        }
        internal bool Complete(long now)=>Live(now)&&announced&&up&&hotkey&&ack;
    }
    internal Proof Gate {get;private init;}=new(Environment.TickCount64);
    Tab5VoiceUsbFocus(uint parent)=>_parent=parent;
    internal static Tab5VoiceUsbFocus Remote(){
        return new Tab5VoiceUsbFocus(0){Gate=new(Environment.TickCount64){RemoteOnly=true,Pending=true}};
    }
    internal long? FirstEvent {get;private set;}
    internal bool RawDown {get;private set;}
    void MarkEvent(){
        long now=Environment.TickCount64;
        FirstEvent??=now-unchecked((uint)now-(uint)GetMessageTime());
    }
    [DllImport("user32")]static extern int GetMessageTime();

    internal static Tab5VoiceUsbFocus? Open(string port){
        Tab5VoiceUsbFocus? listener=null;
        try{
            if(!TryParent(port,out uint parent)||Held)return null;
            listener=new(parent);
            listener.CreateHandle(new CreateParams{Parent=new IntPtr(-3)});
            if(!(listener._hot=RegisterHotKey(listener.Handle,Id,0x4000,Key)))return null;
            // No other keyboard raw-input consumer in this bridge. Never replace one.
            uint count=0;
            if(GetRegisteredRawInputDevices(null,ref count,Size)!=0||count!=0)return null;
            if(!(listener._raw=RegisterRawInputDevices([new(1,6,0x100,listener.Handle)],1,Size)))return null;
            return listener;
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or System.Security.SecurityException){return null;}
        finally{if(listener is {_raw:false})listener.Dispose();}
    }
    internal static bool Held=>(GetAsyncKeyState(Key)&0x8000)!=0;
    protected override void WndProc(ref Message m){
        if(m.Msg==0x312&&m.WParam==Id&&((long)m.LParam>>16)==Key&&((long)m.LParam&15)==0)
            {MarkEvent();Gate.Hotkey();}
        else if(m.Msg==0xff){
            uint size=(uint)Marshal.SizeOf<Report>();
            if(GetRawInputData(m.LParam,0x10000003,out var r,ref size,(uint)(8+2*IntPtr.Size))==size&&
               r.Type==1&&r.VirtualKey==Key){
                uint length=512;
                var name=new System.Text.StringBuilder((int)length);
                bool ok=GetRawInputDeviceInfoW(r.Device,0x20000007,name,ref length) is >0 and <512&&
                    PairedKeyboard(name.ToString(),_parent);
                MarkEvent();RawDown|=(r.Flags&1)==0;Gate.Edge(ok,(r.Flags&1)!=0);
            }
        }
        base.WndProc(ref m);
    }
    public void Dispose(){
        if(_parent==0){Gate.Reject();return;}
        if(_raw)RegisterRawInputDevices([new(1,6,1,0)],1,Size);
        if(_hot)UnregisterHotKey(Handle,Id);
        _raw=_hot=false;
        if(Handle!=0)DestroyHandle();
    }
    static bool TryParent(string port,out uint parent){
        parent=0;
        const string cdc=@"USB\VID_303A&PID_4005&MI_00";
        using var root=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\"+cdc);
        if(root==null)return false;
        foreach(var key in root.GetSubKeyNames()){
            using var parameters=root.OpenSubKey(key+@"\Device Parameters");
            if(string.Equals(parameters?.GetValue("PortName") as string,port,StringComparison.OrdinalIgnoreCase)&&
               CM_Locate_DevNodeW(out uint node,cdc+"\\"+key,0)==0&&CM_Get_Parent(out parent,node,0)==0)return true;
        }
        return false;
    }
    static bool PairedKeyboard(string path,uint parent){
        if(!path.StartsWith(@"\\?\HID#VID_303A&PID_4005&MI_02",StringComparison.OrdinalIgnoreCase))return false;
        int end=path.LastIndexOf("#{",StringComparison.Ordinal);
        return end>4&&CM_Locate_DevNodeW(out uint node,path[4..end].Replace('#','\\'),0)==0&&
            CM_Get_Parent(out uint hid,node,0)==0&&CM_Get_Parent(out uint composite,hid,0)==0&&composite==parent;
    }
    [StructLayout(LayoutKind.Sequential)]struct Device(ushort page,ushort usage,uint flags,nint target){
        public ushort Page=page,Usage=usage;public uint Flags=flags;public nint Target=target;
    }
    [StructLayout(LayoutKind.Sequential)]struct Report {
        public uint Type,Size;public nint Device,Param;
        public ushort Scan,Flags,Reserved,VirtualKey;public uint Message,Extra;
    }
    static readonly uint Size=(uint)Marshal.SizeOf<Device>();
    [DllImport("user32")]static extern short GetAsyncKeyState(int key);
    [DllImport("user32")]static extern bool RegisterHotKey(nint hwnd,int id,uint flags,uint key);
    [DllImport("user32")]static extern bool UnregisterHotKey(nint hwnd,int id);
    [DllImport("user32")]static extern bool RegisterRawInputDevices(Device[] devices,uint count,uint size);
    [DllImport("user32")]static extern uint GetRegisteredRawInputDevices([Out]Device[]? devices,ref uint count,uint size);
    [DllImport("user32")]static extern uint GetRawInputData(nint handle,uint cmd,out Report data,ref uint size,uint headerSize);
    [DllImport("user32",CharSet=CharSet.Unicode)]static extern uint GetRawInputDeviceInfoW(nint handle,uint cmd,System.Text.StringBuilder data,ref uint length);
    [DllImport("cfgmgr32",CharSet=CharSet.Unicode)]static extern uint CM_Locate_DevNodeW(out uint node,string id,uint flags);
    [DllImport("cfgmgr32")]static extern uint CM_Get_Parent(out uint parent,uint node,uint flags);
}
