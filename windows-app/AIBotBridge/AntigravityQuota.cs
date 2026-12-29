using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AIBotBridge;

internal sealed record AntigravityQuotaWindow(int DurationSeconds,double? RemainingPercent,double? RemainingCount,DateTimeOffset? ResetAt,bool? Disabled);
internal sealed record AntigravityQuotaGroup(string Id,string Name,IReadOnlyList<AntigravityQuotaWindow> Windows);
internal sealed record AntigravityQuotaSnapshot(string Source,string Status,DateTimeOffset? UpdatedAt,bool Stale,IReadOnlyList<AntigravityQuotaGroup> Groups)
{
    [System.Text.Json.Serialization.JsonIgnore]
    internal string? ForecastIdentity { get; init; }
}

internal sealed class AntigravityQuota
{
    internal const string Setting = "antigravity_quota_enabled";
    internal const int NormalPollIntervalMs=300000;
    private static readonly Version MinimumVersion = new(1,5,22);
    private readonly SemaphoreSlim _gate = new(1,1);
    private readonly object _lock = new();
    private AntigravityQuotaSnapshot? _snapshot;
    private long _nextPoll;
    private long _enableGeneration;
    private AntigravityQuotaDiagnostic? _diagnostic;
    private readonly Func<string[],CancellationToken,Task<CliResult?>>? _syntheticRunner;
    private readonly AntigravityQuotaPhaseBudgets _budgets=AntigravityQuotaPhaseBudgets.Production;
    internal AntigravityQuotaDiagnostic? LastDiagnostic {get{lock(_lock)return _diagnostic;}}
    internal AntigravityQuota(){}
    private AntigravityQuota(Func<string[],CancellationToken,Task<CliResult?>> runner,AntigravityQuotaPhaseBudgets budgets){_syntheticRunner=runner;_budgets=budgets;}
    internal static AntigravityQuota ForSyntheticTest(Func<string[],CancellationToken,Task<CliResult?>> runner,AntigravityQuotaPhaseBudgets budgets){
        if(!AppPaths.IsPublicSelfTest)throw new InvalidOperationException("Synthetic quota fixture requires isolation.");
        return new(runner,budgets);
    }
    private MigratedDomestic.ProviderConfigurationStatus _configuration=MigratedDomestic.ProviderConfigurationStatus.Unconfirmed;
    internal MigratedDomestic.ProviderConfigurationStatus ConfigurationStatus {get{lock(_lock)return _configuration;}}
    internal void StopCollection(){lock(_lock){if(_snapshot is {} old)_snapshot=old with {Stale=true};_nextPoll=0;_enableGeneration++;_diagnostic=null;}}
    internal AntigravityQuotaSnapshot? Snapshot { get { lock(_lock) return _snapshot; } }

    // A short-lived diagnostic bridge publishes before its first poll too.
    // Cache only normalized display windows, never CLI output or forecast identity.
    private const string CacheName="antigravity-usage-cache.json";
    internal static AntigravityQuotaSnapshot? DisplayCache(AntigravityQuotaSnapshot? sample,DateTimeOffset now)
    {
        if(sample is not {Source:"agy_usage",Status:"ok",UpdatedAt:{} time,Groups:{Count:>0 and <=3}}||
           time>now||time<now.AddDays(-7))return null;
        var ids=new HashSet<string>();
        var groups=new List<AntigravityQuotaGroup>();
        foreach(var group in sample.Groups){
            string? name=group?.Id switch {"gemini"=>"Gemini Models","claude_gpt"=>"Claude and GPT Models","gemini_argon"=>"Gemini Argon",_=>null};
            if(name==null||group?.Windows is not {Count:>0 and <=2}||!ids.Add(group.Id))return null;
            var durations=new HashSet<int>();
            foreach(var window in group.Windows){
                if(window==null||window.DurationSeconds is not (18000 or 604800)||!durations.Add(window.DurationSeconds)||
                    group.Id=="gemini_argon"&&window.DurationSeconds!=604800||
                    window.RemainingPercent is {} pct&&(!double.IsFinite(pct)||pct<0||pct>100||window.RemainingCount!=null)||
                    window.RemainingCount is {} count&&(!double.IsFinite(count)||count<0||count>1e15))return null;
            }
            groups.Add(new(group.Id,name,group.Windows));
        }
        if(!groups.Any(g=>g.Windows.Any(w=>w.Disabled!=true&&(w.RemainingPercent!=null||w.RemainingCount!=null))))return null;
        return new("agy_usage","ok",time,true,groups);
    }

