using static AIBotBridge.Tab5ResidentCheck;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace AIBotBridge;

internal static class Tab5ResidentWindows
{
    [DllImport("kernel32.dll")] private static extern bool GetNamedPipeClientSessionId(SafePipeHandle pipe,out uint id);
    [DllImport("kernel32.dll",EntryPoint="GetNamedPipeClientComputerNameW",ExactSpelling=true,CharSet=CharSet.Unicode,SetLastError=true)]
    private static extern bool GetNamedPipeClientComputerName(SafePipeHandle pipe,StringBuilder name,uint length);
    [DllImport("kernel32.dll")] private static extern uint WTSGetActiveConsoleSessionId();
    [DllImport("user32.dll")] private static extern IntPtr OpenInputDesktop(uint flags,bool inherit,uint access);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern bool GetUserObjectInformation(IntPtr handle,int index,StringBuilder name,int size,out int needed);
    [DllImport("user32.dll")] private static extern bool CloseDesktop(IntPtr handle);

    // Diagnostic only: a failed query is not proof of locality. A contradictory
    // successful result remains a veto even on the kernel-restricted instance.
    internal static int MachineDiagnostic(SafePipeHandle pipe,int chars=256)
    {
        var name=new StringBuilder(chars);
        if(!GetNamedPipeClientComputerName(pipe,name,checked((uint)name.Capacity*sizeof(char)))){
            int error=Marshal.GetLastPInvokeError();
            return error>0?error:-1;
        }
        return string.Equals(name.ToString().TrimStart((char)92),Environment.MachineName,StringComparison.OrdinalIgnoreCase)?0:-2;
    }
    internal static void RequireInteractive(Tab5LocalPipe local)
    {
        var pipe=local.Stream;
        using var process=System.Diagnostics.Process.GetCurrentProcess();
        var name=new StringBuilder(256);
        if(!GetNamedPipeClientSessionId(pipe.SafePipeHandle,out var session)||session==0||
           session!=process.SessionId||session!=WTSGetActiveConsoleSessionId())throw Denied(Denial.local_session);
        local.RequirePeer(session);
        if(MachineDiagnostic(pipe.SafePipeHandle)==-2)throw Denied(Denial.local_machine);
        if(WindowsSessionLock.Read()!=false)throw Denied(Denial.local_lock);
        var desktop=OpenInputDesktop(0,false,1); // DESKTOP_READOBJECTS only
        if(desktop==IntPtr.Zero)throw Denied(Denial.local_desktop);
        try {name.Clear();if(!GetUserObjectInformation(desktop,2,name,512,out _)||
            !string.Equals(name.ToString(),"Default",StringComparison.OrdinalIgnoreCase))throw Denied(Denial.local_desktop);}
        finally {CloseDesktop(desktop);}
    }
    internal static int Run(string[] args)
    {
        if(args.Length!=3||!Tab5ResidentCheck.Supports(args[1])||args[2].Length!=12||!Tab5Protocol.ValidId(args[2]))return 2;
        try {
            var reply=Tab5OtaControl.CallAsync("check-"+args[1],args[2]).GetAwaiter().GetResult();
            Console.WriteLine(reply.GetRawText());
            return reply.GetProperty("ok").GetBoolean()?0:1;
        } catch(Exception ex) when(ex is IOException or TimeoutException or OperationCanceledException or UnauthorizedAccessException or JsonException or InvalidOperationException or KeyNotFoundException) {
            Console.Error.WriteLine("resident_unavailable");return 1;
        }
    }
}

internal sealed partial class Tab5Service
{
    internal Tab5ResidentCheck.State? ResidentState()
    {
        long generation=Interlocked.Read(ref _usbGeneration);
        var report=_usbUpdateReport;
        var pair=_store.Current;
        if(pair is null||!_usbHostBinding||!_usbHostClaimed||_usbAuthenticationRejected)
            throw Denied(Denial.host_unverified);
        if(report is null)throw Denied(Denial.stale_ack);
        if(report.Pair!=pair)throw Denied(Denial.device_mismatch);
        CheckAck(report.OwnerConfirmed,UsbUiAutomationActive,Environment.TickCount64-report.At,
                 UsbHostLeaseHasMargin(),report.Page);
        if(ScreenPreviewContext is not {} context)throw Denied(Denial.host_unverified);
        if(generation!=Interlocked.Read(ref _usbGeneration))throw Denied(Denial.target_changed);
        return new(context,Tab5HostBinding.Id(pair),generation,Interlocked.Read(ref _galleryRequests),report.Page,true,
            Volatile.Read(ref _voiceRequests)>0||!report.GalleryIdle||BleGalleryTransferActive||RemoteOtaPending||AutoBootPending||
            DisplayCommand!=null||ImageUploadActive,Volatile.Read(ref _rpcRequests)>0);
    }
}
