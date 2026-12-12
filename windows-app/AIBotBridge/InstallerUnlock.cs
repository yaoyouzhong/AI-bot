using System.Diagnostics;
using System.Runtime.InteropServices;

namespace AIBotBridge;

// First installation only. These codes describe the original user's session,
// never grant access, and are not the elevated helper's return codes.
internal static class InstallerUnlock
{
    internal const int NoConsole=4101, OtherSession=4102, SessionUnknown=4110,
        SessionChanged=4111, Locked=4112, LockUnknown=4113, MethodFailed=4120,
        WifiFailed=4121, UnexpectedFailure=4122;

    [DllImport("kernel32.dll")]
    private static extern uint WTSGetActiveConsoleSessionId();

    internal static int Run() => Run(
        () => { using var process=Process.GetCurrentProcess(); return process.SessionId; },
        WTSGetActiveConsoleSessionId, WindowsSessionLock.Read, () => Thread.Sleep(250),
        () => new ComputerUnlockSetup().EnsureAsync(_=>{},CancellationToken.None).GetAwaiter().GetResult());

    internal static int Run(Func<int> session, Func<uint> console, Func<bool?> locked,
        Action settle, Func<UnlockSetupStatus> configure)
    {
        try {
            int current=session();
            if(current<=0)return SessionUnknown;
            uint active=console();
            if(active!=(uint)current) {
                // Windows can report no console during a session transition.
                settle();
                uint confirmed=console();
                if(confirmed==(uint)current)active=confirmed;
                else if(confirmed!=active)return SessionChanged;
                else return active==uint.MaxValue ? NoConsole : OtherSession;
            }
            bool? isLocked=locked();
            if(!isLocked.HasValue)return LockUnknown;
            if(isLocked.Value)return Locked;
            if(console()!=active)return SessionChanged;
            // All original helper and Wi-Fi checks still run. Never reinterpret
            // a failure as a skip, even if the session subsequently changes.
            var result=configure();
            return result.Ready ? 0 : !result.MethodReady ? MethodFailed : WifiFailed;
        }
        catch(Exception) { return UnexpectedFailure; }
    }
}
