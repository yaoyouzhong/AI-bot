param([Parameter(Mandatory=$true)][string]$BridgeDll, [ValidateRange(1,1800)][int]$TimeoutSeconds = 900,
    [switch]$UserTrayChecks)
$ErrorActionPreference = 'Stop'
$BridgeDll = (Resolve-Path -LiteralPath $BridgeDll).Path
$dotnetExecutable = (Get-Command dotnet -ErrorAction Stop).Source
$testLog = Join-Path (Split-Path $BridgeDll) ('public-self-test-' + [Guid]::NewGuid().ToString('N') + '.log')
# Assign the desktop at process creation, before CLR/STA creates any windows.
# No SwitchDesktop call: the input desktop and resident bridge are untouched.
Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
public static class AIBotHiddenTestProcess {
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    struct StartupInfo {
        public int Size; public string Reserved, Desktop, Title;
        public uint X,Y,Width,Height,CharsX,CharsY,Fill,Flags;
        public ushort Show,ReservedSize; public IntPtr ReservedData,Input,Output,Error;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct ProcessInfo {public IntPtr Process,Thread;public uint ProcessId,ThreadId;}
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern IntPtr CreateDesktopW(string name,IntPtr device,IntPtr mode,uint flags,uint access,IntPtr security);
    [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool SetHandleInformation(IntPtr handle,uint mask,uint flags);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool CreateProcessW(string app,StringBuilder command,IntPtr processAttrs,IntPtr threadAttrs,
        bool inherit,uint flags,IntPtr environment,string directory,ref StartupInfo startup,out ProcessInfo process);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr handle,uint milliseconds);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool GetExitCodeProcess(IntPtr process,out uint code);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool TerminateProcess(IntPtr process,uint code);
    public static int Run(string dotnet,string dll,string log,uint timeoutMilliseconds,string test="public") {
        string options;
        switch(test) {
            case "public": case "bridge-admin": case "startup-read": case "esp-usb-recovery":
            case "serial-disconnect": case "tab5-automation": case "claude-native-send":
                options="--self-test-"+test; break;
            case "tab5-pin": case "unlock-setup": case "computer-control":
            case "wifi-unlock": case "tightvnc-component":
                options="--self-test-"+test+" evidence"; break;
            default: throw new ArgumentException("Unknown isolated self-test");
        }
        var phase=Stopwatch.StartNew();
        string name="AIBot-self-test-"+Guid.NewGuid().ToString("N");
        IntPtr desktop=CreateDesktopW(name,IntPtr.Zero,IntPtr.Zero,0,0x10000000,IntPtr.Zero);
        if(desktop==IntPtr.Zero)throw new Win32Exception(Marshal.GetLastWin32Error());
        Console.Error.WriteLine("PUBLIC_SELF_TEST_PHASE desktop-created elapsedMs="+phase.ElapsedMilliseconds);
        ProcessInfo process=new ProcessInfo();
        try {
            using(var output=new FileStream(log,FileMode.CreateNew,FileAccess.Write,FileShare.ReadWrite)) {
                IntPtr handle=output.SafeFileHandle.DangerousGetHandle();
                if(!SetHandleInformation(handle,1,1))throw new Win32Exception(Marshal.GetLastWin32Error());
                var startup=new StartupInfo {Size=Marshal.SizeOf(typeof(StartupInfo)),Desktop=name,
                    // The desktop is isolated and never switched to input. SW_HIDE
                    // suppresses the first native window and prevents real keyboard focus.
                    Flags=0x101,Show=1,Output=handle,Error=handle};
                var command=new StringBuilder("\""+dotnet+"\" \""+dll+"\" "+options);
                if(!CreateProcessW(dotnet,command,IntPtr.Zero,IntPtr.Zero,true,0x08000000,IntPtr.Zero,
                    Environment.CurrentDirectory,ref startup,out process))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                Console.Error.WriteLine("PUBLIC_SELF_TEST_PHASE process-started elapsedMs="+phase.ElapsedMilliseconds);
                phase.Restart();
                uint wait=WaitForSingleObject(process.Process,timeoutMilliseconds);
                if(wait==0x102) {
                    Console.Error.WriteLine("PUBLIC_SELF_TEST_TIMEOUT elapsedMs="+phase.ElapsedMilliseconds);
                    // Only our newly created isolated process handle. Never find
                    // or terminate another instance, and never treat timeout as success.
                    if(!TerminateProcess(process.Process,124))
                        throw new Win32Exception(Marshal.GetLastWin32Error());
                    if(WaitForSingleObject(process.Process,10000)!=0)
                        throw new TimeoutException("Timed-out isolated self-test process did not exit");
                    return 124;
                }
                if(wait!=0) throw new Win32Exception(Marshal.GetLastWin32Error());
                uint code;
                if(!GetExitCodeProcess(process.Process,out code))throw new Win32Exception(Marshal.GetLastWin32Error());
                Console.Error.WriteLine("PUBLIC_SELF_TEST_PHASE process-exited elapsedMs="+phase.ElapsedMilliseconds+" exitCode="+code);
                return unchecked((int)code);
            }
        } finally {
            phase.Restart();
            bool threadClosed=process.Thread==IntPtr.Zero || CloseHandle(process.Thread);
            bool processClosed=process.Process==IntPtr.Zero || CloseHandle(process.Process);
            bool desktopClosed=CloseDesktop(desktop);
            Console.Error.WriteLine("PUBLIC_SELF_TEST_PHASE teardown elapsedMs="+phase.ElapsedMilliseconds+
                " threadClosed="+threadClosed+" processClosed="+processClosed+" desktopClosed="+desktopClosed);
            if(!threadClosed || !processClosed || !desktopClosed)
                throw new InvalidOperationException("Isolated public self-test cleanup failed");
        }
    }
}
'@
if ($UserTrayChecks) {
    $root=Join-Path ([IO.Path]::GetTempPath()) ('aibot-tray-'+[guid]::NewGuid().ToString('N'))
    $previous=[Environment]::CurrentDirectory
    $temp0=$env:TEMP
    $tmp0=$env:TMP
    try {
        foreach ($test in 'bridge-admin','startup-read','tab5-pin','unlock-setup','claude-native-send',
            'serial-disconnect','esp-usb-recovery','tab5-automation','computer-control','wifi-unlock','tightvnc-component') {
            $dir=New-Item -ItemType Directory -Path (Join-Path $root $test) -Force
            [Environment]::CurrentDirectory=$dir.FullName
            $env:TEMP=$env:TMP=$dir.FullName
            $log=Join-Path $dir.FullName 'result.log'
            $code=[AIBotHiddenTestProcess]::Run($dotnetExecutable,$BridgeDll,$log,[uint32]($TimeoutSeconds * 1000),$test)
            $lines=Get-Content -LiteralPath $log -Encoding UTF8
            $lines|Write-Output
            if($code -ne 0 -or !($lines -match '^[A-Z_0-9]+_OK\b')){throw "Failed $test exit=$code log=$log"}
        }
        Write-Output "USER_TRAY_CHECKS_OK synthetic only logs=$root"
    }finally{
        [Environment]::CurrentDirectory=$previous
        $env:TEMP=$temp0
        $env:TMP=$tmp0
    }
    return
}
$testExitCode = $null
try {
    $testExitCode = [AIBotHiddenTestProcess]::Run($dotnetExecutable, $BridgeDll, $testLog, [uint32]($TimeoutSeconds * 1000))
} finally {
    if (Test-Path -LiteralPath $testLog) { Get-Content -LiteralPath $testLog -Encoding UTF8 | Write-Output }
}
if ($testExitCode -ne 0) { throw "Public self-test failed: exit=$testExitCode log=$testLog" }
$testLines = @(Get-Content -LiteralPath $testLog -Encoding UTF8)
if (@($testLines | Where-Object { $_ -like 'PUBLIC_SELF_TEST_OK *' }).Count -ne 1 -or
    @($testLines | Where-Object { $_ -like 'PUBLIC_SELF_TEST_FAILED:*' }).Count -ne 0) {
    throw "Public self-test missing/ambiguous suite result: log=$testLog"
}
# This is the only complete process/teardown success marker.
Write-Output 'PUBLIC_SELF_TEST_DESKTOP_OK separate invisible desktop; input desktop unchanged'
