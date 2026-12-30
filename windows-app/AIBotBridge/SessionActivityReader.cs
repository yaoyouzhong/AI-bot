namespace AIBotBridge;

internal static class SessionActivityReader
{
    private static readonly CodexLifecycleTracker CodexLifecycle = new();
    private static readonly Tab5CodexDesktop Desktop=new();
    internal static readonly Tab5LiveActivity LiveActivity=new(Desktop.ReadActivityAsync);
    private static readonly LocalUsageReader Usage = new();
    internal static readonly ActivitySignals Signals = new();
    private static IReadOnlyDictionary<string, LocalProviderUsage> _usage = new Dictionary<string, LocalProviderUsage>();
    private static long _nextUsageScan;
    private static readonly BackgroundActivityCache Cache = new(Scan);

    private static readonly Lazy<GeminiDesktop> Gemini=new(()=>GeminiDesktop.Local);
    private static readonly GeminiSampler FastGemini=new(
        ()=>Gemini.Value.Capture(DateTimeOffset.UtcNow),focus=>Gemini.Value.FocusChanged(focus));
    private static ActivitySample Scan()
    {
        var home = AppPaths.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var codex = CodexLifecycle.Capture(Path.Combine(home, ".codex", "sessions"));
        if(codex.State!="offline" && Tab5CodexCatalog.RecentScan() is {} catalog)
            LiveActivity.Refresh(catalog,CancellationToken.None);
        if (Environment.TickCount64 >= _nextUsageScan)
        {
            _usage = Usage.Capture(Path.Combine(home, ".claude", "projects"), Path.Combine(home, ".codex", "sessions"));
            _nextUsageScan = Environment.TickCount64 + 5000;
        }
        long? claudeIdleAt = ClaudeNativeTerminal.AllLiveSessionsIdle() ? Environment.TickCount64 : null;
        return new(codex, _usage, claudeIdleAt, null,
            CodexLifecycleTracker.ClientRunning("claude"));
    }

    internal static object Diagnostics() => Cache.Diagnostics();
    internal static IReadOnlyList<CodexLifecycleTracker.TaskActivity> TaskActivities=>CodexLifecycle.TaskActivities;
    internal static Task WaitForInitialScanAsync() =>
        Task.WhenAll(Cache.WaitForInitialScanAsync(),FastGemini.Initialize());

    internal static StatusSnapshot Capture() => Capture(Cache) with {Gemini=FastGemini.Read()};

    internal static StatusSnapshot Capture(BackgroundActivityCache cache)
    {
        var now = DateTimeOffset.Now;
        var sample = cache.Read();
        var usage = sample.Usage;
        var activity = usage.GetValueOrDefault("claude");
        long? age = activity is null ? null : Math.Max(0, now.ToUnixTimeSeconds() - activity.LastActivity);
        bool terminalIdle = sample.ClaudeIdleObservedAt is long observed && Environment.TickCount64 - observed is >= 0 and <= 15000;
        var claude = new ToolState(ClaudeState(sample.ClaudeRunning,terminalIdle,age),
            age, TokensToday: activity?.TokensToday ?? 0);
        var domestic = Domestic(now, usage);
        return new StatusSnapshot(
            Version: 1,
            Time: now.ToString("HH:mm:ss"),
            EpochUtc: now.ToUnixTimeSeconds(),
            UtcOffsetSeconds: (int)now.Offset.TotalSeconds,
            CapturedAt: now,
            Codex: MergeCodex(Signals.Apply("codex",sample.Codex with { TokensToday=usage.GetValueOrDefault("codex")?.TokensToday??0 }),CodexLifecycle.TaskActivities,LiveActivity.Fresh()),
            Claude: domestic.State != "offline" ? claude : Signals.Apply("claude",claude),
            DomesticActivity: domestic, Gemini: sample.Gemini);
    }
    internal static string ClaudeState(bool? running,bool terminalIdle,long? age) =>
        terminalIdle?"idle":running==false?"offline":age is >=0 and <90?"working":
        running==true||age is <=900?"idle":"offline";

    internal static ToolState MergeCodex(ToolState raw,IReadOnlyList<CodexLifecycleTracker.TaskActivity> logs,IReadOnlyList<CodexLifecycleTracker.TaskActivity> live)
    {
        if(raw.State=="offline")return raw;
        var tasks=logs.GroupBy(t=>t.Id).ToDictionary(g=>g.Key,g=>g.MaxBy(t=>t.UpdatedAt)!);
        foreach(var task in live.Where(t=>t.State is "working" or "waiting" or "idle"))tasks[task.Id]=task;
        if(tasks.Values.Any(t=>t.State=="working"))return raw with {State="working",AgeSeconds=0,NeedsInput=raw.NeedsInput||tasks.Values.Any(t=>t.State=="waiting")};
        if(tasks.Values.Any(t=>t.State=="waiting"))return raw with {State="working",AgeSeconds=0,NeedsInput=true};
        // An explicit live completion supersedes the same turn's buffered working log.
        if(live.Count>0&&tasks.Count>0&&tasks.Values.All(t=>t.State=="idle"))return raw with {State="idle",NeedsInput=false};
        return raw;
    }
    private static DomesticActivitySnapshot Domestic(DateTimeOffset now, IReadOnlyDictionary<string, LocalProviderUsage> usage)
    {
        var values=usage.Where(p=>p.Key is not ("claude" or "codex")).ToDictionary();
        var latest=values.OrderByDescending(p=>p.Value.LastActivity).FirstOrDefault();
        long age=latest.Value is null?long.MaxValue:Math.Max(0,now.ToUnixTimeSeconds()-latest.Value.LastActivity);
        var state=Signals.Apply("claude",new(age<90?"working":age<=900?"idle":"offline",age));
        return new(latest.Key??"",age<=900?state.State:"offline",age<=900&&state.NeedsInput,values);
    }

}

// Read() never touches disk. One background owner for the stateful Gemini scanner.
// During a single identified turn, probe only that file. Keep periodic index checks
// for idle transitions, permissions and other sessions even when the file is quiet.
internal sealed class GeminiSampler(Func<ToolState> capture,Func<GeminiDesktop.Focus,bool> changed)
{
    private readonly TaskCompletionSource first=new(TaskCreationOptions.RunContinuationsAsynchronously);
    private long next,full;
    private int scanning,follow;
    private ToolState? latest;
    internal Task Initialize(){Read();return first.Task.WaitAsync(TimeSpan.FromSeconds(30));}
    internal ToolState? Read(){
        if(Environment.TickCount64>=Volatile.Read(ref next) &&
           Interlocked.CompareExchange(ref scanning,1,0)==0)_=Task.Run(Scan);
        return Volatile.Read(ref latest);
    }
    private void Scan(){
        try{
            var active=latest?.GeminiFocus;
            bool dirty=active!=null && changed(active);
            if(!dirty && follow==0 && Environment.TickCount64<full)return;
            var result=capture();
            Volatile.Write(ref latest,result);
            full=Environment.TickCount64+5000;
            // A complete row can arrive just before the status switches to idle.
            // At most one extra index pass per changed file sample.
            follow=dirty && result.GeminiFocus!=null ? 1 : 0;
        }catch(Exception){
            follow=0;
            Volatile.Write(ref latest,null);
            full=0;
        }finally{
            Volatile.Write(ref next,Environment.TickCount64+(latest?.GeminiFocus==null?5000:1000));
            Volatile.Write(ref scanning,0);
            first.TrySetResult();
        }
    }
}
