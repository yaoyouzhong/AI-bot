using System.Text.Json;
using AIBotBridge.MigratedDomestic;

namespace AIBotBridge;

internal static class AntigravityQuotaSelfTest
{
    internal const string Sample = """
        {"status":"SUCCESS","response":"private text must not be forwarded","command":{"name":"usage","data":{"groups":[
          {"name":"untrusted name","buckets":[
            {"id":"gemini-weekly","window":"weekly","remaining_fraction":0,"reset_time":"2032-01-09T08:00:00Z"},
            {"id":"gemini-5h","window":"5h","remaining_fraction":0.375,"reset_time":"2032-01-06T14:09:00Z"}]},
          {"name":"ignored","buckets":[
            {"id":"3p-weekly","window":"weekly","remaining_amount":14.25,"reset_time":"1970-01-01T00:00:00Z"},
            {"id":"3p-5h","window":"5h","remaining_fraction":0.8,"disabled":true}]},
          {"name":"ignored","buckets":[{"id":"gemini-argon-wtu-weekly","window":"weekly","remaining_amount":0}]},
          {"name":"not a real group","buckets":[{"id":"other","window":"monthly","remaining_fraction":0.9}]}
        ]}}}
        """;
    private static void Check(bool condition,string message){if(!condition)throw new InvalidOperationException(message);}
    internal static async Task RunAsync()
    {
        var now=DateTimeOffset.Parse("2032-01-06T13:00:00Z");
        var q=AntigravityQuota.Parse(Sample,now);
        Check(q is {Source:"agy_usage",Status:"ok",Stale:false}&&q.UpdatedAt==now&&q.Groups.Count==3,"Quota source, sample time or group normalization failed");
        Check(q.Groups[0].Id=="gemini"&&q.Groups[0].Windows[0] is {DurationSeconds:18000,RemainingPercent:37.5,RemainingCount:null,ResetAt:not null}&&q.Groups[0].Windows[1].RemainingPercent==0,"Percent / 5h / weekly / true zero incorrect");
        Check(q.Groups[1].Id=="claude_gpt"&&q.Groups[1].Windows[0] is {Disabled:true,RemainingPercent:null,RemainingCount:null,ResetAt:null}&&q.Groups[1].Windows[1] is {RemainingCount:14.25,RemainingPercent:null,ResetAt:null},"Disabled or count-only or sentinel handling incorrect");
        Check(q.Groups[2].Windows[0].RemainingCount is null,"Old CLI's ambiguous zero count was interpreted as known");
        Check(AntigravityQuota.Parse(Sample,now,allowZeroCount:true).Groups[2].Windows[0].RemainingCount==0,"1.5.28+ true zero count lost");
        var bad=AntigravityQuota.Parse(Sample.Replace("0.375","1.5"),now);
        Check(bad.Groups[0].Windows[0].RemainingPercent is null,"Out-of-range fraction was fabricated");
        Check(AntigravityQuota.Parse(Sample.Replace("2032-01-06T14:09:00Z","2032-01-06T14:09:00"),now).Groups[0].Windows[0].ResetAt is null,"Unzoned reset accepted");
        Check(AntigravityQuota.Parse(Sample.Replace("gemini-weekly","gemini-5h"),now).Status=="unsupported_format","Mismatched IDs accepted");
        Check(AntigravityQuota.Parse(Sample.Replace("usage\"","other\""),now).Status=="unsupported_format"&&AntigravityQuota.Parse("{",now).Status=="unsupported_format","Unexpected schema accepted");
        Check(AntigravityQuota.Parse("{\"status\":\"FAILED\"}",now).Status=="unavailable","Failed usage was treated as successful");
        var observed=DateTimeOffset.UtcNow.AddMinutes(-2);
        var saved=q with {UpdatedAt=observed,ForecastIdentity="private"};
        AntigravityQuota.SaveDisplayCache(saved);
        AntigravityQuota.SaveDisplayCache(AntigravityQuota.Missing("unavailable"));
        var restarted=new QuotaService();
        restarted.SetSelection(["antigravity"],false);
        var restored=restarted.Snapshot?.Antigravity;
        Check(restored is {Stale:true,ForecastIdentity:null,Status:"ok"}&&restored.UpdatedAt==observed&&
            restored.Groups[0].Windows[0].RemainingPercent==37.5&&restored.Groups[0].Windows[1].RemainingPercent==0,"restart lost Gemini cache or zero");
        restarted.SetSelection(["claude"],false);
        Check(restarted.Snapshot?.Antigravity==null,"deselection leaked cached Gemini quota");
        Check(AntigravityQuota.DisplayCache(saved with {Source="other"},observed)==null&&
            AntigravityQuota.DisplayCache(saved,observed.AddDays(8))==null&&
            AntigravityQuota.DisplayCache(saved with {Groups=[saved.Groups[0],saved.Groups[0]]},observed)==null&&
            AntigravityQuota.DisplayCache(saved with {Groups=[new("gemini","untrusted",[new(18000,105,null,null,null)])]},observed)==null,
            "invalid or expired quota cache");
        Check(AntigravityQuota.Merge(q,restored)==q,"new sample did not replace cache");
        var old=AntigravityQuota.Merge(AntigravityQuota.Missing("unavailable"),q);
        Check(old.Stale&&old.Status=="unavailable"&&old.Groups.SequenceEqual(q.Groups)&&old.UpdatedAt==now,"Refresh failure discarded or relabeled cache");
        var clean=JsonSerializer.Serialize(q);
        Check(!clean.Contains("private text")&&!clean.Contains("untrusted name")&&!clean.Contains("not a real group"),"CLI content leaked into quota snapshot");
        Check(AntigravityQuota.SupportedVersion("Antigravity CLI version 1.5.22")&&AntigravityQuota.SupportedVersion("v1.6.0")&&!AntigravityQuota.SupportedVersion("1.5.21")&&!AntigravityQuota.SupportedVersion("unknown response 1.5.22"),"Version gate failed");
        var commands=new List<string>();
        async Task<AntigravityQuotaSnapshot> Invoke(string? version,int usageCode=0,string? usage=null){
            commands.Clear();return await AntigravityQuota.ReadAsync((args,_)=>{
                commands.Add(string.Join(' ',args));
                return Task.FromResult<AntigravityQuota.CliResult?>(args[0]=="--version"?version is null?null:new(0,version):new(usageCode,usage??Sample));
            },CancellationToken.None);
        }
        Check((await Invoke(null)).Status=="not_installed"&&commands.SequenceEqual(["--version"]),"Missing CLI should stop before usage");
        Check((await Invoke("1.5.21")).Status=="unsupported_version"&&commands.SequenceEqual(["--version"]),"Old CLI invoked usage");
        Check((await Invoke("1.5.22",1)).Status=="unavailable"&&commands.SequenceEqual(["--version","usage --json"]),"Signed-out/API-key CLI failure not handled");
        Check((await Invoke("1.5.22")).Groups[2].Windows[0].RemainingCount is null,"Old CLI zero unsafe");
        Check((await Invoke("1.5.28")).Groups[2].Windows[0].RemainingCount==0,"New CLI count not accepted");
        async Task<ProviderConfigurationStatus> Probe(string? version,int? loginExit){
            commands.Clear();return await AntigravityQuota.ProbeConfigurationAsync((args,_)=>{
                commands.Add(string.Join(' ',args));
                return Task.FromResult<AntigravityQuota.CliResult?>(args[0]=="--version"?version is null?null:new(0,version):loginExit is int code?new(code,"synthetic status output ignored"):null);
            },CancellationToken.None);
        }
        Check(await Probe(null,0)==ProviderConfigurationStatus.NotConfigured&&commands.SequenceEqual(["--version"]),"Missing CLI login probe");
        Check(await Probe("1.5.27",0)==ProviderConfigurationStatus.Unconfirmed&&commands.SequenceEqual(["--version"]),"Old CLI must not call unsupported login status");
        Check(await Probe("1.5.28",0)==ProviderConfigurationStatus.Configured&&commands.SequenceEqual(["--version","login --status"]),"Official login status accepted without invoking usage");
        Check(await Probe("1.5.28",1)==ProviderConfigurationStatus.NotConfigured,"Signed-out CLI cannot be configured");
        Check(await Probe("1.5.28",2)==ProviderConfigurationStatus.Unconfirmed&&await Probe("1.5.28",null)==ProviderConfigurationStatus.Unconfirmed,"Unknown login status inferred as configured");
        async Task<(AntigravityQuotaSnapshot Quota,ProviderConfigurationStatus Configuration)> Selected(string version,int loginExit,bool legacy){
            commands.Clear();return await AntigravityQuota.ReadSelectedAsync((args,_)=>{
                commands.Add(string.Join(' ',args));return Task.FromResult<AntigravityQuota.CliResult?>(args[0]=="--version"?new(0,version):args[0]=="login"?new(loginExit,"ignored"):new(0,Sample));
            },legacy,CancellationToken.None);
        }
        Check((await Selected("1.5.28",1,false)).Configuration==ProviderConfigurationStatus.NotConfigured&&commands.SequenceEqual(["--version","login --status"]),"Signed-out CLI attempted usage");
        Check((await Selected("1.5.28",0,false)).Quota.Status=="ok"&&commands.SequenceEqual(["--version","login --status","usage --json"]),"Configured CLI did not collect");
        Check((await Selected("1.5.27",0,false)).Configuration==ProviderConfigurationStatus.Unconfirmed&&commands.SequenceEqual(["--version"]),"Unconfirmed older CLI attempted new usage");
        Check((await Selected("1.5.27",0,true)).Quota.Status=="ok"&&commands.SequenceEqual(["--version","usage --json"]),"Old explicit Google opt-in lost or badge fabricated");
        Console.WriteLine("ANTIGRAVITY_QUOTA_SELF_TEST_OK synthetic: grouped percent/count, zero/unknown, disabled, reset, stale, version, sign-in failure, data minimization; no CLI/network");
    }
}
