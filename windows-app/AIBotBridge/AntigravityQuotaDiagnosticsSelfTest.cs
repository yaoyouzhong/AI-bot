using System.Text;
using System.Text.Json;
using AIBotBridge.MigratedDomestic;

namespace AIBotBridge;

internal static class AntigravityQuotaDiagnosticsSelfTest
{
    private static void Check(bool value,string message){if(!value)throw new InvalidOperationException(message);}
    internal static async Task RunAsync()
    {
        if(!AppPaths.IsPublicSelfTest)throw new InvalidOperationException("Diagnostic fixture requires synthetic profile.");
        var budget=AntigravityQuotaPhaseBudgets.Production;
        Check(budget.Version==TimeSpan.FromSeconds(5)&&budget.Login==TimeSpan.FromSeconds(10)&&budget.Usage==TimeSpan.FromSeconds(30),"Production stage budgets changed");
        var shortBudget=new AntigravityQuotaPhaseBudgets(TimeSpan.FromMilliseconds(40),TimeSpan.FromMilliseconds(40),TimeSpan.FromMilliseconds(40));
        var reasonable=new AntigravityQuotaPhaseBudgets(TimeSpan.FromSeconds(2),TimeSpan.FromSeconds(2),TimeSpan.FromSeconds(2));
        const string secret="PRIVATE_SYNTHETIC_STDOUT_AND_ERROR";
        var expected=new[]{"--version","login --status","usage --json"};
        var commands=new List<string>();
        string? blockedPhase=null;
        string mode="ok",version="1.5.28";int loginCode=0;
        TaskCompletionSource? entered=null;
        async Task<AntigravityQuota.CliResult?> Runner(string[] args,CancellationToken ct){
            string command=string.Join(' ',args);lock(commands)commands.Add(command);
            if(command==blockedPhase){entered?.TrySetResult();await Task.Delay(Timeout.Infinite,ct);throw new InvalidOperationException();}
            if(command=="--version")return new(mode=="version_exit"?8:0,version);
            if(command=="login --status")return new(loginCode,secret); // must never be retained
            switch(mode){
                case "usage_exit":return new(9,secret);
                case "usage_io":throw new IOException(secret);
                case "usage_denied":throw new UnauthorizedAccessException(secret);
                case "usage_unavailable":return new(0,"{\"status\":\"FAILED\",\"response\":\""+secret+"\"}");
                case "usage_invalid":return new(0,secret);
                case "usage_cap":
                    using(var stream=new MemoryStream(Encoding.UTF8.GetBytes(new string('x',262145))))
                    using(var reader=new StreamReader(stream))return new(0,await AntigravityQuota.ReadBoundedAsync(reader,ct));
                default:return new(0,AntigravityQuotaSelfTest.Sample);
            }
        }
        bool CommandOrder(params string[] order){lock(commands)return commands.SequenceEqual(order);}
        void Clear(){lock(commands)commands.Clear();}
        void Safe(AntigravityQuotaDiagnostic receipt){
            Check(receipt.Phases.Count<=5&&receipt.Phases.All(p=>p.ElapsedMs>=0),"Unbounded or invalid phase records");
            var json=AntigravityQuotaDiagnostic.Json(receipt);
            Check(!json.Contains(secret)&&!json.Contains("private text")&&!json.Contains("untrusted name"),"Raw source/exception leaked");
            using var parsed=JsonDocument.Parse(json);
            Check(parsed.RootElement.EnumerateObject().Select(p=>p.Name).ToHashSet().SetEquals(["outcome","normalizedStatus","phases","snapshotState","knownWindowCount"]),"Diagnostic includes unexpected fields");
            foreach(var p in parsed.RootElement.GetProperty("phases").EnumerateArray())
                Check(p.EnumerateObject().Select(v=>v.Name).ToHashSet().SetEquals(["phase","outcome","elapsedMs","exitCode"]),"Phase includes unexpected fields");
        }
        // All synthetic work goes through the same selected lease and actual
        // RefreshAsync staged collector, not a parallel mock collector.
        var collector=AntigravityQuota.ForSyntheticTest(Runner,reasonable);
        var service=QuotaService.InMemoryGoogleCollector(collector);
        async Task<AntigravityQuotaDiagnostic> Refresh(){var result=await service.RefreshGoogleAsync(CancellationToken.None,force:true);Safe(result);return result;}
        try{
            var success=await Refresh();Check(success.Outcome==AntigravityQuotaOutcome.Success&&success.NormalizedStatus=="ok"&&success.SnapshotState==AntigravityQuotaSnapshotState.Fresh&&success.KnownWindowCount==4&&CommandOrder(expected)&&
                success.Phases.Select(p=>p.Phase).SequenceEqual([AntigravityQuotaPhase.ResolveExecutable,AntigravityQuotaPhase.Version,AntigravityQuotaPhase.LoginStatus,AntigravityQuotaPhase.Usage,AntigravityQuotaPhase.Normalize])&&
                success.Phases.Where(p=>p.Phase is AntigravityQuotaPhase.Version or AntigravityQuotaPhase.LoginStatus or AntigravityQuotaPhase.Usage).All(p=>p.ExitCode==0),"Success receipt missing real stages");
            Clear();var notDue=await service.RefreshGoogleAsync(CancellationToken.None,force:false);
            Check(AntigravityQuota.NormalPollIntervalMs==300000&&notDue.Outcome==AntigravityQuotaOutcome.NotDue&&CommandOrder(),"Normal cadence allowed an immediate repeat");
            var good=collector.Snapshot!;
            Check(collector.ConfigurationStatus==ProviderConfigurationStatus.Configured&&good.Groups[0].Windows[1].RemainingPercent==0,"Normalized success/zero changed");
            foreach(var (m,outcome,exit,status) in new (string,AntigravityQuotaOutcome,int?,string)[]{
                ("usage_exit",AntigravityQuotaOutcome.NonzeroExit,9,"unavailable"),("usage_io",AntigravityQuotaOutcome.OutputReadFailed,null,"unavailable"),
                ("usage_denied",AntigravityQuotaOutcome.AccessDenied,null,"unavailable"),("usage_cap",AntigravityQuotaOutcome.OutputTooLarge,null,"unavailable"),
                ("usage_unavailable",AntigravityQuotaOutcome.ProviderUnavailable,null,"unavailable"),("usage_invalid",AntigravityQuotaOutcome.UnsupportedFormat,null,"unsupported_format")}){
                Clear();mode=m;var failure=await Refresh();
                Check(failure.Outcome==outcome&&failure.NormalizedStatus==status&&failure.SnapshotState==AntigravityQuotaSnapshotState.Stale&&failure.KnownWindowCount==success.KnownWindowCount&&failure.Failure?.ExitCode==exit&&CommandOrder(expected),"Usage failure misclassified "+m);
                Check(collector.ConfigurationStatus==ProviderConfigurationStatus.ConfiguredUnavailable&&collector.Snapshot is {Stale:true} old&&old.UpdatedAt==good.UpdatedAt&&old.Groups.SequenceEqual(good.Groups),"Failure discarded configuration/cache "+m);
            }
            mode="version_exit";Clear();var versionExit=await Refresh();
            Check(versionExit.Outcome==AntigravityQuotaOutcome.NonzeroExit&&versionExit.Failure?.ExitCode==8&&CommandOrder("--version"),"Version nonzero proceeded to login");
            mode="ok";loginCode=1;Clear();var logout=await Refresh();
            Check(logout.Outcome==AntigravityQuotaOutcome.LoginRequired&&logout.Failure?.ExitCode==1&&CommandOrder("--version","login --status")&&collector.ConfigurationStatus==ProviderConfigurationStatus.NotConfigured,"Signed-out usage requested");
            loginCode=0;version="1.5.27";Clear();var oldDenied=await Refresh();
            Check(oldDenied.Outcome==AntigravityQuotaOutcome.LegacyNotAuthorized&&CommandOrder("--version"),"Older version bypassed authorization");
            service.SetSelection(["antigravity"],true);Clear();var oldAllowed=await Refresh();
            Check(oldAllowed.Outcome==AntigravityQuotaOutcome.Success&&CommandOrder("--version","usage --json")&&collector.ConfigurationStatus==ProviderConfigurationStatus.Unconfirmed,"Explicit older-version behavior changed");
            service.SetSelection(["antigravity"],false);version="1.5.28";Clear();await Refresh();

            // External cancellation must not update previous good status/cache.
            blockedPhase="usage --json";entered=new(TaskCreationOptions.RunContinuationsAsynchronously);Clear();
            using(var cancel=new CancellationTokenSource()){
                var pending=service.RefreshGoogleAsync(cancel.Token,force:true);
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(1));
                var busy=await service.RefreshGoogleAsync(CancellationToken.None,force:true);
                Check(busy.Outcome==AntigravityQuotaOutcome.Busy,"Concurrent request bypassed gate");
                var before=collector.LastDiagnostic;var beforeSample=collector.Snapshot;
                cancel.Cancel();var cancelled=await pending;Safe(cancelled);
                Check(cancelled.Outcome==AntigravityQuotaOutcome.Cancelled&&cancelled.NormalizedStatus is null&&cancelled.Failure?.Outcome==AntigravityQuotaOutcome.Cancelled&&
                    ReferenceEquals(before,collector.LastDiagnostic)&&ReferenceEquals(beforeSample,collector.Snapshot),"External cancellation changed receipt/cache");
            }
            entered=new(TaskCreationOptions.RunContinuationsAsynchronously);Clear();
            var revokedTask=service.RefreshGoogleAsync(CancellationToken.None,force:true);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(1));
            service.SetSelection([],false);
            var revoked=await revokedTask;Safe(revoked);
            Check(revoked.Outcome==AntigravityQuotaOutcome.Revoked&&revoked.NormalizedStatus is null&&revoked.SnapshotState==AntigravityQuotaSnapshotState.NoSnapshot&&collector.LastDiagnostic is null&&collector.Snapshot is {Stale:true},"Revoked lease republished data/receipt");
            Clear();Check((await Refresh()).Outcome==AntigravityQuotaOutcome.NotSelected&&CommandOrder(),"Deselected provider issued a request");
            service.SetSelection(["antigravity"],false);blockedPhase=null;entered=null;Clear();Check((await Refresh()).Outcome==AntigravityQuotaOutcome.Success,"Fresh lease failed after revocation");
        }finally{service.Stop();}

        // Separate stage timers, each enforcing its own timeout without invoking later phases.
        foreach(var (command,phase,order) in new[]{
            ("--version",AntigravityQuotaPhase.Version,new[]{"--version"}),
            ("login --status",AntigravityQuotaPhase.LoginStatus,new[]{"--version","login --status"}),
            ("usage --json",AntigravityQuotaPhase.Usage,expected)}){
            blockedPhase=command;entered=null;Clear();
            var c=AntigravityQuota.ForSyntheticTest(Runner,shortBudget);
            var s=QuotaService.InMemoryGoogleCollector(c);
            try{
                var timeout=await s.RefreshGoogleAsync(CancellationToken.None,force:true);Safe(timeout);
                Check(timeout.Outcome==AntigravityQuotaOutcome.Timeout&&timeout.SnapshotState==AntigravityQuotaSnapshotState.Unavailable&&timeout.KnownWindowCount==0&&timeout.Failure?.Phase==phase&&timeout.Failure.ExitCode is null&&CommandOrder(order),"Stage timeout misclassified or advanced");
                if(phase==AntigravityQuotaPhase.Usage)Check(c.ConfigurationStatus==ProviderConfigurationStatus.ConfiguredUnavailable,"Usage timeout lost verified login state");
            }finally{s.Stop();}
        }
        Check((await new AntigravityQuota().RefreshAsync(CancellationToken.None,force:true)).Outcome==AntigravityQuotaOutcome.GuardRejected,"Public synthetic path attempted real runner");
        Console.WriteLine("ANTIGRAVITY_QUOTA_DIAGNOSTICS_SELF_TEST_OK staged budgets, typed failures, true zero, auth gate, output cap, cached failures, external cancel/revoke, no raw data");
    }
}
