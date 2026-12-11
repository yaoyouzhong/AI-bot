namespace AIBotBridge;

// Deliberately separate from public smoke tests. The exact explicit command
// authorizes one real read-only quota collection (or explicit three normal polls) in the current Windows user
// environment, without starting the application or writing profile/device data.
internal static class AntigravityQuotaDiagnosticCommand
{
    internal static void Run(bool observeThreePolls)
    {
        if(!OperatingSystem.IsWindows()||AppPaths.IsPublicSelfTest){Write(AntigravityQuotaDiagnostic.Empty(AntigravityQuotaOutcome.GuardRejected));return;}
        else{
            using var cancellation=new CancellationTokenSource();
            ConsoleCancelEventHandler cancel=(_,args)=>{args.Cancel=true;cancellation.Cancel();};
            bool subscribed=false;
            try{
                // Normal desktop profile guard is read-only (path/handle checks),
                // never opens account contents or changes any profile file.
                try{AppProfileGuard.EnsureDesktopProfile();}
                catch(Exception){Write(AntigravityQuotaDiagnostic.Empty(AntigravityQuotaOutcome.GuardRejected));return;}
                // A WinExe with redirected stdout may not have an attached
                // console; absence of a Ctrl-C handler is not a collection error.
                try{Console.CancelKeyPress+=cancel;subscribed=true;}catch(IOException){}
                QuotaService.DiagnoseGoogleCollectorAsync(observeThreePolls,Write,cancellation.Token).GetAwaiter().GetResult();
            }catch(OperationCanceledException){Write(AntigravityQuotaDiagnostic.Empty(AntigravityQuotaOutcome.Cancelled));}
            catch(Exception){
                // Never print arbitrary exception text, stderr, CLI output,
                // executable paths, identity or credentials.
                Write(AntigravityQuotaDiagnostic.Empty(AntigravityQuotaOutcome.UnexpectedFailure));
            }finally{if(subscribed)Console.CancelKeyPress-=cancel;}
        }
    }
    private static void Write(AntigravityQuotaDiagnostic receipt){
        Console.WriteLine(AntigravityQuotaDiagnostic.Json(receipt));Console.Out.Flush();
        if(receipt.NormalizedStatus!="ok")Environment.ExitCode=2;
    }
}
