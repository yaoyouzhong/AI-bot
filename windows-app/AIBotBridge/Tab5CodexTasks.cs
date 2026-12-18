using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AIBotBridge;

internal sealed record Tab5CodexTask(string Id, string Title, string Folder, long UpdatedAt, string ProjectId = "", int ProjectOrder = int.MaxValue) {
    public bool Pinned { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public string? State {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public string? CompanionState {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public string? WaitingKind {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public string? Outcome {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public string? TurnId {get;init;}
    [System.Text.Json.Serialization.JsonIgnore] public string IdentityTitle { get; init; } = Title;
}
internal sealed record Tab5SavedProject(string Id, string Name, string Root, int Order = 0);

// The desktop catalog is only an index. Writes go through its live desktop owner.
internal static partial class Tab5CodexCatalog
{
    internal static string HomePath => Environment.GetEnvironmentVariable("CODEX_HOME") is { Length: > 0 } home ? home :
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
    private const string Sql = "SELECT thread_id,display_title,cwd,source_updated_at FROM local_thread_catalog WHERE host_id='local' AND COALESCE(missing_candidate,0)=0 AND thread_id IS NOT NULL AND display_title IS NOT NULL ORDER BY source_updated_at DESC LIMIT 512";
    private const string ProjectsSql = "SELECT p.id,p.name,r.path FROM projects p JOIN project_roots r ON r.project_id=p.id ORDER BY p.position,r.position";
    internal static IReadOnlyList<Tab5CodexTask> Recent()=>ReadCatalog(false);
    private static readonly BackgroundCodexCatalog Display = new(() => TryReadCatalog(false), DisplayStamps);
    internal static IReadOnlyList<Tab5CodexTask>? RecentScan() => Display.Get();
    private static long[] DisplayStamps()
    {
        string home = HomePath;
        string database = CatalogPath(home), state = Path.Combine(home, "state_5.sqlite");
        string[] paths = [database, database + "-wal", state, state + "-wal", Path.Combine(home, ".codex-global-state.json")];
        var stamps = new long[paths.Length * 2 + 1];
        stamps[^1] = Path.GetFileName(database) == "codex.db" ? 1 : 0;
        for (int i = 0; i < paths.Length; i++)
        {
            var file = new FileInfo(paths[i]);
            stamps[2 * i] = file.LastWriteTimeUtc.Ticks;
            stamps[2 * i + 1] = file.Exists ? file.Length : -1;
        }
        return stamps;
    }
    internal static IReadOnlyList<Tab5CodexTask> ConfirmationCatalog()=>ReadCatalog(true);
    internal static Tab5CodexTask WithDisplayTitle(Tab5CodexTask task) {
        string title=new(task.IdentityTitle.Select(c=>char.IsControl(c)?' ':c).ToArray());
        int length=Math.Min(title.Length,60);
        if(length<title.Length&&char.IsHighSurrogate(title[length-1]))length--;
        return task with {Title=title[..length]};
    }
    internal static string CatalogPath(string home) {
        string current=Path.Combine(home,"sqlite","codex.db");
        try{File.GetAttributes(current);return current;}
        catch(Exception ex) when(ex is FileNotFoundException or DirectoryNotFoundException){return Path.Combine(home,"sqlite","codex-dev.db");}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){return current;}
    }
    private static readonly object ActivityGate=new();
    private static readonly Dictionary<string,long> ExplicitActivity=[];
    internal static void Touch(string task) {
        if(!Guid.TryParse(task,out _))return;
        lock(ActivityGate) {
            long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            foreach(var old in ExplicitActivity.Where(p=>now-p.Value>86400).ToArray())ExplicitActivity.Remove(old.Key);
            if(ExplicitActivity.Count>=256&&!ExplicitActivity.ContainsKey(task))ExplicitActivity.Remove(ExplicitActivity.MinBy(p=>p.Value).Key);
            ExplicitActivity[task]=now;
        }
        Display.Invalidate();
    }
    internal static IReadOnlyList<Tab5CodexTask> ReadCatalog(bool confirmation,string? catalogPath=null,
        IReadOnlyList<Tab5SavedProject>? savedProjects=null,IReadOnlyDictionary<string,Activity>? activity=null,
        IReadOnlyDictionary<string,string>? projectAssignments=null)
        =>TryReadCatalog(confirmation,catalogPath,savedProjects,activity,projectAssignments)??[];

    internal static IReadOnlyList<Tab5CodexTask>? TryReadCatalog(bool confirmation,string? catalogPath=null,
        IReadOnlyList<Tab5SavedProject>? savedProjects=null,IReadOnlyDictionary<string,Activity>? activity=null,
        IReadOnlyDictionary<string,string>? projectAssignments=null)
    {
        var projects=savedProjects??ReadSavedProjects();
        if(projects is null&&!confirmation)return null;
        if(projects?.Count==0&&!confirmation)return [];
        var matcher=confirmation?null:new ProjectMatcher(projects??[]);
        var path = catalogPath??CatalogPath(HomePath);
        if (!File.Exists(path)) return null;
        var observed=confirmation?null:activity??LocalActivity();
        if(!confirmation&&catalogPath is null)projectAssignments??=Tab5CodexProjectAssignments.Read(HomePath);
        nint db = 0, statement = 0;
        var tasks = new List<Tab5CodexTask>();
        try
        {
            if (sqlite3_open_v2(path, out db, 1, 0) != 0) return null;
            sqlite3_busy_timeout(db, 100);
            // Confirmation must also see duplicate titles outside the device's
            // project and recent-task limits; it never serializes this full list.
            string query=confirmation?Sql.Replace(" LIMIT 512","").Replace("host_id='local' AND ",""):Sql;
            bool hasProject=!confirmation&&sqlite3_prepare_v2(db,query.Replace(" FROM local_thread_catalog",",project_id FROM local_thread_catalog"),-1,out statement,0)==0;
            if(!hasProject&&sqlite3_prepare_v2(db,query,-1,out statement,0)!=0)return null;
            int step;
            while ((step=sqlite3_step(statement)) == 100)
            {
                string id = Column(statement, 0), title = Column(statement, 1), folder = Column(statement, 2);
                if (!Guid.TryParse(id, out _) || string.IsNullOrWhiteSpace(title)) continue;
                var stateProject=matcher?.Assigned(observed?.GetValueOrDefault(id)?.ProjectId);
                var desktopProject=matcher?.Assigned(hasProject?Column(statement,4):null)
                    ??matcher?.Assigned(projectAssignments?.GetValueOrDefault(id));
                // A thread started by an isolated clone can inherit a project ID in
                // App Server state without joining that project in the desktop catalog.
                if(stateProject is not null&&desktopProject is null&&!matcher!.HasWorkspaceMembership(folder))
                    stateProject=null;
                var project=stateProject??desktopProject??matcher?.Match(folder);
                if(project is null&&!confirmation)continue;
                tasks.Add(WithDisplayTitle(new(id,title,project?.Name??"",
                    (long)sqlite3_column_double(statement,3),project?.Id??"",project?.Order??int.MaxValue)));
            }
            if(step!=101)return null; // A partial catalog cannot prove title uniqueness.
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or IOException or UnauthorizedAccessException) { return null; }
        finally { if (statement != 0) sqlite3_finalize(statement); if (db != 0) sqlite3_close(db); }
        if(confirmation)return tasks; // Identity checks include archived and non-local duplicates.
        var reconciled=ReconcileActivity(tasks,observed!);
        if(activity is null)lock(ActivityGate)reconciled=reconciled.Select(t=>ExplicitActivity.TryGetValue(t.Id,out var at)?t with {UpdatedAt=Math.Max(t.UpdatedAt,at)}:t).ToArray();
        return SelectRecent(reconciled);
    }
    internal sealed record Activity(long UpdatedAt,bool Archived,string ProjectId="");
    internal static IReadOnlyList<Tab5CodexTask> ReconcileActivity(IReadOnlyList<Tab5CodexTask> tasks,IReadOnlyDictionary<string,Activity> activity)=>
        tasks.Where(t=>!activity.TryGetValue(t.Id,out var seen)||!seen.Archived)
            .Select(t=>activity.TryGetValue(t.Id,out var seen)?t with {UpdatedAt=Math.Max(t.UpdatedAt,seen.UpdatedAt)}:t).ToArray();
    private static IReadOnlyDictionary<string,Activity> LocalActivity() {
        // The desktop index may lag behind local activity and project moves.
        // Join by its known local IDs so internal agent tasks stay out of the list.
        var result=new Dictionary<string,Activity>();nint db=0,statement=0;
        try {
            if(sqlite3_open_v2(Path.Combine(HomePath,"state_5.sqlite"),out db,1,0)!=0)return result;
            sqlite3_busy_timeout(db,100);
            const string sql="SELECT id,updated_at,archived FROM threads ORDER BY updated_at DESC LIMIT 512";
            bool hasProject=sqlite3_prepare_v2(db,sql.Replace(" FROM threads",",project_id FROM threads"),-1,out statement,0)==0;
            if(!hasProject&&sqlite3_prepare_v2(db,sql,-1,out statement,0)!=0)return result;
            while(sqlite3_step(statement)==100) {
                string id=Column(statement,0);if(!Guid.TryParse(id,out _))continue;
                result[id]=new((long)sqlite3_column_double(statement,1),sqlite3_column_double(statement,2)!=0,hasProject?Column(statement,3):"");
            }
        }catch(Exception ex) when(ex is DllNotFoundException or EntryPointNotFoundException or IOException or UnauthorizedAccessException) {return result;}
        finally {if(statement!=0)sqlite3_finalize(statement);if(db!=0)sqlite3_close(db);}
        return result;
    }
    private static IReadOnlyList<Tab5SavedProject>? ReadSavedProjects()
    {
        var path=Path.Combine(HomePath,"state_5.sqlite");
        if(!File.Exists(path))return null;
        nint db=0,statement=0;
        var projects=new List<Tab5SavedProject>();
        try {
            if(sqlite3_open_v2(path,out db,1,0)!=0)return null;
            sqlite3_busy_timeout(db,100);
            if(sqlite3_prepare_v2(db,ProjectsSql,-1,out statement,0)!=0)return null;
            int step;
            while((step=sqlite3_step(statement))==100) {
                string id=Column(statement,0),name=Column(statement,1),root=Column(statement,2);
                if(!Guid.TryParse(id,out var projectId)||string.IsNullOrWhiteSpace(name)||string.IsNullOrWhiteSpace(root))continue;
                try { root=NormalizePath(root); } catch(Exception ex) when(ex is ArgumentException or NotSupportedException or PathTooLongException) {continue;}
                if(name=="m5stack TAB5")name="M5Stack TAB5";
                name=new string(name.Select(c=>char.IsControl(c)?' ':c).ToArray());
                string key=Tab5GitProject.Id(projectId.ToString());
                projects.Add(new(key,name,root,string.Equals(name,"Work",StringComparison.OrdinalIgnoreCase)?-1:projects.Count));
            }
            if(step!=101)return null;
        }
        catch(Exception ex) when(ex is DllNotFoundException or EntryPointNotFoundException or IOException or UnauthorizedAccessException) {return null;}
        finally {if(statement!=0)sqlite3_finalize(statement);if(db!=0)sqlite3_close(db);}
        return projects;
    }
    internal static Tab5SavedProject? MatchProject(string cwd,IReadOnlyList<Tab5SavedProject> projects)=>new ProjectMatcher(projects).Match(cwd);
    private static string NormalizePath(string path)=>Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    private sealed class ProjectMatcher
    {
        private static readonly StringComparer Paths=StringComparer.OrdinalIgnoreCase;
        private readonly string _codexWorktreePrefix=NormalizePath(Path.Combine(HomePath,"worktrees"))+Path.DirectorySeparatorChar;
        private readonly Dictionary<string,Tab5SavedProject> _roots=new(Paths),_repositories=new(Paths);
        private readonly Dictionary<string,Tab5SavedProject> _projectIds=new(StringComparer.Ordinal);
        private readonly Dictionary<string,Tab5SavedProject?> _matches=new(Paths);
        internal ProjectMatcher(IReadOnlyList<Tab5SavedProject> projects)
        {
            var ids=new HashSet<string>();
            var groups=projects.Select(p=>(Project:p,Common:Tab5GitProject.CommonDirectory(p.Root)))
                .GroupBy(p=>p.Common??p.Project.Root,Paths);
            var canonical=groups.Select(g=>{
                var main=g.FirstOrDefault(p=>Paths.Equals(p.Common,Path.Combine(p.Project.Root,".git")));
                var chosen=main.Project??g.First().Project;
                if(!ids.Add(chosen.Id))chosen=chosen with {Id=Tab5GitProject.Id(chosen.Id+":"+chosen.Root.ToUpperInvariant())};
                return (Project:chosen,Group:g,Common:g.First().Common);
            }).ToArray();
            var duplicate=canonical.GroupBy(c=>c.Project.Name,Paths).Where(g=>g.Count()>1).Select(g=>g.Key).ToHashSet(Paths);
            var seen=new HashSet<string>(Paths);
            foreach(var (p,group,common) in canonical) {
                var name=duplicate.Contains(p.Name)?Path.GetFileName(Path.GetDirectoryName(p.Root))+"/"+p.Name:p.Name;
                if(!seen.Add(name))name+=" · "+p.Id[..Math.Min(6,p.Id.Length)];
                var display=p with {Name=name};
                foreach(var member in group) {
                    _roots[member.Project.Root]=display;
                    _projectIds.TryAdd(member.Project.Id,display);
                }
                if(common is not null)_repositories[common]=display;
            }
        }
        internal Tab5SavedProject? Assigned(string? id)=>Guid.TryParse(id,out var project)?_projectIds.GetValueOrDefault(Tab5GitProject.Id(project.ToString())):null;
        internal bool HasWorkspaceMembership(string cwd)
        {
            if(!Path.IsPathFullyQualified(cwd))return false;
            string folder;
            try{folder=NormalizePath(cwd);}catch(Exception e) when(e is ArgumentException or IOException or NotSupportedException){return false;}
            return folder.StartsWith(_codexWorktreePrefix,StringComparison.OrdinalIgnoreCase)||Match(folder) is not null;
        }
        internal Tab5SavedProject? Match(string cwd)
        {
            if(!Path.IsPathFullyQualified(cwd))return null;
            string folder;
            try{folder=NormalizePath(cwd);}catch(Exception e) when(e is ArgumentException or IOException or NotSupportedException){return null;}
            if(_matches.TryGetValue(folder,out var found))return found;
            for(string? path=folder;path is not null;path=Path.GetDirectoryName(path)) {
                if(_roots.TryGetValue(path,out found))
                    return _matches[folder]=Paths.Equals(path,folder)||found.Order!=-1?found:null;
                if(_repositories.Count>0&&Tab5GitProject.CommonDirectory(path) is {} common) {
                    if(_repositories.TryGetValue(common,out found))return _matches[folder]=found;
                    break; // A separate, known repository never inherits a parent's identity.
                }
            }
            return _matches[folder]=null;
        }
    }
    internal const int PageSize=8, ProjectSlots=24, MaxTasks=80;
    internal static IReadOnlyList<Tab5CodexTask> SelectRecent(IReadOnlyList<Tab5CodexTask> tasks)
    {
        // Give each project a place in the frame before adding older sessions.
        // A bounded catalog fits the existing TAB5 status packet on all links.
        var groups = tasks.GroupBy(t => t.ProjectId).OrderByDescending(g => g.Max(t => t.UpdatedAt))
            .ThenBy(g => g.Min(t => t.ProjectOrder))
            .Take(ProjectSlots).Select(g => g.OrderByDescending(t => t.UpdatedAt).Take(64).ToArray()).ToArray();
        var selected = new List<Tab5CodexTask>();
        int spare=ProjectSlots-groups.Length;
        var counts=new int[groups.Length];
        for(int session=0;session<64&&selected.Count<MaxTasks;session++)
            for(int i=0;i<groups.Length&&selected.Count<MaxTasks;i++) {
                if(session>=groups[i].Length||counts[i]!=session)continue;
                if(session>0&&session%PageSize==0) {if(spare==0)continue;spare--;}
                selected.Add(groups[i][session]);counts[i]++;
            }
        return selected.OrderByDescending(t => t.UpdatedAt).ToArray();
    }
    internal static string? RolloutPath(string id) {
        if(!Guid.TryParse(id,out var guid))return null;
        nint db=0,statement=0;
        try {
            if(sqlite3_open_v2(Path.Combine(HomePath,"state_5.sqlite"),out db,1,0)!=0)return null;
            sqlite3_busy_timeout(db,100);
            string sql=$"SELECT rollout_path FROM threads WHERE id='{guid:D}' LIMIT 1";
            if(sqlite3_prepare_v2(db,sql,-1,out statement,0)!=0||sqlite3_step(statement)!=100)return null;
            return Column(statement,0);
        }catch(Exception ex) when(ex is DllNotFoundException or EntryPointNotFoundException or IOException or UnauthorizedAccessException){return null;}
        finally{if(statement!=0)sqlite3_finalize(statement);if(db!=0)sqlite3_close(db);}
    }
    internal static long DesktopLaunchTime() {
        long launch=0;
        var desktopProcesses=Process.GetProcessesByName("Codex").Concat(Process.GetProcessesByName("ChatGPT"));
        foreach(var process in desktopProcesses)using(process) {
            try {
                // A CLI process alone does not prove that the desktop is running.
                if(process.MainWindowHandle!=0&&ForegroundObserver.IsCodex(process))
                    launch=Math.Max(launch,new DateTimeOffset(process.StartTime).ToUnixTimeSeconds());
            }catch(Exception ex) when(ex is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException) {}
        }
        return launch;
    }

    // The rollout may be buffered, and the read-only App Server can label an
    // unfinished turn as interrupted. Use only the exact persisted root turn,
    // from this desktop lifetime, with evidence of an active Windows writer.
    internal static string? ReadLocalDisplayActivity(string home,string task,long launch,long now) {
        if(!Guid.TryParseExact(task,"D",out var id)||launch<=0||launch>now)return null;
        nint db=0,statement=0;
        try {
            var path=Path.Combine(home,"thread_history_1.sqlite");
            if(!File.Exists(path)||sqlite3_open_v2(path,out db,1,0)!=0)return null;
            sqlite3_busy_timeout(db,100);
            string query=$"SELECT status,started_at,completed_at FROM thread_turns WHERE thread_id='{id:D}' AND root_turn_id=turn_id ORDER BY rollout_ordinal DESC LIMIT 1";
            if(sqlite3_prepare_v2(db,query,-1,out statement,0)!=0||sqlite3_step(statement)!=100)return null;
            string status=Column(statement,0),end=Column(statement,2);
            if(!long.TryParse(Column(statement,1),out long start)||start<launch||start>now)return null;
            string? result=status=="inProgress"&&end.Length==0?"working":
                (status is "completed" or "interrupted" or "failed")&&long.TryParse(end,out long completed)&&completed>=start&&completed<=now?"idle":null;
            if(result is null)return null;
            var directory=Path.Combine(home,"thread-writer-locks");
            var writer=Path.Combine(directory,id.ToString("D")+".lock");
            return CodexLifecycleTracker.HasActiveWriter(directory,writer)?result:null;
        }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or DllNotFoundException or EntryPointNotFoundException) {return null;}
        finally{if(statement!=0)sqlite3_finalize(statement);if(db!=0)sqlite3_close(db);}
    }

    private static string Column(nint statement, int index)
    {
        int length = sqlite3_column_bytes(statement, index);
        return length is > 0 and <= 65536 ? Marshal.PtrToStringUTF8(sqlite3_column_text(statement, index), length) ?? "" : "";
    }
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_open_v2([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out nint db, int flags, nint vfs);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_busy_timeout(nint db, int ms);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_prepare_v2(nint db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, int length, out nint statement, nint tail);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_step(nint statement);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern nint sqlite3_column_text(nint statement, int column);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_column_bytes(nint statement, int column);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern double sqlite3_column_double(nint statement, int column);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_finalize(nint statement);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_close(nint db);
}

internal sealed class Tab5CodexTasks : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private Process? _server;
    private StreamWriter? _input;
    private sealed record PendingCall(StreamWriter Writer,TaskCompletionSource<JsonElement> Completion);
    private readonly ConcurrentDictionary<int, PendingCall> _pending = new();
    private readonly ConcurrentDictionary<string, string> _receipts = new();
    private readonly ConcurrentDictionary<string, string> _responses = new();
    private readonly ConcurrentDictionary<string, string> _readyReplies = new();
    private readonly Tab5CodexReadState _readState=new();
    private readonly Dictionary<string, string> _terminalStates = new();
    private readonly Dictionary<string, string> _responseTurns = new();
    private readonly object _receiptLock = new();
    private readonly Dictionary<string,string> _activeTurns = new();
    private readonly Dictionary<string,(string TurnId,string Receipt,string? Response,string Status)> _earlyCompletions = new();
    private readonly Dictionary<string,string> _earlyInteractions = new();
    private string? _sendingTask;
    private string? _viewedTask;
    private readonly Dictionary<string,string> _historyPaths=new();
    private readonly Tab5CodexActivity _activity=new();
    private readonly Tab5StoredReplies _storedReplies=new();
    private sealed record ReadReceipt(string Device,string Task,string Turn,Tab5CodexReadState.Identity Identity,long Expires);
    private readonly Dictionary<string,ReadReceipt> _readReceipts=new();
    private readonly Func<string,string?> _rolloutPath=Tab5CodexCatalog.RolloutPath;
    private readonly string _historyHome=Tab5CodexCatalog.HomePath;
    private readonly Func<string,string,int,CancellationToken,Task<Tab5CodexDesktop.State?>>? _readAppServer;
    private long _nextDesktopReplyProbe;
    internal string ReadDiagnostic {get;private set;}="尚无历史读取";
    internal static Tab5CodexDesktop.State StoredState(Tab5StoredReplies.Selection local) {
        JsonElement Turn(string id,string status)=>JsonSerializer.SerializeToElement(new {turnId=id,status});
        return new("notLoaded","",Turn(local.Page.TurnId,local.Page.State),false) {
            LatestTurn=Turn(local.LatestId,local.LatestState),IsHistory=local.Page.TurnId!=local.LatestId,
            HasPrevious=local.HasPrevious,HasNext=local.HasNext,PreviousTurnId=local.PreviousTurnId,NextTurnId=local.NextTurnId};
    }
    private Tab5ActivityPage? _view;
    private bool _viewHistory,_viewPrevious,_viewNext;
    private int _nextId;
    private readonly Func<string, object, CancellationToken, Task<JsonElement>> _call;
    private readonly Func<CancellationToken, Task> _connect;
    private readonly Func<IReadOnlyList<Tab5CodexTask>> _catalog;
    private readonly Func<IReadOnlyList<Tab5CodexTask>?> _displayScan;
    private readonly Tab5CatalogDisplay<Tab5CodexTask> _displayCatalog=new();
    private readonly Tab5CodexDesktop? _desktop;
    private readonly Tab5LiveActivity? _liveActivity;
    private readonly Tab5CodexJournal? _journal;
    private readonly Tab5CodexImages _images;
    private object? _draftView,_control;
    private readonly SemaphoreSlim _submitGate=new(1,1);
    private readonly CancellationTokenSource _lifetime=new();
    private int _preparingReceiptTransport;

    internal void PrepareReceiptTransport() {
        if(_desktop is null||AppPaths.IsPublicSelfTest||_lifetime.IsCancellationRequested
            ||Interlocked.CompareExchange(ref _preparingReceiptTransport,1,0)!=0)return;
        var lifetime=_lifetime.Token;
        _=Task.Run(async ()=> {
            try {
                using var deadline=CancellationTokenSource.CreateLinkedTokenSource(lifetime);
                deadline.CancelAfter(2000);
                await Tab5CodexDeliveryReceipt.PrepareTransportAsync(deadline.Token);
            } catch(OperationCanceledException) { }
            finally {Interlocked.Exchange(ref _preparingReceiptTransport,0);}
        });
    }

    private readonly Tab5CloudActivity? _cloudActivity;
    internal Tab5CloudSummary? CloudSnapshot(bool enabled) => _cloudActivity?.Snapshot(enabled, _lifetime.Token);
    internal Tab5CodexTasks() : this(new Tab5CodexDesktop(),Tab5CodexCatalog.Recent,new Tab5CodexJournal(),liveActivity:SessionActivityReader.LiveActivity,displayScan:Tab5CodexCatalog.RecentScan) {
        _readAppServer=ReadAppServerPageAsync;
        if (!AppPaths.IsPublicSelfTest) _cloudActivity = new(InstalledCodexExecutable);
    }
    internal Tab5CodexTasks(Tab5CodexDesktop desktop,Func<IReadOnlyList<Tab5CodexTask>> catalog,Tab5CodexJournal? journal=null,Tab5CodexImages? images=null,Func<string,string?>? rolloutPath=null,string? historyHome=null,Tab5LiveActivity? liveActivity=null,Func<IReadOnlyList<Tab5CodexTask>?>? displayScan=null,Func<string,string,int,CancellationToken,Task<Tab5CodexDesktop.State?>>? readAppServer=null)
    {
        _desktop=desktop;_liveActivity=liveActivity??new(desktop.ReadActivityAsync);_call=CallAsync;_connect=EnsureServerAsync;_catalog=catalog;_displayScan=displayScan??catalog;_journal=journal;_images=images??new();
        _rolloutPath=rolloutPath??Tab5CodexCatalog.RolloutPath;_historyHome=historyHome??Tab5CodexCatalog.HomePath;
        _readAppServer=readAppServer;
        foreach(var record in journal?.Accepted()??[]) {
            _activeTurns[record.TaskId]=record.TurnId;_receipts[record.TaskId]="已发送 · 恢复动态";
        }
        foreach(var entry in _activeTurns)_=WatchDesktopAsync(entry.Key,entry.Value,_lifetime.Token);
    }
    // Allows protocol failures to be tested without sending a real Codex turn.
    internal Tab5CodexTasks(Func<string,object,CancellationToken,Task<JsonElement>> call, Func<IReadOnlyList<Tab5CodexTask>> catalog,Tab5CodexReadState? readState=null)
    { _call=call; _connect=_=>Task.CompletedTask; _catalog=catalog;_displayScan=catalog;_images=new();_readState=readState??new(()=>null); }

    internal object Snapshot()=>SnapshotLimited(80);
    internal static Tab5CodexTask? SelectOverview(IEnumerable<Tab5CodexTask> catalog,IReadOnlyDictionary<string,CodexLifecycleTracker.TaskActivity> activity)=>
        catalog.OrderByDescending(t=>CodexCompanionActivity.Priority(activity.GetValueOrDefault(t.Id)))
            .ThenByDescending(t=>Math.Max(t.UpdatedAt,activity.GetValueOrDefault(t.Id)?.UpdatedAt??0)).FirstOrDefault();
    internal object SnapshotLimited(int taskLimit)=>CaptureProjection(taskLimit)(taskLimit);
    // Capture disk/catalog and read state once; size retries only project this sample.
    internal Func<int,object> CaptureProjection(int maximumTasks)
    {
        var (catalog,fresh) = _displayCatalog.Observe(_displayScan());
        var activity=SessionActivityReader.TaskActivities.GroupBy(a=>a.Id).ToDictionary(g=>g.Key,g=>g.MaxBy(a=>a.UpdatedAt)!);
        if(fresh)_liveActivity?.Refresh(catalog,_lifetime.Token);
        _liveActivity?.ApplyProjection(activity);
        // Publish completed turn identities from both desktop IPC and root logs.
        // Device reads and desktop reads both acknowledge the exact turn.
        foreach(var task in catalog)if(activity.TryGetValue(task.Id,out var state)&&state.ReplyReady)
            _readyReplies[task.Id]=state.TurnId;
        // The overview is independent from a task pinned by the reply reader.
        var overview=SelectOverview(catalog,activity);
        string? viewed;Tab5ActivityPage? view;Dictionary<string,string> responses,ready;bool viewHistory,viewPrevious,viewNext;
        lock(_receiptLock) {
            viewed=_viewedTask;view=_view;viewHistory=_viewHistory;viewPrevious=_viewPrevious;viewNext=_viewNext;
            responses=_responses.ToArray().ToDictionary(p=>p.Key,p=>p.Value);
            ready=_readyReplies.ToArray().ToDictionary(p=>p.Key,p=>p.Value);
        }
        var read=_readState.Synchronize(ready);
        var unread=new Dictionary<string,string>(_readState.Unread);
        var receipts=_receipts.ToArray().ToDictionary(p=>p.Key,p=>p.Value);
        var draft=Volatile.Read(ref _draftView);var control=fresh?SelectedControl():null;
        if(view is not null&&viewed is not null)responses[viewed]=view.Text;
        var ranked = Tab5TaskPins.Rank(catalog, overview?.Id, viewed, ready.Keys.ToHashSet()).Take(maximumTasks)
            .Select(task => CodexCompanionActivity.Project(task, activity.GetValueOrDefault(task.Id))).ToArray();
        var overviewTask = overview is null ? null : CodexCompanionActivity.Project(overview, activity.GetValueOrDefault(overview.Id));
        return taskLimit => {
        // Under transport pressure retain each project plus the viewed task first.
        var selected=Tab5TaskPins.ForDisplay(ranked, taskLimit);
        var counts=selected.GroupBy(t=>t.ProjectId).ToDictionary(g=>g.Key,g=>g.Count());
        var positions=new Dictionary<string,int>();
        var tasks=selected.Select(task=>{
            int position=positions.GetValueOrDefault(task.ProjectId);positions[task.ProjectId]=position+1;
            int page=position/Tab5CodexCatalog.PageSize,total=(counts[task.ProjectId]+Tab5CodexCatalog.PageSize-1)/Tab5CodexCatalog.PageSize;
            if (total == 1) return task;
            return task with {
                ProjectId=page==0?task.ProjectId:Tab5GitProject.Id(task.ProjectId+":page:"+page),
                Folder=$"{page+1}/{total} · {task.Folder}"
            };
        }).ToArray();
        var taskIds=tasks.Select(t=>t.Id).ToHashSet();
        var projects = tasks.GroupBy(t => t.ProjectId).OrderByDescending(g => g.Max(t => t.UpdatedAt))
            .ThenBy(g => g.Min(t => t.ProjectOrder))
            .Select(g => new { id = g.Key, name = g.First().Folder }).ToArray();
        return new { projects, tasks, overviewTask, draftView=draft,control,
            replyView=view is null?null:new {taskId=viewed,turnId=view.TurnId,page=view.Page,pageCount=view.PageCount,hasText=view.HasText,history=viewHistory,hasPrevious=viewPrevious,hasNext=viewNext,startedAt=view.StartedAt,startedLabel=view.StartedAt>0?DateTimeOffset.FromUnixTimeSeconds(view.StartedAt).ToLocalTime().ToString("MM-dd HH:mm"):"",state=view.State},
            repliesReady = tasks.Where(t=>ready.ContainsKey(t.Id)).Take(80).ToDictionary(t=>t.Id,t=>ready[t.Id]),
            // Shrinking the catalog must also shrink its per-task maps. Keep
            // the full desktop read state above so expanding it loses no ACKs.
            repliesRead = read.Where(p=>taskIds.Contains(p.Key)).ToDictionary(p=>p.Key,p=>p.Value),
            repliesUnread = unread.Where(p=>taskIds.Contains(p.Key)).ToDictionary(p=>p.Key,p=>p.Value),
            receipts = tasks.Where(t => receipts.ContainsKey(t.Id)).Take(16).ToDictionary(t => t.Id, t => receipts[t.Id]),
            responses = tasks.Where(t => responses.ContainsKey(t.Id)).OrderByDescending(t=>t.Id==viewed).Take(1).ToDictionary(t => t.Id, t => responses[t.Id]) };
        };
    }

    internal Task<(int Status, object Body)> ReadAsync(string taskId,CancellationToken token)=>ReadPageAsync(taskId,-1,token);
    internal async Task<(int Status, object Body)> ReadPageAsync(string taskId,int page,CancellationToken token,string selectedTurn="",int turnOffset=0,bool includeView=false,string device="") {
        if(!Guid.TryParse(taskId,out _))return (400,new {error="invalid_request"});
        if(turnOffset is < -1 or > 1||selectedTurn.Length>0&&!Guid.TryParse(selectedTurn,out _)||turnOffset!=0&&selectedTurn.Length==0)return (400,new {error="invalid_turn"});
        if(page < -1)return (400,new {error="invalid_page"});
        var allowed=_catalog().Select(t=>t.Id).ToHashSet();
        if(!allowed.Contains(taskId))return (404,new {error="task_not_in_recent_catalog"});
        long readStarted=Environment.TickCount64;
        await _gate.WaitAsync(token);
        long readEntered=Environment.TickCount64;
        try {
            if(_desktop is not null) {
                var readIdentity=_desktop.ReadIdentity();
                Tab5CodexDesktop.State? desktopState=null;
                Tab5StoredReplies.Selection? storedSelection=null;
                string source="owner";
                if(!_desktop.CanReadStoredControl&&Environment.TickCount64>=_nextDesktopReplyProbe)try {
                    desktopState=await _desktop.ReadAsync(taskId,token,selectedTurn.Length==0?null:selectedTurn,ensureLoaded:false,turnOffset:turnOffset);
                }catch(TimeoutException) {
                    _nextDesktopReplyProbe=Environment.TickCount64+30000;
                }catch(Exception ex) when(ex is IOException or JsonException or UnauthorizedAccessException||
                    ex is OperationCanceledException&&!token.IsCancellationRequested) { }
                if(desktopState is null) {
                    token.ThrowIfCancellationRequested();
                    source="app-server";
                    if(_readAppServer is not null)desktopState=await _readAppServer(taskId,selectedTurn,turnOffset,token);
                    if(desktopState is null) {
                        source="stored";
                        storedSelection=_storedReplies.Read(_rolloutPath(taskId),_historyHome,selectedTurn,turnOffset,page);
                        if(storedSelection is null) {
                            // A busy turn can have no public reply yet. Never
                            // discard an outstanding wait on a failed read.
                            if(_desktop.CanReadStoredControl) {
                                bool waiting=Volatile.Read(ref _control) is StoredControl {Waiting:true} prior&&prior.TaskId==taskId;
                                Volatile.Write(ref _control,ProbeStoredControl(taskId,waiting));
                            }
                            return(503,new {error="reply_unavailable"});
                        }
                        desktopState=StoredState(storedSelection);
                    }
                }
                bool ownerReply=source=="owner";
                var activityView=storedSelection?.Page??(ownerReply&&desktopState.TurnId.Length>0?_activity.Read(desktopState.Path,Tab5CodexCatalog.HomePath,page,desktopState.TurnId):null);
                var desktopView=Tab5CodexActivity.FromDesktop(desktopState,page);
                // Live snapshots include streamed public text before its completed
                // rollout item is written. Empty log placeholders are not content.
                bool useDesktopView=storedSelection is null&&desktopView.HasText&&
                    (desktopState.Status=="inProgress"||activityView?.HasText!=true);
                if(useDesktopView)activityView=desktopView;
                activityView ??= Tab5CodexActivity.FromDesktop(desktopState,page);
                // The desktop lifecycle owns status; an unrelated CLI rollout
                // may contain an orphan turn or a generic task_complete marker.
                activityView=activityView with {State=desktopState.Status};
                lock(_receiptLock) {
                    _viewHistory=desktopState.IsHistory;_viewPrevious=desktopState.HasPrevious;_viewNext=desktopState.HasNext;
                    _view=activityView;_viewedTask=taskId;_responses[taskId]=activityView.Text;_receipts[taskId]=desktopState.Current.Receipt;
                }
                UpdateControl(taskId,desktopState.Current,stored:!ownerReply);
                var current=desktopState.Current;if(ownerReply)Completed(taskId,current.TurnId,current.Status,FinalResponse(current.Turn));
                if(includeView) {
                    string readReceipt="";
                    if(ownerReply&&device.Length>0&&readIdentity is not null&&_desktop.ReadIdentity()?.Scope==readIdentity.Scope&&
                       !desktopState.IsHistory&&desktopState.TurnId==current.TurnId&&activityView.HasText&&
                       current.Status is "completed" or "interrupted" or "failed") {
                        long now=Environment.TickCount64;
                        foreach(var key in _readReceipts.Where(p=>p.Value.Expires<now).Select(p=>p.Key).ToArray())_readReceipts.Remove(key);
                        readReceipt=_readReceipts.FirstOrDefault(p=>p.Value.Device==device&&p.Value.Task==taskId&&p.Value.Turn==current.TurnId&&p.Value.Identity.Scope==readIdentity.Scope).Key??"";
                        if(readReceipt.Length==0) {
                            if(_readReceipts.Count>=80)_readReceipts.Remove(_readReceipts.MinBy(p=>p.Value.Expires).Key);
                            readReceipt=Guid.NewGuid().ToString();
                        }
                        _readReceipts[readReceipt]=new(device,taskId,current.TurnId,readIdentity,now+300000);
                    }
                    object Payload(Tab5ActivityPage v,Tab5CodexDesktop.State s)=>new {taskId,turnId=s.TurnId,
                        replyView=new {taskId,turnId=s.TurnId,page=v.Page,pageCount=v.PageCount,hasText=v.HasText,
                            readReceipt=s.TurnId==desktopState.TurnId?readReceipt:"",
                            history=s.IsHistory,hasPrevious=s.HasPrevious,hasNext=s.HasNext,
                            previousTurnId=s.PreviousTurnId,nextTurnId=s.NextTurnId,
                            startedLabel=v.StartedAt>0?DateTimeOffset.FromUnixTimeSeconds(v.StartedAt).ToLocalTime().ToString("MM-dd HH:mm"):"",state=s.Status},
                        text=v.Text,receipt=s.Receipt};
                    var neighbors=new List<object>();
                    // Older turns first: trimming must not spend the entire
                    // batch on same-turn pages and discard the next older click.
                    foreach(var nearby in desktopState.NeighborTurns) {
                        if(nearby.Status is not ("completed" or "interrupted" or "failed"))continue;
                        var neighbor=Tab5CodexActivity.FromDesktop(nearby,0);
                        if(neighbor.HasText)neighbors.Add(Payload(neighbor,nearby));
                    }
                    foreach(var nearby in storedSelection?.Neighbors??[]) {
                        if(nearby.Page.HasText)neighbors.Add(Payload(nearby.Page,StoredState(nearby)));
                    }
                    foreach(int adjacent in new[]{activityView.Page-1,activityView.Page+1}) {
                        if(adjacent<0||adjacent>=activityView.PageCount)continue;
                        var neighbor=storedSelection is not null?_storedReplies.Read(_rolloutPath(taskId),_historyHome,desktopState.TurnId,0,adjacent)?.Page:
                            useDesktopView?Tab5CodexActivity.FromDesktop(desktopState,adjacent):_activity.View(adjacent);
                        if(neighbor is null||neighbor.TurnId!=desktopState.TurnId)neighbor=Tab5CodexActivity.FromDesktop(desktopState,adjacent);
                        neighbors.Add(Payload(neighbor,desktopState));
                    }
                    ReadDiagnostic=$"source={source}; direction={turnOffset}; gate={readEntered-readStarted}ms; load={Environment.TickCount64-readEntered}ms; prefetched={neighbors.Count}";
                    return (200,new {status="loaded",taskId,turnId=desktopState.TurnId,
                        replyView=JsonSerializer.SerializeToElement(Payload(activityView,desktopState)).GetProperty("replyView"),
                        text=activityView.Text,receipt=desktopState.Receipt,neighbors});
                }
                return (200,new {status="loaded",taskId,turnId=desktopState.TurnId});
            }
            Tab5ActivityPage? activity=null;
            if(_historyPaths.TryGetValue(taskId,out var knownPath))activity=_activity.Read(knownPath,Tab5CodexCatalog.HomePath,page);
            JsonElement last=default,thread=default;
            if(activity is null) {
            await _connect(token);
            var read=await _call("thread/read",new {threadId=taskId,includeTurns=false},token);
            if(!TryChild(read,"result",out var result)||!TryChild(result,"thread",out thread))
                return (503,new {error="reply_unavailable"});
            if(TryChild(thread,"path",out var historyPath)&&historyPath.ValueKind==JsonValueKind.String) {
                _historyPaths[taskId]=historyPath.GetString()!;
                activity=_activity.Read(historyPath.GetString()!,Tab5CodexCatalog.HomePath,page);
            }
            if(activity is null) {
                read=await Tab5CodexPublicHistory.PopulateAsync(read,taskId,true,_call.Invoke,token);
                thread=read.GetProperty("result").GetProperty("thread");
                var turns=thread.GetProperty("turns");
                last=turns.GetArrayLength()>0?turns[turns.GetArrayLength()-1]:default;
            }
            }
            var response=FinalResponse(last);
            if(response is null&&TryChild(last,"id",out var turnId)&&turnId.ValueKind==JsonValueKind.String&&
               TryChild(thread,"path",out var path)&&path.ValueKind==JsonValueKind.String)
                response=Tab5CodexReplyHistory.Read(path.GetString()!,turnId.GetString()!,Tab5CodexCatalog.HomePath);
            string status=activity?.State??(TryChild(last,"status",out var state)&&state.ValueKind==JsonValueKind.String?state.GetString()!:"");
            string receipt=status switch {"completed"=>"已完成", "inProgress"=>"运行中", "failed"=>"失败", "interrupted"=>"已中断", _=>"暂无回复"};
            if(activity is null&&TryChild(thread,"status",out var threadState)&&TryChild(threadState,"type",out var kind)&&kind.GetString()=="active") {
                receipt="运行中";
                if(TryChild(threadState,"activeFlags",out var flags)&&flags.ValueKind==JsonValueKind.Array&&
                    flags.EnumerateArray().Any(f=>f.ValueKind==JsonValueKind.String&&f.GetString() is "waitingOnApproval" or "waitingOnUserInput"))
                    receipt="等待电脑端确认";
            }
            lock(_receiptLock) {
                // Never label the previous turn's answer as the current turn.
                _responses[taskId]=response??(receipt=="运行中"?"Codex 正在处理，尚无文字回复。":"本轮尚无文字回复。");
                _receipts[taskId]=receipt;
                string completedTurn=activity?.TurnId??(TryChild(last,"id",out var completedId)&&completedId.ValueKind==JsonValueKind.String?completedId.GetString()!:"");
                if(status=="completed"&&(response is {Length:>0}||activity?.HasReply==true)&&
                   _activeTurns.TryGetValue(taskId,out var active)&&active==completedTurn)
                    _readyReplies[taskId]=active;
                Volatile.Write(ref _view,activity);
                Volatile.Write(ref _viewedTask,taskId);
                if(_responses.Count>80)foreach(var key in _responses.Keys.Where(k=>!allowed.Contains(k)))_responses.TryRemove(key,out _);
            }
            return (200,new {status="loaded",taskId});
        }catch(Exception ex) when(ex is TimeoutException or OperationCanceledException or IOException or UnauthorizedAccessException or InvalidOperationException or JsonException or System.ComponentModel.Win32Exception) {
            return (503,new {error="reply_unavailable"});
        }finally{_gate.Release();}
    }

    internal async Task<(int Status,object Body)> ConfirmReadAsync(string device,string taskId,string turn,string receipt,CancellationToken token) {
        if(!Guid.TryParse(taskId,out _)||!Guid.TryParse(turn,out _)||!Guid.TryParse(receipt,out _))return(400,new{error="invalid_read_receipt"});
        await _gate.WaitAsync(token);
        try {
            if(_desktop is null||!_readReceipts.TryGetValue(receipt,out var issued)||issued.Device!=device||issued.Task!=taskId||issued.Turn!=turn||
               issued.Expires<Environment.TickCount64||_desktop.ReadIdentity()?.Scope!=issued.Identity.Scope||!_catalog().Any(t=>t.Id==taskId))
                return(409,new{error="read_receipt_changed"});
            Tab5CodexDesktop.State latest;
            try{latest=await _desktop.ReadAsync(taskId,token);}
            catch(Tab5CodexDesktop.Rejected ex) when(ex.Code=="desktop_owner_unavailable") {
                var local=_storedReplies.Read(_rolloutPath(taskId),_historyHome,"",0,-1);
                if(local is null)return(503,new{error="reply_unavailable"});
                latest=StoredState(local);
            }
            if(latest.TurnId!=turn||latest.Status is not ("completed" or "interrupted" or "failed"))return(409,new{error="turn_changed"});
            if(!await _desktop.MarkReadAsync(taskId,issued.Identity,token))return(503,new{error="desktop_read_unconfirmed"});
            // Keep the bounded receipt for idempotent retry after a lost reply.
            return(200,new{status="read",taskId,turnId=turn});
        }catch(Exception ex) when(ex is IOException or OperationCanceledException) {
            return(503,new{error="desktop_read_unavailable"});
        }finally{_gate.Release();}
    }

    internal async Task<(int Status, object Body)> SubmitAsync(string taskId, string message, CancellationToken token,
        string? requestId=null,string operation="send",string expectedTurn="",string[]? images=null,string device="",Func<bool>? authorized=null)
    {
        images??=[];
        if (!Guid.TryParse(taskId, out _) || message.Length>2000 || Encoding.UTF8.GetByteCount(message) > 2000 ||
            (operation!="interrupt"&&string.IsNullOrWhiteSpace(message)&&images.Length==0)||operation is not ("send" or "steer" or "interrupt")||
            images.Length>Tab5CodexImages.MaxCount||operation=="interrupt"&&images.Length>0||
            requestId is not null&&!Guid.TryParse(requestId,out _)||operation is "steer" or "interrupt"&&!Guid.TryParse(expectedTurn,out _))
            return (400, new { error = "invalid_request" });
        if (!_catalog().Any(t => t.Id == taskId))
            return (404, new { error = "task_not_in_recent_catalog" });
        if(_desktop is not null)return await SubmitDesktopAsync(taskId,message,token,requestId??Guid.NewGuid().ToString(),operation,expectedTurn,images,device,authorized);
        if(images.Length>0)return(503,new{error="desktop_images_unavailable"});
        await _gate.WaitAsync(token);
        bool dispatched=false;
        string stage="connect";long began=Stopwatch.GetTimestamp();
        (int Status,object Body) Rejected(int code,string reason) {
            SetSubmitDiagnostic($"stage={stage} status={code} reason={reason} ms={Stopwatch.GetElapsedTime(began).TotalMilliseconds:F0}");
            return(code,new {error=reason});
        }
        SetSubmitDiagnostic("stage=connect");
        try
        {
            await _connect(token);
            stage="read";SetSubmitDiagnostic("stage=read");
            var read = await Tab5CodexPublicHistory.ReadAsync(taskId,false,_call.Invoke,token);
            if (!TryChild(read,"result",out var current) || !TryChild(current,"thread",out var currentThread) || !CanContinue(currentThread))
                return Rejected(409,"task_busy_or_state_unknown");
            if(TryChild(currentThread,"path",out var currentPath)&&currentPath.ValueKind==JsonValueKind.String&&
               _activity.Read(currentPath.GetString()!,Tab5CodexCatalog.HomePath)?.State=="inProgress")
                return Rejected(409,"task_busy_or_state_unknown");
            stage="resume";SetSubmitDiagnostic("stage=resume");
            var resumed = await _call("thread/resume", new { threadId = taskId, excludeTurns=true }, token);
            if (TryChild(resumed,"error", out _)) return Rejected(503,"task_resume_failed");
            resumed=await Tab5CodexPublicHistory.PopulateAsync(resumed,taskId,false,_call.Invoke,token);
            if (!TryChild(resumed,"result",out current)||!TryChild(current,"thread",out currentThread)||!CanContinue(currentThread))
                return Rejected(409,"task_busy_or_state_unknown");
            token.ThrowIfCancellationRequested();
            // Once dispatch begins, a broken pipe or incomplete response cannot
            // prove rejection. Preserve the draft and never encourage a blind retry.
            lock(_receiptLock) { _sendingTask=taskId; _earlyCompletions.Remove(taskId); _earlyInteractions.Remove(taskId); _responses.TryRemove(taskId,out _); _readyReplies.TryRemove(taskId,out _); _terminalStates.Remove(taskId); if(_viewedTask==taskId)_view=null; }
            dispatched=true;
            stage="start";SetSubmitDiagnostic("stage=start");
            var started = await _call("turn/start", new { threadId = taskId, input = new[] { new { type = "text", text = message } } }, token);
            if (TryChild(started,"error", out _)) return Rejected(503,"turn_start_failed");
            if (!TryChild(started,"result",out var result)||!TryChild(result,"turn",out var turn)||
                !TryChild(turn,"id",out var id)||id.ValueKind!=JsonValueKind.String||string.IsNullOrWhiteSpace(id.GetString()))
                throw new IOException("Codex start acknowledgement is incomplete");
            var turnId=id.GetString()!;
            lock(_receiptLock) {
                _activeTurns[taskId]=turnId;
                _sendingTask=null;
                if(_earlyInteractions.Remove(taskId,out var interaction))
                    _receipts[taskId]=interaction;
                else if(_earlyCompletions.Remove(taskId,out var early)&&early.TurnId==turnId) {
                    _receipts[taskId]=early.Receipt;
                    if(early.Response is { Length: > 0 })_responses[taskId]=early.Response;
                    _terminalStates[taskId]=early.Status;
                    if(early.Status=="completed"&&early.Response is {Length:>0})_readyReplies[taskId]=turnId;
                }
                else _receipts[taskId]="已交给 Codex · "+DateTimeOffset.Now.ToString("HH:mm");
            }
            SetSubmitDiagnostic($"stage=accepted status=202 ms={Stopwatch.GetElapsedTime(began).TotalMilliseconds:F0}");
            return (202, new { status = "submitted", taskId, turnId });
        }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException or IOException or UnauthorizedAccessException or InvalidOperationException or JsonException or System.ComponentModel.Win32Exception)
        {
            if(dispatched) {
                _receipts[taskId] = "发送结果不确定，请先在电脑端查看，勿重复发送";
                return Rejected(504,"delivery_unknown");
            }
            _receipts[taskId] = "发送失败，请在电脑端查看";
            return Rejected(503,"codex_unavailable");
        }
        finally {
            lock(_receiptLock) {
                if(_sendingTask==taskId)_sendingTask=null;
                _earlyCompletions.Remove(taskId);
                _earlyInteractions.Remove(taskId);
            }
            _gate.Release();
        }
    }

    private async Task<(int Status,object Body)> SubmitDesktopAsync(string taskId,string message,CancellationToken token,string requestId,string operation,string expectedTurn,string[] images,string device,Func<bool>? authorized=null) {
        if(!await _submitGate.WaitAsync(0,token))return(409,new {error="task_busy_or_state_unknown"});
        bool dispatched=false;long began=Stopwatch.GetTimestamp();
        SetSubmitDiagnostic("stage=desktop_connect");
        requestId=Guid.Parse(requestId).ToString();
        var record=new Tab5SendRecord(requestId,taskId,Tab5CodexJournal.Fingerprint(taskId,message,operation,expectedTurn,images),operation,expectedTurn,
            "prepared","",DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),Device:device,
            ResolutionSource:_desktop!.UsesNativeAppend(operation,images)?"native_pending":"");
        try {
            if(_journal?.Find(requestId) is { } existing) {
                if(existing.Hash!=record.Hash||existing.TaskId!=taskId||existing.Device!=device)return(409,new {error="request_id_conflict"});
                return await RecoverReceiptAsync(existing,token);
            }
            if(operation=="steer"&&Volatile.Read(ref _control) is StoredControl {Waiting:true} pending&&
                pending.TaskId==taskId)throw new Tab5CodexDesktop.Rejected("task_waiting_for_input");
            var imagePaths=_images.Resolve(device,taskId,images,true);
            var turnId=await _desktop!.SendAsync(taskId,message,()=>{
                // Persist before crossing the process boundary. A crash from this
                // point is reconciled by message ID, never automatically resent.
                _journal?.Save(record with {State="dispatching"},message,images);
                dispatched=true;SetSubmitDiagnostic("stage=desktop_start");
            },token,requestId,operation,expectedTurn,imagePaths,authorized);
            _journal?.Save(record with {State="accepted",TurnId=turnId,Status=202});
            _desktop.ForgetNativeReceipt(requestId);
            Tab5CodexCatalog.Touch(taskId);
            lock(_receiptLock) {
                _activeTurns[taskId]=turnId;_readyReplies.TryRemove(taskId,out _);_responses.TryRemove(taskId,out _);
                _terminalStates.Remove(taskId);_responseTurns.Remove(taskId);
                if(_viewedTask==taskId)_view=null;
                _receipts[taskId]=operation=="interrupt"?"已请求停止":operation=="steer"?"已追加":"已发送";
            }
            SetSubmitDiagnostic($"stage=accepted transport=desktop status=202 ms={Stopwatch.GetElapsedTime(began).TotalMilliseconds:F0}");
            _=WatchDesktopAsync(taskId,turnId,_lifetime.Token);
            return(202,new {status="submitted",taskId,turnId,requestId});
        }catch(ArgumentException) {return(400,new{error="invalid_images"});}
        catch(Tab5CodexDesktop.Rejected ex) {
            int code=ex.Code=="unauthorized"?403:ex.Code is "task_busy_or_state_unknown" or "turn_changed" or "task_waiting_for_input" or "desktop_draft_present" or "desktop_attachments_present" or "composer_changed"?409:503;
            try{_journal?.Save(record with {State="rejected",Status=code,Error=ex.Code});}catch(IOException) { }
            SetSubmitDiagnostic($"stage=desktop_rejected status={code} reason={ex.Code}");
            _receipts[taskId]=code==409?"会话状态已变化，请查看动态":"发送失败，文字已保留";
            return(code,new {error=ex.Code});
        }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException or TimeoutException or OperationCanceledException or InvalidOperationException or JsonException) {
            string reason=dispatched?"delivery_unknown":"desktop_unavailable";
            SetSubmitDiagnostic($"stage=desktop_error reason={reason} ms={Stopwatch.GetElapsedTime(began).TotalMilliseconds:F0}");
            _receipts[taskId]=dispatched?"送达未确认，请先在电脑查看":"电脑 Codex 暂不可用";
            return(dispatched?504:503,new {error=reason});
        }finally{_submitGate.Release();}
    }
    // Public history (including an older selected page) does not prove who
    // owns a live turn. Project only the selected desktop writer, independently
    // of reply pagination. Recheck the exact turn again on every submission.
    private sealed record StoredControl(string TaskId,bool Waiting,long CheckedAt,object Value);
    internal static object StoredProjection(string taskId,string? activeTurn,bool waiting,string? action=null) {
        bool haveTurn=Guid.TryParseExact(activeTurn,"D",out var id)&&id!=Guid.Empty;
        bool running=haveTurn&&action!="send";
        // Contradictory evidence never grants append or labels a task active.
        string runtime=waiting?"waiting":running?"active":action=="send"&&!haveTurn?"idle":"unknown";
        return new {taskId,turnId=running?activeTurn:"",running,waiting,runtime,
            canSteer=running&&!waiting,canInterrupt=false};
    }
    private StoredControl ProbeStoredControl(string taskId,bool waiting,bool observeNative=false) {
        bool brokerless=_desktop?.CanReadStoredControl==true;
        string? active=brokerless?Tab5CodexStoredSend.ActiveTurn(taskId):null;
        string? action=brokerless&&observeNative?Tab5CodexComposer.ObserveNativeSendAction(taskId):null;
        return new(taskId,waiting,Environment.TickCount64,StoredProjection(taskId,active,
            waiting||active is not null&&Tab5CodexStoredSend.Waiting(taskId),action));
    }
    private object? SelectedControl() {
        var current=Volatile.Read(ref _control);
        if(current is not StoredControl stored)return current;
        if(Environment.TickCount64-stored.CheckedAt<1200)return stored.Value;
        var refreshed=ProbeStoredControl(stored.TaskId,stored.Waiting);
        return ReferenceEquals(Interlocked.CompareExchange(ref _control,refreshed,stored),stored)?refreshed.Value:null;
    }
    private void UpdateControl(string taskId,Tab5CodexDesktop.State state,bool stored=false)=>Volatile.Write(ref _control,
        stored&&_desktop?.CanReadStoredControl==true?ProbeStoredControl(taskId,state.Waiting,observeNative:true):
        new {taskId,turnId=state.TurnId,running=state.Runtime=="active"&&state.Status=="inProgress",waiting=state.Waiting});
    internal (int Status,object Body) UploadImage(string device,string taskId,string requestId,string base64) {
        try{return UploadImageBytes(device,taskId,requestId,Convert.FromBase64String(base64));}
        catch(Exception ex) when(ex is FormatException or OutOfMemoryException){return(400,new{error="invalid_image"});}
    }
    internal (int Status,object Body) UploadImageBytes(string device,string taskId,string requestId,byte[] bytes) {
        if(!_catalog().Any(t=>t.Id==taskId))return(404,new{error="task_not_in_recent_catalog"});
        try{return(200,_images.Upload(device,taskId,requestId,bytes));}
        catch(Exception ex) when(ex is ArgumentException or FormatException or OutOfMemoryException){return(400,new{error="invalid_image"});}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or CryptographicException or System.Runtime.InteropServices.ExternalException)
        {return(503,new{error="image_storage_unavailable"});}
    }
    internal (int Status,object Body) Draft(string taskId,string requestId,string? text=null,string[]? images=null,string device="",bool keepDraft=false) {
        if(!Guid.TryParse(taskId,out _)||!Guid.TryParse(requestId,out _)||text is not null&&Encoding.UTF8.GetByteCount(text)>2000)
            return(400,new{error="invalid_request"});
        bool recent=_catalog().Any(t=>t.Id==taskId);
        bool emptyCheck=keepDraft&&text==""&&(images?.Length??0)==0;
        // A session may fall out of the device's projected list while its draft
        // is still unsynced. Verify the exact local identity before retaining it.
        if(!recent&&(text is null||device.Length==0||!emptyCheck&&string.IsNullOrEmpty(_rolloutPath(taskId))))
            return(404,new{error="task_not_in_recent_catalog"});
        try {
            if(_journal is null)throw new IOException();
            if(text is not null){
                images??=[];
                _images.Resolve(device,taskId,images,false);
                if(keepDraft||!recent) {
                    if(!keepDraft&&text.Length==0&&images.Length==0||!_journal.RetainDraft(taskId,text,images,device))
                        return(409,new{error="draft_changed"});
                }else _journal.SaveDraft(taskId,text,images,device);
            }
            else {
                var pending=_journal.Pending(taskId);
                Volatile.Write(ref _draftView,new{taskId,requestId,text=_journal.Draft(taskId),images=_journal.Images(taskId),pendingRequest=pending?.Id??"",operation=pending?.Operation??"",expectedTurn=pending?.ExpectedTurn??""});
            }
            return(200,new{status="saved",taskId,requestId});
        }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException or System.Security.Cryptography.CryptographicException)
        {return(503,new{error="draft_storage_unavailable"});}
    }
    internal async Task<(int Status,object Body)> ReceiptAsync(string taskId,string requestId,CancellationToken token,string device="",bool keepDraft=false) {
        if(!Guid.TryParse(taskId,out _)||!Guid.TryParse(requestId,out _))return(400,new{error="invalid_request"});
        if(!_catalog().Any(t=>t.Id==taskId))return(404,new{error="task_not_in_recent_catalog"});
        try {
            var record=_journal?.Find(Guid.Parse(requestId).ToString());
            if(record is null)return(404,new{error="receipt_not_found"});
            if(record.TaskId!=taskId||record.Device!=device)return(409,new{error="request_id_conflict"});
            var result=await RecoverReceiptAsync(record,token,keepDraft);
            bool canConfirm=result.Status==504&&_journal!.CanConfirm(record,device);
            Tab5LocalDiagnostics.Write($"CODEX_RECEIPT phase=capability status={result.Status} canConfirm={canConfirm} operation={record.Operation}");
            return result.Status==504?(504,new{error="delivery_unknown",canConfirmDelivered=canConfirm}):result;
        }catch(Exception ex) when(ex is IOException or TimeoutException or OperationCanceledException or JsonException or InvalidOperationException)
        {return(504,new{error="delivery_unknown"});}
    }
    internal (int Status,object Body) ConfirmDelivery(string taskId,string requestId,string device,string text,string expected,string[] images) {
        if(!Guid.TryParse(taskId,out _)||!Guid.TryParse(requestId,out var id))return(400,new{error="invalid_request"});
        if(!_catalog().Any(t=>t.Id==taskId))return(404,new{error="task_not_in_recent_catalog"});
        try {
            var record=_journal?.ConfirmDelivered(id.ToString(),taskId,device,text,expected,images);
            return record is null?(409,new{error="pending_delivery_changed"}):
                (202,new{status="submitted",taskId,turnId=record.TurnId,requestId=record.Id});
        }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or CryptographicException) {
            return(503,new{error="draft_storage_unavailable"});
        }
    }
    private async Task<(int Status,object Body)> RecoverReceiptAsync(Tab5SendRecord record,CancellationToken token,bool keepDraft=false) {
        if(record.State=="abandoned")return(504,new{error="delivery_unknown"});
        if(record.State=="rejected")
            return(record.Status,keepDraft?(object)new{error=record.Error,deliveryFinal=true}:new{error=record.Error});
        if(record.State is "accepted" or "completed")return(202,new{status="submitted",taskId=record.TaskId,turnId=record.TurnId,requestId=record.Id});
        string? turn=null;long began=Environment.TickCount64;
        if(record.ResolutionSource=="native_pending") {
            string text=_journal!.Draft(record.TaskId);var images=_journal.Images(record.TaskId);
            if(images.Length==0&&record.Hash==Tab5CodexJournal.Fingerprint(record.TaskId,text,record.Operation,record.ExpectedTurn,images))
                turn=await _desktop!.RecoverNativeAsync(record,text,token);
        }else if(record.Operation!="interrupt")turn=await _desktop!.FindAcceptedAsync(record.TaskId,record.Id,token);
        if(!Guid.TryParse(turn,out _)) {
            Tab5LocalDiagnostics.Write($"CODEX_RECEIPT phase=recovery result=unknown ms={Environment.TickCount64-began}");
            return(504,new{error="delivery_unknown"});
        }
        _journal!.Save(record with {State="accepted",TurnId=turn!,Status=202},keepDraft:keepDraft);
        _desktop!.ForgetNativeReceipt(record.Id);
        Tab5LocalDiagnostics.Write($"CODEX_RECEIPT phase=recovery result=accepted ms={Environment.TickCount64-began}");
        lock(_receiptLock){_activeTurns[record.TaskId]=turn!;_receipts[record.TaskId]="已确认送达";}
        _=WatchDesktopAsync(record.TaskId,turn!,_lifetime.Token);
        return(202,new{status="submitted",taskId=record.TaskId,turnId=turn,requestId=record.Id});
    }
    private async Task WatchDesktopAsync(string taskId,string turnId,CancellationToken token) {
        // Completion notifications continue even when the device leaves the viewer.
        int delay=2000;
        while(!token.IsCancellationRequested) {
            try {
                await Task.Delay(delay,token);
                lock(_receiptLock)if(!_activeTurns.TryGetValue(taskId,out var active)||active!=turnId)return;
                if(_desktop!.CanReadStoredControl) {
                    // For an already acknowledged native submission, track
                    // its exact recorded turn. Do not time out each time on
                    // a transport this desktop version does not expose.
                    if(Tab5CodexCatalog.ReadSendRoot(taskId) is {} nativeRoot&&nativeRoot.Turn==turnId&&
                       nativeRoot.Idle(Tab5CodexCatalog.DesktopLaunchTime(),DateTimeOffset.UtcNow.ToUnixTimeSeconds())) {
                        Completed(taskId,turnId,nativeRoot.Status);
                        _journal?.Finish(taskId,turnId);return;
                    }
                    if(Volatile.Read(ref _viewedTask)==taskId) {
                        bool waiting=Volatile.Read(ref _control) is StoredControl {Waiting:true} prev&&prev.TaskId==taskId;
                        Volatile.Write(ref _control,ProbeStoredControl(taskId,waiting));
                    }
                    delay=2000;continue;
                }
                var state=await _desktop.ReadAsync(taskId,token,turnId);
                if(state.TurnId!=turnId){delay=5000;continue;}
                _receipts[taskId]=state.Receipt;
                if(Volatile.Read(ref _viewedTask)==taskId)UpdateControl(taskId,state);
                Completed(taskId,turnId,state.Status,FinalResponse(state.Turn));
                if(state.Status is "completed" or "failed" or "interrupted") {_journal?.Finish(taskId,turnId);return;}
                delay=2000;
            }catch(Exception ex) when(ex is IOException or TimeoutException or OperationCanceledException or InvalidOperationException or JsonException) {
                if(token.IsCancellationRequested)return;
                // The brokerless send has already been accepted. Settle only
                // its exact root, without treating an empty answer as unread.
                if(ex is TimeoutException&&Tab5CodexStoredSend.PipeAbsent()&&
                    Tab5CodexCatalog.ReadSendRoot(taskId) is {} root&&root.Turn==turnId&&
                    root.Idle(Tab5CodexCatalog.DesktopLaunchTime(),DateTimeOffset.UtcNow.ToUnixTimeSeconds())){
                    Completed(taskId,turnId,root.Status);
                    _journal?.Finish(taskId,turnId);return;
                }
                _receipts[taskId]="已发送 · 等待电脑连接恢复";delay=10000;
            }
        }
    }

    private volatile string _submitDiagnostic="尚无发送请求";
    internal string SubmitDiagnostic=>_submitDiagnostic;
    private void SetSubmitDiagnostic(string metadata) {
        _submitDiagnostic=metadata;
        Tab5LocalDiagnostics.Write("CODEX_SEND "+metadata);
    }

    private static bool TryChild(JsonElement value,string name,out JsonElement child) {
        child=default;
        return value.ValueKind==JsonValueKind.Object&&value.TryGetProperty(name,out child);
    }

    private static JsonElement ParseOutputLine(string line) {
        try { using var doc=JsonDocument.Parse(line);return doc.RootElement.Clone(); }
        catch(JsonException) { return default; }
    }

    internal void Completed(string taskId,string turnId,string status,string? response=null) {
        if(string.IsNullOrWhiteSpace(taskId)||string.IsNullOrWhiteSpace(turnId)||status is not ("completed" or "interrupted" or "failed"))return;
        lock(_receiptLock) {
            if(_sendingTask==taskId&&_activeTurns.TryGetValue(taskId,out var previousTurn)&&previousTurn==turnId)return;
            string value=status=="completed"?"Codex 已完成 · "+DateTimeOffset.Now.ToString("HH:mm"):
                status=="interrupted"?"任务已中断，请在电脑上查看":"任务失败，请在电脑上查看";
            if(_activeTurns.TryGetValue(taskId,out var active)&&active==turnId) {
                if(status=="interrupted"&&_receipts.TryGetValue(taskId,out var previous)&&
                    (previous.StartsWith("权限操作已取消",StringComparison.Ordinal)||previous.StartsWith("需要电脑端交互",StringComparison.Ordinal)))return;
                _receipts[taskId]=value;
                _terminalStates[taskId]=status;
                if(response is { Length: > 0 }){_responses[taskId]=response;_responseTurns[taskId]=turnId;}
                if(status=="completed"&&_responseTurns.TryGetValue(taskId,out var answeredTurn)&&answeredTurn==turnId)
                    _readyReplies[taskId]=turnId;
            }else if(_sendingTask==taskId) _earlyCompletions[taskId]=(turnId,value,response,status);
        }
    }

    private static string? ResponseText(JsonElement item) {
        if(!TryChild(item,"type",out var type)||type.ValueKind!=JsonValueKind.String||type.GetString()!="agentMessage"||
           !TryChild(item,"text",out var text)||text.ValueKind!=JsonValueKind.String)return null;
        if(TryChild(item,"phase",out var phase)&&phase.ValueKind==JsonValueKind.String&&phase.GetString()=="commentary")return null;
        return BoundResponse(text.GetString());
    }
    internal static string? BoundResponse(string? value) {
        if(string.IsNullOrWhiteSpace(value))return null;
        var bytes=Encoding.UTF8.GetBytes(value);
        return bytes.Length<=2500?value:
            Encoding.UTF8.GetString(bytes.AsSpan(0,2490)).TrimEnd('\uFFFD')+"…\n内容较长，请在电脑端查看全文。";
    }
    internal static string? FinalResponse(JsonElement turn) {
        if(!TryChild(turn,"items",out var items)||items.ValueKind!=JsonValueKind.Array)return null;
        for(int i=items.GetArrayLength()-1;i>=0;i--)
            if(ResponseText(items[i]) is { } response)return response;
        return null;
    }
    private void ItemCompleted(string taskId,string turnId,JsonElement item) {
        if(ResponseText(item) is not { } response)return;
        lock(_receiptLock)
            if(_activeTurns.TryGetValue(taskId,out var active)&&active==turnId) {
                _responses[taskId]=response;
                _responseTurns[taskId]=turnId;
                if(_terminalStates.TryGetValue(taskId,out var status)&&status=="completed")_readyReplies[taskId]=turnId;
            }
    }

    internal void InteractionRequired(string taskId,string receipt) {
        if(string.IsNullOrWhiteSpace(taskId))return;
        lock(_receiptLock) {
            if(_sendingTask==taskId)_earlyInteractions[taskId]=receipt;
            else _receipts[taskId]=receipt;
        }
    }

    internal static bool CanContinue(JsonElement thread)
    {
        if (thread.ValueKind != JsonValueKind.Object || !thread.TryGetProperty("status", out var state) || state.ValueKind != JsonValueKind.Object ||
            !state.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String || type.GetString() is not ("idle" or "notLoaded") ||
            !thread.TryGetProperty("turns", out var turns) || turns.ValueKind != JsonValueKind.Array || turns.GetArrayLength() == 0)
            return false;
        var last = turns[turns.GetArrayLength() - 1];
        return last.ValueKind == JsonValueKind.Object && last.TryGetProperty("status", out var status) && status.ValueKind == JsonValueKind.String &&
            (status.GetString() is "completed" or "failed" or "interrupted") &&
            last.TryGetProperty("completedAt", out var ended) && ended.ValueKind == JsonValueKind.Number;
    }

    private async Task<Tab5CodexDesktop.State?> ReadAppServerPageAsync(string task,string selected,int offset,CancellationToken token) {
        using var budget=CancellationTokenSource.CreateLinkedTokenSource(token);
        budget.CancelAfter(TimeSpan.FromSeconds(5));
        try {
            await EnsureServerAsync(budget.Token);
            return await Tab5CodexPublicHistory.ReadPageAsync(task,selected,offset,CallAsync,budget.Token);
        }catch(Exception ex) when(ex is IOException or JsonException or InvalidOperationException or UnauthorizedAccessException or
             System.ComponentModel.Win32Exception or COMException or TimeoutException or OperationCanceledException) {
            if(ex is not IOException||_input is null)StopServer();
            token.ThrowIfCancellationRequested();
            return null;
        }
    }

    private static string InstalledCodexExecutable() {
        // The elevated bridge launches the registered Store package, with no
        // working-directory or PATH search for a user-writable codex.exe.
        var packages=new Windows.Management.Deployment.PackageManager().FindPackagesForUser("","OpenAI.Codex_2p2nqsd0c76g0");
        foreach(var package in packages) {
            if(package.IsResourcePackage)continue;
            var path=Path.Combine(package.InstalledLocation.Path,"app","resources","codex.exe");
            if(File.Exists(path))return path;
        }
        throw new IOException("Installed Codex package unavailable");
    }

    private async Task EnsureServerAsync(CancellationToken token)
    {
        if (_server is { HasExited: false } && _input is not null) return;
        if(_server is {HasExited:false})_server.Kill();
        _server?.Dispose();
        _pending.Clear();
        bool readOnly=_desktop is not null;
        var start = new ProcessStartInfo(readOnly?InstalledCodexExecutable():"codex")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8
        };
        start.ArgumentList.Add("app-server");
        if(readOnly){start.ArgumentList.Add("--listen");start.ArgumentList.Add("stdio://");}
        // The installed CLI calls the desktop's priority tier "fast". Apply
        // compatibility to this child only; never rewrite the user's config.
        if (NeedsTierCompatibility())
        {
            start.ArgumentList.Add("-c");
            start.ArgumentList.Add("service_tier=fast");
        }
        _server = Process.Start(start) ?? throw new IOException("Codex app-server did not start");
        _input = _server.StandardInput;
        _ = ReadOutputAsync(_server.StandardOutput, _input);
        _ = DrainErrorAsync(_server.StandardError);
        try {
            var init = await CallAsync("initialize", new { clientInfo = new { name = "tab5-bridge", version = "0.1" }, capabilities = new { experimentalApi=!readOnly } }, token);
            if (!init.TryGetProperty("result",out _))throw new IOException("Codex initialization failed");
            await SendAsync(new { method = "initialized" });
        }catch {
            if(readOnly)StopServer();
            throw;
        }
    }

    private static bool NeedsTierCompatibility()
    {
        try
        {
            var path = Path.Combine(Tab5CodexCatalog.HomePath, "config.toml");
            if (!File.Exists(path)) return false;
            foreach (var line in File.ReadLines(path))
            {
                if (line.TrimStart().StartsWith('[')) break;
                if (TierNeedsCompatibility(line)) return true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return false;
    }

    internal static bool TierNeedsCompatibility(string line)=>
        Regex.IsMatch(line,"^\\s*service_tier\\s*=\\s*[\"'](?:default|priority)[\"']\\s*(#.*)?$");

    private static async Task DrainErrorAsync(StreamReader reader)
    {
        try { var lines=new Tab5BoundedLines(reader,65536);while (await lines.ReadAsync() is not null) { } }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException) { }
    }

    private async Task<JsonElement> CallAsync(string method, object parameters, CancellationToken token)
    {
        if(_desktop is not null&&method is not ("initialize" or "thread/read" or "thread/turns/list" or "thread/items/list"))
            throw new IOException("App Server history operation is read-only");
        var id = Interlocked.Increment(ref _nextId);
        var completion = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        var input=_input??throw new IOException("Codex is disconnected");
        _pending[id] = new(input,completion);
        try
        {
            await SendAsync(new { id, method, @params = parameters },input);
            return await completion.Task.WaitAsync(TimeSpan.FromSeconds(25), token);
        }
        finally { _pending.TryRemove(id, out _); }
    }

    private async Task SendAsync(object value, StreamWriter? writer = null)
    {
        await _writeGate.WaitAsync();
        try { await (writer ?? _input ?? throw new IOException("Codex is disconnected")).WriteLineAsync(JsonSerializer.Serialize(value, JsonDefaults.Options)); }
        finally { _writeGate.Release(); }
    }

    internal async Task ReadOutputAsync(StreamReader output, StreamWriter input)
    {
        try
        {
            var lines=new Tab5BoundedLines(output);
            while (await lines.ReadAsync(_lifetime.Token) is { } line)
            {
                var root = ParseOutputLine(line);
                if(root.ValueKind!=JsonValueKind.Object)continue;
                if (!root.TryGetProperty("method", out _) && root.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.Number &&
                    id.TryGetInt32(out var responseId) && _pending.TryGetValue(responseId, out var pending) && ReferenceEquals(pending.Writer,input) &&
                    _pending.TryRemove(responseId,out _))
                    pending.Completion.TrySetResult(root.Clone());
                else if(_desktop is not null) {
                    // This connection owns no turns and never answers approval requests.
                    if(root.TryGetProperty("id",out _)&&root.TryGetProperty("method",out _))throw new IOException("Unexpected App Server request");
                }
                else if (root.TryGetProperty("id", out id) && root.TryGetProperty("method", out var approval) &&
                    approval.ValueKind == JsonValueKind.String && approval.GetString() is "item/commandExecution/requestApproval" or "item/fileChange/requestApproval")
                {
                    if (TryChild(root,"params",out var request)&&TryChild(request,"threadId",out var task)&&task.ValueKind==JsonValueKind.String)
                        InteractionRequired(task.GetString() ?? "","权限操作已取消，请在电脑端重试");
                    await SendAsync(new { id, result = new { decision = "cancel" } }, input);
                }
                else if (root.TryGetProperty("id", out id) && root.TryGetProperty("method", out _) )
                {
                    if (TryChild(root,"params",out var request)&&TryChild(request,"threadId",out var task)&&task.ValueKind==JsonValueKind.String)
                        InteractionRequired(task.GetString() ?? "","需要电脑端交互，请在电脑端重试");
                    await SendAsync(new { id, error = new { code = -32601, message = "This interaction is not supported by TAB5. Continue from the desktop client." } }, input);
                }
                else if (root.TryGetProperty("method",out var method) && method.ValueKind==JsonValueKind.String&&method.GetString()=="item/completed"&&
                    TryChild(root,"params",out var p)&&TryChild(p,"threadId",out var thread)&&thread.ValueKind==JsonValueKind.String&&
                    TryChild(p,"turnId",out var turnId)&&turnId.ValueKind==JsonValueKind.String&&TryChild(p,"item",out var item))
                {
                    ItemCompleted(thread.GetString()??"",turnId.GetString()??"",item);
                }
                else if (root.TryGetProperty("method", out method) && method.ValueKind==JsonValueKind.String&&method.GetString() == "turn/completed" &&
                    TryChild(root,"params",out var p2)&&TryChild(p2,"threadId",out var thread2)&&thread2.ValueKind==JsonValueKind.String&&
                    TryChild(p2,"turn",out var turn)&&TryChild(turn,"id",out var turnId2)&&turnId2.ValueKind==JsonValueKind.String&&
                    TryChild(turn,"status",out var state)&&state.ValueKind==JsonValueKind.String)
                {
                    Completed(thread2.GetString()??"",turnId2.GetString()??"",state.GetString()??"",FinalResponse(turn));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or ObjectDisposedException or OperationCanceledException) { }
        finally {
            if(ReferenceEquals(_input,input))_input=null;
            // A retired reader must never cancel calls on its replacement server.
            foreach(var pending in _pending.Values.Where(p=>ReferenceEquals(p.Writer,input)))
                pending.Completion.TrySetException(new IOException("Codex app-server disconnected"));
        }
    }

    private void StopServer() {
        _input=null;
        var process=Interlocked.Exchange(ref _server,null);
        try {if(process is {HasExited:false})process.Kill();}
        catch(Exception ex) when(ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        finally {process?.Dispose();}
    }

    public void Dispose() { _lifetime.Cancel();StopServer(); }
}
