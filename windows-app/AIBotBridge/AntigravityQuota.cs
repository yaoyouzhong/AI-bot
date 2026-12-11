using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AIBotBridge;

internal sealed record AntigravityQuotaWindow(int DurationSeconds,double? RemainingPercent,double? RemainingCount,DateTimeOffset? ResetAt,bool? Disabled);
internal sealed record AntigravityQuotaGroup(string Id,string Name,IReadOnlyList<AntigravityQuotaWindow> Windows);
internal sealed record AntigravityQuotaSnapshot(string Source,string Status,DateTimeOffset? UpdatedAt,bool Stale,IReadOnlyList<AntigravityQuotaGroup> Groups);

internal sealed class AntigravityQuota
{
    internal const string Setting = "antigravity_quota_enabled";
    private static readonly Version MinimumVersion = new(1,5,22);
    private readonly SemaphoreSlim _gate = new(1,1);
    private readonly object _lock = new();
    private AntigravityQuotaSnapshot? _snapshot;
    private long _nextPoll;
    private long _enableGeneration;
    private MigratedDomestic.ProviderConfigurationStatus _configuration=MigratedDomestic.ProviderConfigurationStatus.Unconfirmed;
    internal MigratedDomestic.ProviderConfigurationStatus ConfigurationStatus {get{lock(_lock)return _configuration;}}
    internal void StopCollection(){lock(_lock){if(_snapshot is {} old)_snapshot=old with {Stale=true};_nextPoll=0;_enableGeneration++;}}
    internal AntigravityQuotaSnapshot? Snapshot { get { lock(_lock) return _snapshot; } }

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
            return new("agy_usage","ok",now,false,result);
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
        catch(Exception ex) when(ex is Win32Exception or IOException or InvalidOperationException or UnauthorizedAccessException){return MigratedDomestic.ProviderConfigurationStatus.Unconfirmed;}
    }

    internal static async Task<(AntigravityQuotaSnapshot Quota,MigratedDomestic.ProviderConfigurationStatus Configuration)> ReadSelectedAsync(
        Func<string[],CancellationToken,Task<CliResult?>> invoke,bool legacyUsageAllowed,CancellationToken token)
    {
        var version=await invoke(["--version"],token);token.ThrowIfCancellationRequested();
        if(version is null)return (Missing("not_installed"),MigratedDomestic.ProviderConfigurationStatus.NotConfigured);
        if(version.ExitCode!=0||ReadVersion(version.Output) is not {} installed||installed<MinimumVersion)
            return (Missing("unsupported_version"),MigratedDomestic.ProviderConfigurationStatus.Unconfirmed);
        var configuration=MigratedDomestic.ProviderConfigurationStatus.Unconfirmed;
        if(installed>=new Version(1,5,28)){
            var login=await invoke(["login","--status"],token);token.ThrowIfCancellationRequested();
            configuration=login?.ExitCode switch {0=>MigratedDomestic.ProviderConfigurationStatus.Configured,1=>MigratedDomestic.ProviderConfigurationStatus.NotConfigured,_=>MigratedDomestic.ProviderConfigurationStatus.Unconfirmed};
            if(configuration!=MigratedDomestic.ProviderConfigurationStatus.Configured)return (Missing("unavailable"),configuration);
        }else if(!legacyUsageAllowed)return (Missing("unsupported_version"),configuration);
        // Only an explicit old opt-in can retain the pre-1.5.28 supported usage
        // path; neither that path nor a cached result is a configured badge.
        var usage=await invoke(["usage","--json"],token);token.ThrowIfCancellationRequested();
        var quota=usage is null||usage.ExitCode!=0?Missing("unavailable"):Parse(usage.Output,DateTimeOffset.UtcNow,installed>=new Version(1,5,28));
        if(configuration==MigratedDomestic.ProviderConfigurationStatus.Configured&&quota.Status!="ok")configuration=MigratedDomestic.ProviderConfigurationStatus.ConfiguredUnavailable;
        return (quota,configuration);
    }
    internal async Task RefreshAsync(CancellationToken token,bool force=false,bool legacyUsageAllowed=false)
    {
        if(AppPaths.IsPublicSelfTest||token.IsCancellationRequested)return;
        if(!await _gate.WaitAsync(0,token).ConfigureAwait(false))return;
        try {
            long generation;
            lock(_lock){if(!force&&Environment.TickCount64<_nextPoll)return;generation=_enableGeneration;}
            var executable=FindExecutable();
            (AntigravityQuotaSnapshot Quota,MigratedDomestic.ProviderConfigurationStatus Configuration) fresh;
            using var budget=CancellationTokenSource.CreateLinkedTokenSource(token);budget.CancelAfter(TimeSpan.FromSeconds(15));
            try {fresh=executable is null?(Missing("not_installed"),MigratedDomestic.ProviderConfigurationStatus.NotConfigured):
                await ReadSelectedAsync((args,ct)=>RunAsync(executable,args,ct,discardOutput:args[0]=="login"),legacyUsageAllowed,budget.Token).ConfigureAwait(false);}
            catch(OperationCanceledException) when(token.IsCancellationRequested){return;}
            catch(OperationCanceledException){fresh=(Missing("unavailable"),MigratedDomestic.ProviderConfigurationStatus.Unconfirmed);}
            catch(Exception ex) when(ex is Win32Exception or IOException or InvalidOperationException or UnauthorizedAccessException){fresh=(Missing("unavailable"),MigratedDomestic.ProviderConfigurationStatus.Unconfirmed);}
            lock(_lock){if(generation==_enableGeneration&&!token.IsCancellationRequested){_snapshot=Merge(fresh.Quota,_snapshot);_configuration=fresh.Configuration;_nextPoll=Environment.TickCount64+300000;}}
        }finally{_gate.Release();}
    }
    private static string? FindExecutable()
    {
        string local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),program=Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        // Prefer documented install paths over PATH, and never execute a shell or relative/current-directory entry.
        var candidates=new List<string>{Path.Combine(local,"agy","bin","agy.exe"),Path.Combine(program,"Google","antigravity-cli","agy.exe")};
        candidates.AddRange((Environment.GetEnvironmentVariable("PATH")??"").Split(Path.PathSeparator,StringSplitOptions.RemoveEmptyEntries).Select(p=>p.Trim('"')).Where(Path.IsPathFullyQualified).Select(p=>Path.Combine(p,"agy.exe")));
        return candidates.FirstOrDefault(File.Exists);
    }
    private static async Task<CliResult?> RunAsync(string executable,string[] arguments,CancellationToken token,bool discardOutput=false)
    {
        using var process=new Process {StartInfo=new ProcessStartInfo(executable){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,RedirectStandardInput=true,WorkingDirectory=Path.GetDirectoryName(executable)!}};
        process.StartInfo.Environment["AGY_CLI_DISABLE_AUTO_UPDATE"]="true";
        foreach(var arg in arguments)process.StartInfo.ArgumentList.Add(arg);
        if(!process.Start())return null;
        process.StandardInput.Close();
        // Discard stderr without logging, and bound stdout before attempting JSON parse.
        var drain=process.StandardError.BaseStream.CopyToAsync(Stream.Null,token);
        async Task<string> DiscardOutputAsync(){await process.StandardOutput.BaseStream.CopyToAsync(Stream.Null,token).ConfigureAwait(false);return "";}
        var output=discardOutput?DiscardOutputAsync():ReadBoundedAsync(process.StandardOutput,token);
        try {string text=await output.ConfigureAwait(false);await process.WaitForExitAsync(token).ConfigureAwait(false);await drain.ConfigureAwait(false);return new(process.ExitCode,text);}
        finally {if(!process.HasExited)try{process.Kill(entireProcessTree:true);}catch(InvalidOperationException){} }
    }
    private static async Task<string> ReadBoundedAsync(StreamReader reader,CancellationToken token)
    {
        char[] buffer=new char[4096];var output=new System.Text.StringBuilder();int n;
        while((n=await reader.ReadAsync(buffer.AsMemory(),token).ConfigureAwait(false))>0){if(output.Length+n>262144)throw new IOException("Quota output exceeds the supported size.");output.Append(buffer,0,n);}
        return output.ToString();
    }
}
