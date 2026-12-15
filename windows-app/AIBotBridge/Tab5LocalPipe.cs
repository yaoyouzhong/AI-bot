using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;
using static AIBotBridge.Tab5ResidentCheck;

namespace AIBotBridge;

// Only handles created here can authorize a resident request. No TCP, impersonation
// or fallback to a pipe that accepts remote clients.
internal sealed class Tab5LocalPipe : IDisposable
{
    private const uint Duplex=3, Overlapped=0x40000000, FirstInstance=0x80000;
    internal const uint RejectRemoteClients=0x8;
    private const uint QueryLimited=0x1000, Synchronize=0x100000, TokenQuery=8, WaitTimeout=258;

    [StructLayout(LayoutKind.Sequential)]
    private struct Attributes { internal uint Size; internal IntPtr Descriptor; internal int Inherit; }

    [DllImport("kernel32.dll",EntryPoint="CreateNamedPipeW",ExactSpelling=true,CharSet=CharSet.Unicode,SetLastError=true)]
    private static extern SafePipeHandle CreateNamedPipe(string name,uint mode,uint flags,uint instances,
        uint output,uint input,uint timeout,ref Attributes security);
    [DllImport("kernel32.dll",ExactSpelling=true)]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe,out uint pid);
    [DllImport("kernel32.dll",ExactSpelling=true)]
    private static extern SafeProcessHandle OpenProcess(uint access,bool inherit,uint pid);
    [DllImport("kernel32.dll",ExactSpelling=true)]
    private static extern uint WaitForSingleObject(SafeProcessHandle process,uint timeout);
    [DllImport("advapi32.dll",ExactSpelling=true)]
    private static extern bool OpenProcessToken(SafeProcessHandle process,uint access,out SafeAccessTokenHandle token);
    [DllImport("advapi32.dll",ExactSpelling=true)]
    private static extern bool GetTokenInformation(SafeAccessTokenHandle token,int kind,IntPtr buffer,int length,out int used);

    // TOKEN_ELEVATION is exactly one DWORD. Passing the shared 512-byte
    // scratch capacity for this class can fail with ERROR_BAD_LENGTH.
    [StructLayout(LayoutKind.Sequential)]
    private struct TokenElevation { internal uint TokenIsElevated; }
    [DllImport("advapi32.dll",EntryPoint="GetTokenInformation",ExactSpelling=true)]
    private static extern bool GetElevation(SafeAccessTokenHandle token,int kind,out TokenElevation elevation,uint length,out uint used);

    internal static int DecodeElevation(bool success,uint used,uint value)
    {
        if(!success||used!=sizeof(uint)||value>1)throw Denied(Denial.local_identity);
        return (int)value;
    }
    internal static int ReadElevation(SafeAccessTokenHandle token)
    {
        const int tokenElevation=20;
        bool ok=GetElevation(token,tokenElevation,out var result,sizeof(uint),out var used);
        return DecodeElevation(ok,used,result.TokenIsElevated);
    }

    internal NamedPipeServerStream Stream {get;}
    internal Tab5LocalPipe(string name)
    {
        if(string.IsNullOrEmpty(name)||name.Length>240||name.IndexOfAny(['\\','/',':','\0'])>=0)
            throw new ArgumentException("invalid_pipe");
        // CurrentUserOnly in .NET 8 uses the token owner for its allow rule.
        // Restrict the explicit ACE to the actual user, preserve the token owner
        // for the client's CurrentUserOnly validation, never inherit other ACEs.
        using var me=WindowsIdentity.GetCurrent(TokenAccessLevels.Query);
        var acl=new PipeSecurity();
        acl.SetAccessRuleProtection(true,false);
        acl.SetOwner(me.Owner??throw Denied(Denial.local_identity));
        acl.AddAccessRule(new PipeAccessRule(me.User??throw Denied(Denial.local_identity),
            PipeAccessRights.FullControl,AccessControlType.Allow));
        var pin=GCHandle.Alloc(acl.GetSecurityDescriptorBinaryForm(),GCHandleType.Pinned);
        try {
            var security=new Attributes{Size=(uint)Marshal.SizeOf<Attributes>(),Descriptor=pin.AddrOfPinnedObject()};
            var handle=CreateNamedPipe(@"\\.\pipe\"+name,Duplex|Overlapped|FirstInstance,
                RejectRemoteClients,1,0,0,0,ref security);
            try {
                if(handle.IsInvalid)throw new IOException("local_pipe_create_failed");
                Stream=new NamedPipeServerStream(PipeDirection.InOut,true,false,handle);
            } catch {handle.Dispose();throw;}
        } finally {pin.Free();}
    }
    public void Dispose()=>Stream.Dispose();

    // TokenStatistics.AuthenticationId is the second LUID. Check the complete
    // local logon, not just a matching account name or Terminal Services session.
    private static (SecurityIdentifier User,long Logon,int Session,int Elevated) Identity(SafeAccessTokenHandle token)
    {
        const int size=512;
        var buffer=Marshal.AllocHGlobal(size);
        try {
            void Query(int kind,int minimum) {
                if(!GetTokenInformation(token,kind,buffer,size,out var used)||used<minimum||used>size)
                    throw Denied(Denial.local_identity);
            }
            Query(1,IntPtr.Size); // TokenUser
            var user=new SecurityIdentifier(Marshal.ReadIntPtr(buffer));
            Query(10,16);long logon=Marshal.ReadInt64(buffer,8); // TokenStatistics
            Query(12,4);int session=Marshal.ReadInt32(buffer); // TokenSessionId
            int elevated=ReadElevation(token);
            return (user,logon,session,elevated);
        } finally {Marshal.FreeHGlobal(buffer);}
    }
    internal void RequirePeer(uint session)
    {
        var pipe=Stream.SafePipeHandle;
        if(!GetNamedPipeClientProcessId(pipe,out var pid)||pid==0)throw Denied(Denial.local_process);
        using var process=OpenProcess(QueryLimited|Synchronize,false,pid);
        if(process.IsInvalid||!OpenProcessToken(process,TokenQuery,out var token))throw Denied(Denial.local_process);
        using(token)
        using(var me=WindowsIdentity.GetCurrent(TokenAccessLevels.Query)){
            var peer=Identity(token);
            var own=Identity(me.AccessToken);
            if(session==0||peer.Session!=session||peer.Logon==0||peer.Elevated is not (0 or 1)||
               !peer.Equals(own))throw Denied(Denial.local_identity);
        }
        if(WaitForSingleObject(process,0)!=WaitTimeout||
           !GetNamedPipeClientProcessId(pipe,out var current)||current!=pid)throw Denied(Denial.local_process);
    }
}
