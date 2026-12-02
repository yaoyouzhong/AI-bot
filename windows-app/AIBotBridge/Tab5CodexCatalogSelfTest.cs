using System.Runtime.InteropServices;
using System.Text.Json;

namespace AIBotBridge;

internal static class Tab5CodexCatalogSelfTest
{
    internal static void Run() {
        string home=Path.Combine(Path.GetTempPath(),"aibot-catalog-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(home,"sqlite"));
        string current=Path.Combine(home,"sqlite","codex.db"),legacy=Path.Combine(home,"sqlite","codex-dev.db");
        void Require(bool ok,string message){if(!ok)throw new InvalidOperationException("Catalog: "+message);}
        void Execute(string path,string sql) {
            nint db=0;try {
                Require(sqlite3_open_v2(path,out db,6,0)==0,"fixture open");
                Require(sqlite3_exec(db,sql,0,0,0)==0,"fixture SQL");
            }finally{if(db!=0)sqlite3_close(db);}
        }
        const string schema="CREATE TABLE local_thread_catalog(thread_id TEXT,display_title TEXT,cwd TEXT,source_updated_at INTEGER,host_id TEXT,missing_candidate INTEGER);";
        string Row(string id,string title,string host="local",int time=1)=>$"INSERT INTO local_thread_catalog VALUES('{id}','{title}','{home.Replace("'","''")}',{time},'{host}',0);";
        IReadOnlyList<Tab5CodexTask> Read(bool confirmation)=>Tab5CodexCatalog.ReadCatalog(confirmation,Tab5CodexCatalog.CatalogPath(home),[new("p","Test",home)],new Dictionary<string,Tab5CodexCatalog.Activity>());
        try {
            string old=Guid.NewGuid().ToString(),live=Guid.NewGuid().ToString();
            Execute(legacy,schema+Row(old,"Old"));
            Require(Tab5CodexCatalog.CatalogPath(home)==legacy&&Read(true).Single().Id==old,"missing current uses legacy");
            Execute(current,schema+Row(live,"Current"));
            Require(Read(true).Single().Id==live&&Read(false).Single().Id==live,"both readers use current");
            Require(Read(true).All(t=>t.Id!=old),"missing target cannot reuse old identity");
            Execute(current,Row(Guid.NewGuid().ToString(),"Current","remote",2));
            Require(Tab5CodexComposer.UniqueTitle(live,Read(true)) is null,"remote duplicate must block title confirmation");
            Execute(current,string.Concat(Enumerable.Range(0,520).Select(i=>Row(Guid.NewGuid().ToString(),"Long "+i,time:100+i))));
            Require(Read(true).Count==522&&Read(false).Count==64,"confirmation unbounded, recent bounded");
            Require(Tab5CodexCatalog.ReadCatalog(true,current,[],new Dictionary<string,Tab5CodexCatalog.Activity>()).Count==522,"confirmation independent of saved projects");
            Require(Tab5CodexCatalog.ReadCatalog(true,current,[],new Dictionary<string,Tab5CodexCatalog.Activity>{{live,new(1,true)}}).Count==522,"archived duplicate retained for identity");
            string longId=Guid.NewGuid().ToString(),longTitle=new('x',1500);Execute(current,Row(longId,longTitle));
            Require(Read(true).Single(t=>t.Id==longId).IdentityTitle==longTitle,"full identity title preserved");
            Execute(current,"DROP TABLE local_thread_catalog;");
            Require(Read(true).Count==0,"schema failure cannot fallback");
            long tick=0;var display=new Tab5CatalogDisplay<string>(()=>tick);
            display.Observe(["session"]);
            Require(display.Observe(null).Items.Count==1&&!display.Observe(null).Fresh,"failed scan preserves display without freshness");
            tick=1000;Require(display.Observe([]).Items.Count==1,"brief empty read preserves entry");
            tick=9000;Require(display.Observe([]).Items.Count==0,"confirmed empty eventually clears");
            display.Observe(["recovered"]);Require(display.Observe(null).Items.Single()=="recovered","recovery replaces old catalog");
            tick=39000;Require(display.Observe(null).Items.Count==0,"repeated faults do not retain obsolete entries indefinitely");
            display.Observe(["active"]);display.Clear();Require(display.Observe(null).Items.Count==0,"disabled catalog has no retained projection");
            File.WriteAllText(current,"damaged current catalog");
            Require(Read(true).Count==0&&Read(false).Count==0,"corrupt current cannot fallback");
            Require(Tab5CodexCatalog.TryReadCatalog(false,current,[new("p","Test",home)],new Dictionary<string,Tab5CodexCatalog.Activity>()) is null,"storage failure distinguishable from confirmed empty");
            string main=Path.Combine(home,"Main","AI-bot"),linked=Path.Combine(home,"Trees","different-name"),other=Path.Combine(home,"Other","AI-bot");
            string shared=Path.Combine(main,".git"),gitdir=Path.Combine(shared,"worktrees","case");
            Directory.CreateDirectory(gitdir);Directory.CreateDirectory(linked);Directory.CreateDirectory(Path.Combine(other,".git"));
            string dot=Path.Combine(linked,".git");
            File.WriteAllText(dot,"gitdir: "+gitdir+"\n");File.WriteAllText(Path.Combine(gitdir,"commondir"),"../..\n");File.WriteAllText(Path.Combine(gitdir,"gitdir"),dot+"\n");
            Tab5SavedProject[] roots=[new("main","AI-bot",main),new("linked","different-name",linked),new("other","AI-bot",other)];
            var a=Tab5CodexCatalog.MatchProject(main,roots);var b=Tab5CodexCatalog.MatchProject(Path.Combine(linked,"src"),roots);
            var c=Tab5CodexCatalog.MatchProject(other,roots);
            Require(a?.Id=="main"&&b?.Id==a.Id&&c?.Id=="other"&&c.Name!=a.Name,"verified worktree merges, separate same-name repo keeps distinct label");
            File.WriteAllText(Path.Combine(gitdir,"gitdir"),Path.Combine(other,".git")+"\n");
            Require(Tab5CodexCatalog.MatchProject(linked,roots)?.Id=="linked","bad backlink cannot merge configured worktree");
            Require(Tab5CodexCatalog.MatchProject(linked,[roots[0]]) is null,"unregistered invalid worktree cannot enter saved catalog");
            string assignedCatalog=Path.Combine(home,"assigned.sqlite");
            string projectId=Guid.NewGuid().ToString(),otherProjectId=Guid.NewGuid().ToString(),legacyId=Guid.NewGuid().ToString();
            string byDesktop=Guid.NewGuid().ToString(),byIndex=Guid.NewGuid().ToString(),byState=Guid.NewGuid().ToString();
            string remote=Guid.NewGuid().ToString(),detached=Guid.NewGuid().ToString(),archived=Guid.NewGuid().ToString();
            string validation=Guid.NewGuid().ToString(),oldValidation=Guid.NewGuid().ToString(),byStateAtRoot=Guid.NewGuid().ToString();
            string isolated=Path.Combine(home,"Validation","AI-bot");
            Directory.CreateDirectory(Path.Combine(isolated,".git"));
            string AssignedRow(string id,string label,string path,string? project=null,string host="local")=>
                $"INSERT INTO local_thread_catalog VALUES('{id}','{label}','{path.Replace("'","''")}',30,'{host}',0,{(project is null?"NULL":$"'{project}'")});";
            Execute(assignedCatalog,schema+"ALTER TABLE local_thread_catalog ADD project_id TEXT;"+
                AssignedRow(byDesktop,"Assigned checkout",isolated)+AssignedRow(byIndex,"Indexed checkout",isolated,projectId)+
                AssignedRow(byState,"Moved worktree",linked,otherProjectId)+AssignedRow(remote,"Remote",linked,projectId,"remote")+
                AssignedRow(detached,"Detached",linked)+AssignedRow(archived,"Archived",linked,projectId)+
                AssignedRow(validation,"Isolated verification",isolated)+AssignedRow(oldValidation,"Removed validation checkout",Path.Combine(home,"Removed"))+
                AssignedRow(byStateAtRoot,"Project checkout",main));
            var assignments=JsonSerializer.SerializeToElement(new Dictionary<string,object> {
                ["thread-project-assignments"]=new[]{byDesktop,byIndex,remote,detached}.ToDictionary(id=>id,_=>new{projectKind="local",projectId=legacyId}),
                ["thread-project-membership-host-ids"]=new Dictionary<string,string>{{byDesktop,"local"},{remote,"remote"}},
                ["app-server-project-id-by-legacy-project-id-by-host"]=new Dictionary<string,Dictionary<string,string>> {
                    ["local:"+home]=new(){{legacyId,projectId}},["remote:"+home]=new(){{legacyId,otherProjectId}}},
                ["projectless-thread-ids"]=new[]{detached}
            });
            var parsed=Tab5CodexProjectAssignments.Parse(assignments,home);
            Require(parsed.Count==2&&parsed[byDesktop]==projectId,"desktop assignment migration respects local host and detach");
            var result=Tab5CodexCatalog.ReadCatalog(false,assignedCatalog,
                [new(Tab5GitProject.Id(projectId),"Assigned project",main),new(Tab5GitProject.Id(otherProjectId),"Other project",other)],
                new Dictionary<string,Tab5CodexCatalog.Activity>{
                    {byState,new(1,false,projectId)},{archived,new(1,true,projectId)},
                    {validation,new(1,false,projectId)},{oldValidation,new(1,false,projectId)},{byStateAtRoot,new(1,false,projectId)}
                },parsed);
            Require(result.Select(t=>t.Id).ToHashSet().SetEquals([byDesktop,byIndex,byState,byStateAtRoot])&&
                result.All(t=>t.Folder=="Assigned project"),"desktop project ownership is preserved and isolated App Server validation stays out");
            CheckBackgroundCatalog();
            Console.WriteLine("Catalog migration, project identity and display stability self-tests passed.");
        }finally{Directory.Delete(home,true);}
    }
    private static void CheckBackgroundCatalog()
    {
        using var started = new ManualResetEventSlim();
        using var resume = new ManualResetEventSlim();
        var old = new Tab5CodexTask("old", "Old", "", 1);
        var current = old with { Id = "current" };
        int reads = 0;
        var cache = new BackgroundCodexCatalog(() =>
        {
            if (Interlocked.Increment(ref reads) == 1)
            {
                started.Set();
                if (!resume.Wait(5000)) throw new IOException("Timed out waiting for the catalog test");
                return [old];
            }
            return [current];
        }, () => [1]);
        if (cache.Get() != null || !started.Wait(5000))
            throw new InvalidOperationException("A cold display must return before its scan finishes");
        try
        {
            Parallel.For(0, 24, i =>
            {
                if (cache.Get() != null) throw new InvalidOperationException("An incomplete scan was published");
            });
            cache.Invalidate();
        }
        finally { resume.Set(); }
        if (!SpinWait.SpinUntil(() =>
        {
            var sample = cache.Get();
            if (sample?.Single() == old) throw new InvalidOperationException("Invalidated scan was published");
            return sample?.Single() == current;
        }, 5000) || reads != 2)
            throw new InvalidOperationException("Concurrent display readers did not share a single refresh");
    }
    [DllImport("winsqlite3.dll",CallingConvention=CallingConvention.Cdecl)]private static extern int sqlite3_open_v2([MarshalAs(UnmanagedType.LPUTF8Str)]string path,out nint db,int flags,nint vfs);
    [DllImport("winsqlite3.dll",CallingConvention=CallingConvention.Cdecl)]private static extern int sqlite3_exec(nint db,[MarshalAs(UnmanagedType.LPUTF8Str)]string sql,nint callback,nint arg,nint error);
    [DllImport("winsqlite3.dll",CallingConvention=CallingConvention.Cdecl)]private static extern int sqlite3_close(nint db);
}