    internal void RestoreDisplayCache()
    {
        var cached=DisplayCache(SnapshotCache.Load<AntigravityQuotaSnapshot>(CacheName),DateTimeOffset.UtcNow);
        if(cached!=null)lock(_lock)_snapshot??=cached;
    }
    internal static void SaveDisplayCache(AntigravityQuotaSnapshot? sample)
    {
        if(sample is {Stale:false}&&DisplayCache(sample,DateTimeOffset.UtcNow) is {} display)
            SnapshotCache.Save(CacheName,display);
    }
    internal static AntigravityQuotaSnapshot Missing(string status) => new("agy_usage",status,null,true,[]);
    internal static AntigravityQuotaSnapshot Merge(AntigravityQuotaSnapshot fresh,AntigravityQuotaSnapshot? previous) =>
        fresh.Status == "ok" ? fresh : previous?.UpdatedAt is not null
            ? previous with {Status=fresh.Status,Stale=true} : fresh;

    internal static AntigravityQuotaSnapshot Parse(string json,DateTimeOffset now,bool allowZeroCount=false)
    {
        try
        {
            using var doc=JsonDocument.Parse(json,new JsonDocumentOptions { MaxDepth=16 });
            var root=doc.RootElement;
            string? status=Text(root,"status");
            if(status is not null && status!="SUCCESS") return Missing("unavailable");
            if(status!="SUCCESS" || Text(Field(root,"command"),"name")!="usage")return Missing("unsupported_format");
            var groups=Field(Field(Field(root,"command"),"data"),"groups");
            if(groups.ValueKind!=JsonValueKind.Array || groups.GetArrayLength()>32)return Missing("unsupported_format");
            var rows=new Dictionary<(string,int),AntigravityQuotaWindow>();
            foreach(var group in groups.EnumerateArray())
            {
                var buckets=Field(group,"buckets");
                if(buckets.ValueKind!=JsonValueKind.Array || buckets.GetArrayLength()>32)return Missing("unsupported_format");
                foreach(var bucket in buckets.EnumerateArray())
                {
                    string? id=Text(bucket,"id"), window=Text(bucket,"window");
                    var key=id switch {
                        "gemini-5h" => ("gemini",18000),"gemini-weekly" => ("gemini",604800),
                        "3p-5h" => ("claude_gpt",18000),"3p-weekly" => ("claude_gpt",604800),
                        "gemini-argon-wtu-weekly" => ("gemini_argon",604800),_ => ("",0)};
                    if(key.Item2==0)continue;
                    if(window!=(key.Item2==18000?"5h":"weekly") || rows.ContainsKey(key))return Missing("unsupported_format");
                    var fraction=Number(bucket,"remaining_fraction",1);
                    var count=Number(bucket,"remaining_amount",1e15);
                    if(count==0 && !allowZeroCount)count=null;
                    var disabled=Field(bucket,"disabled").ValueKind switch {JsonValueKind.True=>true,JsonValueKind.False=>false,_=>(bool?)null};
                    DateTimeOffset? reset=null;
                    if(Text(bucket,"reset_time") is {} resetText && Regex.IsMatch(resetText,@"(?:Z|[+-]\d{2}:\d{2})$") && DateTimeOffset.TryParseExact(resetText,["yyyy-MM-dd'T'HH:mm:ssK","yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK"],CultureInfo.InvariantCulture,DateTimeStyles.None,out var at)
                        && at>DateTimeOffset.UnixEpoch)reset=at.ToUniversalTime();
                    rows[key]=new(key.Item2,disabled==true||fraction is null?null:fraction*100,disabled==true||fraction is not null?null:count,
                        disabled==true?null:reset,disabled);
                }
            }
            if(rows.Count==0)return Missing("unsupported_format");
            // Never forward an arbitrary upstream label, description, account or command response.
            var result=new List<AntigravityQuotaGroup>();
            foreach(var (id,name) in new[]{("gemini","Gemini Models"),("claude_gpt","Claude and GPT Models"),("gemini_argon","Gemini Argon")})
            {
                var windows=rows.Where(row=>row.Key.Item1==id).OrderBy(row=>row.Key.Item2).Select(row=>row.Value).ToArray();
                if(windows.Length>0)result.Add(new(id,name,windows));
            }
            var data=Field(Field(root,"command"),"data");
            var account=Text(data,"account_id");
            return new("agy_usage","ok",now,false,result) {
                ForecastIdentity=string.IsNullOrWhiteSpace(account)?null:Convert.ToHexString(
                    System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(account)))
            };
        }
        catch(JsonException){return Missing("unsupported_format");}
    }
    private static JsonElement Field(JsonElement element,string name) => element.ValueKind==JsonValueKind.Object && element.TryGetProperty(name,out var value)?value:default;
    private static string? Text(JsonElement element,string name) => Field(element,name) is {ValueKind:JsonValueKind.String} value ? value.GetString():null;
    private static double? Number(JsonElement element,string name,double max) => Field(element,name) is {ValueKind:JsonValueKind.Number} value && value.TryGetDouble(out double number) && double.IsFinite(number) && number>=0 && number<=max?number:null;

    internal static bool SupportedVersion(string output) => ReadVersion(output) is {} version && version>=MinimumVersion;
    private static Version? ReadVersion(string output)
    {
        // Accept a version line, not arbitrary text containing a version-like substring.
        var match=Regex.Match(output.Trim(),@"^(?:(?:agy|Antigravity CLI)\s+(?:version\s+)?)?v?(\d+\.\d+\.\d+)(?:\s*\([^\r\n]*\))?$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        return match.Success && Version.TryParse(match.Groups[1].Value,out var version)?version:null;
    }
    internal sealed record CliResult(int ExitCode,string Output);
    internal static async Task<AntigravityQuotaSnapshot> ReadAsync(Func<string[],CancellationToken,Task<CliResult?>> invoke,CancellationToken token)
    {
        var version=await invoke(["--version"],token);
        if(version is null)return Missing("not_installed");
        if(version.ExitCode!=0)return Missing("unavailable");
        if(ReadVersion(version.Output) is not {} installed || installed<MinimumVersion)return Missing("unsupported_version");
        var usage=await invoke(["usage","--json"],token);
        return usage is null || usage.ExitCode!=0 ? Missing("unavailable") : Parse(usage.Output,DateTimeOffset.UtcNow,installed>=new Version(1,5,28));
    }
    // Official v1.5.28 introduced a non-interactive status-only login check.
    // Installed CLI, stored quota and actual subscription are independent.
    internal static async Task<MigratedDomestic.ProviderConfigurationStatus> ProbeConfigurationAsync(
        Func<string[],CancellationToken,Task<CliResult?>> invoke,CancellationToken token)
    {
        var version=await invoke(["--version"],token);
        if(version is null)return MigratedDomestic.ProviderConfigurationStatus.NotConfigured;
        if(version.ExitCode!=0||ReadVersion(version.Output) is not {} installed||installed<new Version(1,5,28))
            return MigratedDomestic.ProviderConfigurationStatus.Unconfirmed;
        var login=await invoke(["login","--status"],token);
        // The documented status command communicates authentication solely by
        // exit code. Never parse, log or return its output or account identity.
        return login?.ExitCode switch {0=>MigratedDomestic.ProviderConfigurationStatus.Configured,1=>MigratedDomestic.ProviderConfigurationStatus.NotConfigured,_=>MigratedDomestic.ProviderConfigurationStatus.Unconfirmed};
    }
    internal static async Task<MigratedDomestic.ProviderConfigurationStatus> LocalConfigurationStatusAsync(CancellationToken token)
    {
        if(AppPaths.IsPublicSelfTest)return MigratedDomestic.ProviderConfigurationStatus.Unconfirmed;
        var executable=FindExecutable();if(executable is null)return MigratedDomestic.ProviderConfigurationStatus.NotConfigured;
        using var budget=CancellationTokenSource.CreateLinkedTokenSource(token);budget.CancelAfter(TimeSpan.FromSeconds(10));
        try {return await ProbeConfigurationAsync((args,ct)=>RunAsync(executable,args,ct,discardOutput:args.Length==2),budget.Token).ConfigureAwait(false);}
        catch(OperationCanceledException) when(!token.IsCancellationRequested){return MigratedDomestic.ProviderConfigurationStatus.Unconfirmed;}
        catch(Exception ex) when(ex is Win32Exception or IOException or InvalidOperationException or UnauthorizedAccessException or RunnerFailure){return MigratedDomestic.ProviderConfigurationStatus.Unconfirmed;}
    }

    private sealed class RunnerFailure(AntigravityQuotaOutcome outcome) : Exception
    {
        internal AntigravityQuotaOutcome Outcome {get;}=outcome;
    }
    private static void ObserveFault(Task task){
        _=task.ContinueWith(t=>{_=t.Exception;},CancellationToken.None,TaskContinuationOptions.OnlyOnFaulted|TaskContinuationOptions.ExecuteSynchronously,TaskScheduler.Default);
    }
    private static async Task<(CliResult? Result,AntigravityQuotaOutcome Outcome)> RunPhaseAsync(
        AntigravityQuotaPhase phase,string[] args,Func<string[],CancellationToken,Task<CliResult?>> invoke,
        Func<CliResult?,AntigravityQuotaOutcome> classify,List<AntigravityQuotaPhaseReceipt> receipts,
        AntigravityQuotaPhaseBudgets budgets,CancellationToken token)
    {
        long started=Stopwatch.GetTimestamp();CliResult? result=null;
        AntigravityQuotaOutcome outcome=AntigravityQuotaOutcome.UnexpectedFailure;
        using var stage=CancellationTokenSource.CreateLinkedTokenSource(token);stage.CancelAfter(budgets.For(phase));
        Task<CliResult?>? running=null;
        try {
            token.ThrowIfCancellationRequested();
            running=invoke(args,stage.Token);
            result=await running.ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if(stage.IsCancellationRequested)outcome=AntigravityQuotaOutcome.Timeout;
            else outcome=classify(result);
        }catch(OperationCanceledException) when(token.IsCancellationRequested){outcome=AntigravityQuotaOutcome.Cancelled;throw;}
        catch(OperationCanceledException) when(stage.IsCancellationRequested){outcome=AntigravityQuotaOutcome.Timeout;}
        catch(OperationCanceledException){outcome=AntigravityQuotaOutcome.Cancelled;}
        catch(RunnerFailure ex){outcome=ex.Outcome;}
        catch(UnauthorizedAccessException){outcome=AntigravityQuotaOutcome.AccessDenied;}
        catch(Win32Exception){outcome=AntigravityQuotaOutcome.StartFailed;}
        catch(IOException){outcome=AntigravityQuotaOutcome.OutputReadFailed;}
        catch(Exception){outcome=AntigravityQuotaOutcome.UnexpectedFailure;}
        finally {
            if(running is not null)ObserveFault(running);
            if(token.IsCancellationRequested)outcome=AntigravityQuotaOutcome.Cancelled;
            else if(stage.IsCancellationRequested)outcome=AntigravityQuotaOutcome.Timeout;
            receipts.Add(new(phase,outcome,(long)Stopwatch.GetElapsedTime(started).TotalMilliseconds,result?.ExitCode));
        }
        token.ThrowIfCancellationRequested();
        return (result,outcome);
    }
    internal static Task<(AntigravityQuotaSnapshot Quota,MigratedDomestic.ProviderConfigurationStatus Configuration)> ReadSelectedAsync(
        Func<string[],CancellationToken,Task<CliResult?>> invoke,bool legacyUsageAllowed,CancellationToken token)=>
        ReadSelectedStagesAsync(invoke,legacyUsageAllowed,[],AntigravityQuotaPhaseBudgets.Production,token);

    private static async Task<(AntigravityQuotaSnapshot Quota,MigratedDomestic.ProviderConfigurationStatus Configuration)> ReadSelectedStagesAsync(
        Func<string[],CancellationToken,Task<CliResult?>> invoke,bool legacyUsageAllowed,List<AntigravityQuotaPhaseReceipt> receipts,
        AntigravityQuotaPhaseBudgets budgets,CancellationToken token)
    {
        var configuration=MigratedDomestic.ProviderConfigurationStatus.Unconfirmed;
        var version=await RunPhaseAsync(AntigravityQuotaPhase.Version,["--version"],invoke,v=>v is null?AntigravityQuotaOutcome.MissingExecutable:
            v.ExitCode!=0?AntigravityQuotaOutcome.NonzeroExit:
            ReadVersion(v.Output) is not {} ver||ver<MinimumVersion?AntigravityQuotaOutcome.UnsupportedVersion:
            ver<new Version(1,5,28)&&!legacyUsageAllowed?AntigravityQuotaOutcome.LegacyNotAuthorized:AntigravityQuotaOutcome.Success,receipts,budgets,token).ConfigureAwait(false);
        if(version.Outcome!=AntigravityQuotaOutcome.Success){
            string state=version.Outcome switch {
                AntigravityQuotaOutcome.MissingExecutable=>"not_installed",
                AntigravityQuotaOutcome.UnsupportedVersion or AntigravityQuotaOutcome.NonzeroExit or AntigravityQuotaOutcome.LegacyNotAuthorized=>"unsupported_version",
                _=>"unavailable"
            };
            return (Missing(state),version.Outcome==AntigravityQuotaOutcome.MissingExecutable?MigratedDomestic.ProviderConfigurationStatus.NotConfigured:configuration);
        }
        Version installed=ReadVersion(version.Result!.Output)!;
        if(installed>=new Version(1,5,28)){
            var login=await RunPhaseAsync(AntigravityQuotaPhase.LoginStatus,["login","--status"],invoke,l=>l?.ExitCode switch {
                0=>AntigravityQuotaOutcome.Success,1=>AntigravityQuotaOutcome.LoginRequired,null=>AntigravityQuotaOutcome.StartFailed,_=>AntigravityQuotaOutcome.NonzeroExit
            },receipts,budgets,token).ConfigureAwait(false);
            configuration=login.Outcome switch {
                AntigravityQuotaOutcome.Success=>MigratedDomestic.ProviderConfigurationStatus.Configured,
                AntigravityQuotaOutcome.LoginRequired=>MigratedDomestic.ProviderConfigurationStatus.NotConfigured,
                _=>MigratedDomestic.ProviderConfigurationStatus.Unconfirmed
            };
            if(login.Outcome!=AntigravityQuotaOutcome.Success)return (Missing("unavailable"),configuration);
        }
        // Old supported versions retain only the original explicitly authorized path.
        var usage=await RunPhaseAsync(AntigravityQuotaPhase.Usage,["usage","--json"],invoke,u=>u is null?AntigravityQuotaOutcome.StartFailed:
            u.ExitCode!=0?AntigravityQuotaOutcome.NonzeroExit:AntigravityQuotaOutcome.Success,receipts,budgets,token).ConfigureAwait(false);
        var quota=Missing("unavailable");
        if(usage.Outcome==AntigravityQuotaOutcome.Success){
            token.ThrowIfCancellationRequested();
            long started=Stopwatch.GetTimestamp();
            AntigravityQuotaOutcome normalized;
            try {
                quota=Parse(usage.Result!.Output,DateTimeOffset.UtcNow,installed>=new Version(1,5,28));
                normalized=quota.Status switch {
                    "ok"=>AntigravityQuotaOutcome.Success,"unsupported_format"=>AntigravityQuotaOutcome.UnsupportedFormat,_=>AntigravityQuotaOutcome.ProviderUnavailable
                };
            }catch(Exception){quota=Missing("unavailable");normalized=AntigravityQuotaOutcome.UnexpectedFailure;}
            receipts.Add(new(AntigravityQuotaPhase.Normalize,token.IsCancellationRequested?AntigravityQuotaOutcome.Cancelled:normalized,
                (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds,null));
            token.ThrowIfCancellationRequested();
        }
        // A verified successful login remains configured even when usage fails.
        if(configuration==MigratedDomestic.ProviderConfigurationStatus.Configured&&quota.Status!="ok")configuration=MigratedDomestic.ProviderConfigurationStatus.ConfiguredUnavailable;
        return (quota,configuration);
    }
    internal async Task<AntigravityQuotaDiagnostic> RefreshAsync(CancellationToken token,bool force=false,bool legacyUsageAllowed=false)
    {
        if(AppPaths.IsPublicSelfTest&&_syntheticRunner is null)return AntigravityQuotaDiagnostic.Empty(AntigravityQuotaOutcome.GuardRejected);
        if(token.IsCancellationRequested)return AntigravityQuotaDiagnostic.Empty(AntigravityQuotaOutcome.Cancelled);
        try{if(!await _gate.WaitAsync(0,token).ConfigureAwait(false))return AntigravityQuotaDiagnostic.Empty(AntigravityQuotaOutcome.Busy);}
        catch(OperationCanceledException){return AntigravityQuotaDiagnostic.Empty(AntigravityQuotaOutcome.Cancelled);}
        try {
            long generation;
            lock(_lock){
                if(!force&&Environment.TickCount64<_nextPoll)return AntigravityQuotaDiagnostic.Empty(AntigravityQuotaOutcome.NotDue).WithSnapshot(_snapshot);
                generation=_enableGeneration;
            }
            var receipts=new List<AntigravityQuotaPhaseReceipt>(5);
            AntigravityQuotaDiagnostic Finish(AntigravityQuotaOutcome outcome,string? status=null)=>new(outcome,status,receipts.ToArray());
            (AntigravityQuotaSnapshot Quota,MigratedDomestic.ProviderConfigurationStatus Configuration) fresh;
            try{
                token.ThrowIfCancellationRequested();
                long resolveAt=Stopwatch.GetTimestamp();
                // Diagnostic injection is exclusively available in an isolated
                // public synthetic test; the real collector always resolves agy normally.
                string? executable=null;AntigravityQuotaOutcome resolution=AntigravityQuotaOutcome.Success;
                try{
                    if(_syntheticRunner is null&& (executable=FindExecutable()) is null)resolution=AntigravityQuotaOutcome.MissingExecutable;
                }catch(UnauthorizedAccessException){resolution=AntigravityQuotaOutcome.AccessDenied;}
                catch(Exception){resolution=AntigravityQuotaOutcome.StartFailed;}
                receipts.Add(new(AntigravityQuotaPhase.ResolveExecutable,token.IsCancellationRequested?AntigravityQuotaOutcome.Cancelled:resolution,(long)Stopwatch.GetElapsedTime(resolveAt).TotalMilliseconds,null));
                token.ThrowIfCancellationRequested();
                if(resolution==AntigravityQuotaOutcome.MissingExecutable)fresh=(Missing("not_installed"),MigratedDomestic.ProviderConfigurationStatus.NotConfigured);
                else if(resolution!=AntigravityQuotaOutcome.Success)fresh=(Missing("unavailable"),MigratedDomestic.ProviderConfigurationStatus.Unconfirmed);
                else fresh=await ReadSelectedStagesAsync(_syntheticRunner??((args,ct)=>RunAsync(executable!,args,ct,discardOutput:args[0]=="login")),
                    legacyUsageAllowed,receipts,_budgets,token).ConfigureAwait(false);
            }catch(OperationCanceledException) when(token.IsCancellationRequested){
                lock(_lock)return Finish(generation!=_enableGeneration?AntigravityQuotaOutcome.Revoked:AntigravityQuotaOutcome.Cancelled);
            }
            lock(_lock){
                if(generation!=_enableGeneration)return Finish(AntigravityQuotaOutcome.Revoked);
                if(token.IsCancellationRequested)return Finish(AntigravityQuotaOutcome.Cancelled);
                var result=Finish(receipts.LastOrDefault(p=>p.Outcome!=AntigravityQuotaOutcome.Success)?.Outcome??AntigravityQuotaOutcome.Success,fresh.Quota.Status);
                _snapshot=Merge(fresh.Quota,_snapshot);_configuration=fresh.Configuration;_nextPoll=Environment.TickCount64+NormalPollIntervalMs;
                result=result.WithSnapshot(_snapshot);
                _diagnostic=result;return result;
            }
        }finally{_gate.Release();}
    }
    internal static string? FindExecutable(bool installedOnly=false)
    {
        string local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),program=Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        // Prefer documented install paths over PATH, and never execute a shell or relative/current-directory entry.
        var candidates=new List<string>{Path.Combine(local,"agy","bin","agy.exe"),Path.Combine(program,"Google","antigravity-cli","agy.exe")};
        if(!installedOnly)candidates.AddRange((Environment.GetEnvironmentVariable("PATH")??"").Split(Path.PathSeparator,StringSplitOptions.RemoveEmptyEntries).Select(p=>p.Trim('"')).Where(Path.IsPathFullyQualified).Select(p=>Path.Combine(p,"agy.exe")));
        return candidates.FirstOrDefault(File.Exists);
    }
    private static void Terminate(Process process)
    {
        try{if(!process.HasExited)process.Kill(entireProcessTree:true);}
        catch(Exception){} // Best effort; cancellation callbacks must never throw or expose process details.
    }
    private static async Task<CliResult?> RunAsync(string executable,string[] arguments,CancellationToken token,bool discardOutput=false)
    {
        using var process=new Process {StartInfo=new ProcessStartInfo(executable){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,RedirectStandardInput=true,WorkingDirectory=Path.GetDirectoryName(executable)!}};
        process.StartInfo.Environment["AGY_CLI_DISABLE_AUTO_UPDATE"]="true";
        foreach(var arg in arguments)process.StartInfo.ArgumentList.Add(arg);
        token.ThrowIfCancellationRequested();
        try{if(!process.Start())throw new RunnerFailure(AntigravityQuotaOutcome.StartFailed);}
        catch(UnauthorizedAccessException){throw new RunnerFailure(AntigravityQuotaOutcome.AccessDenied);}
        catch(Win32Exception ex){throw new RunnerFailure(ex.NativeErrorCode==5?AntigravityQuotaOutcome.AccessDenied:AntigravityQuotaOutcome.StartFailed);}
        catch(InvalidOperationException){throw new RunnerFailure(AntigravityQuotaOutcome.StartFailed);}
        Task? drain=null;Task<string>? output=null;
        try{
            // Kill on external cancellation/individual stage expiry, including
            // a child that is stuck reading or leaves a redirected pipe open.
            using var stop=token.Register(()=>Terminate(process));
            token.ThrowIfCancellationRequested();
            process.StandardInput.Close();
            drain=process.StandardError.BaseStream.CopyToAsync(Stream.Null,token);
            async Task<string> DiscardOutputAsync(){await process.StandardOutput.BaseStream.CopyToAsync(Stream.Null,token).ConfigureAwait(false);return "";}
            output=discardOutput?DiscardOutputAsync():ReadBoundedAsync(process.StandardOutput,token);
            string text=await output.WaitAsync(token).ConfigureAwait(false);
            await process.WaitForExitAsync(token).ConfigureAwait(false);
            await drain.WaitAsync(token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            return new(process.ExitCode,text);
        }finally{
            Terminate(process);
            if(output is not null)ObserveFault(output);
            if(drain is not null)ObserveFault(drain);
        }
    }
    internal static async Task<string> ReadBoundedAsync(StreamReader reader,CancellationToken token)
    {
        char[] buffer=new char[4096];var output=new System.Text.StringBuilder();int n;
        while((n=await reader.ReadAsync(buffer.AsMemory(),token).ConfigureAwait(false))>0){if(output.Length+n>262144)throw new RunnerFailure(AntigravityQuotaOutcome.OutputTooLarge);output.Append(buffer,0,n);}
        return output.ToString();
    }
}
