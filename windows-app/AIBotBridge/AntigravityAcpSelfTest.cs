using System.Text.Json;
using System.Diagnostics;
using System.Text;

namespace AIBotBridge;

internal static class AntigravityAcpSelfTest
{
    private const string Initialize = """{"jsonrpc":"2.0","id":0,"result":{"protocolVersion":1,"agentInfo":{"name":"antigravity-acp-server","title":"Antigravity ACP Server"},"agentCapabilities":{"loadSession":true}}}""";
    private const string Session = """{"jsonrpc":"2.0","id":1,"result":{"sessionId":"fixture-only","contents":"private fixture"}}""";
    private static int assertions;
    private static void Check(bool result, string detail) { if (!result) throw new InvalidOperationException("ACP self-test: " + detail); assertions++; }

    internal static async Task RunAsync()
    {
        assertions=0;
        async Task<(AntigravitySessionState State, string[] Requests)> Run(params string[] lines)
        {
            using var input = new StringReader(string.Join('\n', lines) + "\n");
            using var output = new StringWriter();
            var state = await AntigravityAcp.ConnectAsync(input, output, @"C:\Synthetic Workspace", CancellationToken.None);
            return (state, output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        }
        var ready = await Run(Initialize, Session);
        Check(ready.State == AntigravitySessionState.Connected && ready.Requests.Length == 2, "expected exact setup");
        using var init = JsonDocument.Parse(ready.Requests[0]);
        using var create = JsonDocument.Parse(ready.Requests[1]);
        Check(init.RootElement.GetProperty("method").GetString() == "initialize" &&
            !init.RootElement.GetProperty("params").GetProperty("clientCapabilities").EnumerateObject().Any(), "client offers no capabilities");
        Check(create.RootElement.GetProperty("method").GetString() == "session/new" &&
            create.RootElement.GetProperty("params").GetProperty("mcpServers").GetArrayLength() == 0, "no MCP");
        Check(!string.Join("",ready.Requests).Contains("fixture-only"), "no identifier exposure");
        var auth = await Run(Initialize, """{"jsonrpc":"2.0","id":1,"error":{"code":-32000,"message":"Authentication required","data":{"private":"fixture"}}}""");
        Check(auth.State == AntigravitySessionState.LoginRequired, "login required");
        Check((await Run(Initialize.Replace("\"protocolVersion\":1", "\"protocolVersion\":2"), Session)).Requests.Length == 1, "no setup with unknown version");
        Check((await Run(Initialize.Replace("Antigravity ACP Server", "Other").Replace("antigravity-acp-server", "other"),Session)).State == AntigravitySessionState.Incompatible, "server identity");
        Check((await Run(Initialize, """{"jsonrpc":"2.0","id":1,"result":{"sessionId":""}}""")).State == AntigravitySessionState.Incompatible,"empty session ID");
        Check((await Run(Initialize, """{"jsonrpc":"2.0","id":7,"method":"session/request_permission","params":{}}""", Session)).State == AntigravitySessionState.Incompatible,"reverse request refused");
        Check((await Run(Initialize, """{"jsonrpc":"2.0","method":"session/update","params":{"text":"fixture"}}""", Session)).State == AntigravitySessionState.Connected,"notification ignored");
        Check((await Run(Initialize, Session.Replace("\"id\":1","\"id\":2"))).State == AntigravitySessionState.Incompatible,"uncorrelated reply");
        Check((await Run(new string('x',AntigravityAcp.MaxFrame+1))).State == AntigravitySessionState.Incompatible,"bounded frame");
        using var missing = new AntigravityAcpConnection();
        await missing.OpenAsync("", "");
        Check(missing.State == AntigravitySessionState.MissingExecutable,"missing executable");
        await TestSelectedReplayAsync();
        await TestWindowsWorkspaceAsync();
        Console.WriteLine(JsonSerializer.Serialize(new{antigravityAcpSelfTest="passed",fixture="synthetic-stdio-and-local-mock-child",checks=assertions,realAccount=false,modelInvocations=0}));
    }
    private static string DirectoryFixture=>OperatingSystem.IsWindows()?@"C:\Synthetic\Workspace":"/Synthetic/Workspace";
    private static string OfficialDirectoryFixture=>OperatingSystem.IsWindows()?"/C:/Synthetic/Workspace":DirectoryFixture;
    private static string FixturePath(string frame)=>frame.Replace("/Synthetic/Workspace",OfficialDirectoryFixture,StringComparison.Ordinal);
    private const string ListInitialize="""{"jsonrpc":"2.0","id":0,"result":{"protocolVersion":1,"agentInfo":{"name":"antigravity-acp-server"},"agentCapabilities":{"loadSession":true,"sessionCapabilities":{"list":{},"resume":{}}}}}""";
    private static string ListResult=>FixturePath("""{"jsonrpc":"2.0","id":1,"result":{"sessions":[{"sessionId":"selected-fixture","cwd":"/Synthetic/Workspace","title":"A selected conversation"},{"sessionId":"other-fixture","cwd":"/Other","title":"Other private workspace"},{"sessionId":"multiple-roots","cwd":"/Synthetic/Workspace","additionalDirectories":["/Other"],"title":"Multi-root"},{"sessionId":"selected-fixture","cwd":"/Synthetic/Workspace","title":"Duplicate"},{"sessionId":"title-filtered","cwd":"/Synthetic/Workspace","title":"Private token fixture"}]}}""");
    private const string Loaded="""{"jsonrpc":"2.0","id":1,"result":{}}""";
    private static string Chunk(string role,string id,string text,string session="selected-fixture")=>JsonSerializer.Serialize(new{
        jsonrpc="2.0",method="session/update",@params=new{sessionId=session,update=new{sessionUpdate=role,messageId=id,content=new{type="text",text}}}
    });
    private static async Task TestSelectedReplayAsync(){
        Check(!AntigravityAcpConnection.SupportedVersion("1.5.27")&&AntigravityAcpConnection.SupportedVersion("agy version 1.5.28")&&
            AntigravityAcpConnection.SupportedVersion("v2.0.0")&&!AntigravityAcpConnection.SupportedVersion("1.5.28-rc")&&
            !AntigravityAcpConnection.SupportedVersion("unrelated version 1.5.29"),"version fence fixed startup regression");
        async Task<(AntigravitySessionList List,string[] Writes)> Browse(params string[] frames){
            using var input=new StringReader(string.Join('\n',frames)+"\n");using var output=new StringWriter();
            var list=await AntigravityAcp.ListAsync(input,output,DirectoryFixture,CancellationToken.None);
            return(list,output.ToString().Split('\n',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries));
        }
        using(var input=new StringReader(ListInitialize+"\n"+"""{"jsonrpc":"2.0","id":1,"result":{"sessions":[{"sessionId":"first","cwd":"/C:/Work/A"},{"sessionId":"second","cwd":"C:/Work/B"},{"sessionId":"unsafe","cwd":"../Other"}]}}"""+"\n"))
        using(var output=new StringWriter()){
            var catalog=await AntigravityAcp.ListAsync(input,output,DirectoryFixture,CancellationToken.None,pairedCatalog:true);
            var pages=Tab5Service.GeminiPages(catalog.Choices);
            Check(pages.Length==2&&pages[0].Directory=="C:/Work/A"&&pages[1].Items.Single().Id=="second"&&
                !output.ToString().Contains("cwd"),"paired multi-project browse excludes relative directories");
        }
        var browsed=await Browse(ListInitialize,ListResult);
        Check(browsed.List.State==AntigravitySessionState.Connected&&browsed.List.Choices.Count==2&&browsed.List.Partial,"bounded local list filters cwd/multiple roots/duplicates");
        Check(browsed.List.Choices[0].Title=="A selected conversation"&&browsed.List.Choices[1].Title==null,"sensitive titles not retained");
        var orderFixture=JsonSerializer.Serialize(new {jsonrpc="2.0",id=1,result=new {sessions=new[]{
            new {sessionId="old",cwd=DirectoryFixture,title="Older",updatedAt="2026-12-11T10:00:00Z"},
            new {sessionId="unknown",cwd=DirectoryFixture,title="Unknown",updatedAt="invalid"},
            new {sessionId="latest",cwd=DirectoryFixture,title="Latest",updatedAt="2026-12-11T12:00:00.123Z"},
            new {sessionId="tie",cwd=DirectoryFixture,title="Tie",updatedAt="2026-12-11T12:00:00.123Z"}
        }}});
        var ordered=await Browse(ListInitialize,orderFixture);
        Check(ordered.List.State==AntigravitySessionState.Connected&&ordered.List.Choices.Select(c=>c.Id).SequenceEqual(new[]{"latest","unknown","tie","old"})&&
            ordered.List.Choices[1].UpdatedAt is null,"official optional activity timestamps order known values and preserve unknown slots");
        using(var req=JsonDocument.Parse(browsed.Writes[1])){
            var p=req.RootElement.GetProperty("params");
            Check(req.RootElement.GetProperty("method").GetString()=="session/list"&&p.GetProperty("cwd").GetString()==DirectoryFixture&&p.EnumerateObject().Count()==1,"scope list without cursor or other workspaces");
        }
        Check((await Browse(Initialize,ListResult)).Writes.Length==1,"list capability required");
        Check((await Browse(ListInitialize.Replace("\"loadSession\":true","\"loadSession\":false"),ListResult)).Writes.Length==1,"load capability required for selectable list");
        Check((await Browse(ListInitialize.Replace("\"list\":{}","\"list\":true"),ListResult)).Writes.Length==1,"list capability must be object");
        const string FirstPage="""{"jsonrpc":"2.0","id":1,"result":{"sessions":[{"sessionId":"selected-fixture","cwd":"/Synthetic/Workspace","title":"First"}],"nextCursor":"cursor-fixture"}}""";
        const string SecondPage="""{"jsonrpc":"2.0","id":2,"result":{"sessions":[{"sessionId":"second-fixture","cwd":"/Synthetic/Workspace","title":"Second"}]}}""";
        var paged=await Browse(ListInitialize,FixturePath(FirstPage),FixturePath(SecondPage));
        Check(paged.List.State==AntigravitySessionState.Connected&&paged.List.Choices.Count==2&&!paged.List.Partial&&paged.Writes.Length==3,"explicit scoped cursor pages");
        using(var req=JsonDocument.Parse(paged.Writes[2])){
            var p=req.RootElement.GetProperty("params");
            Check(p.GetProperty("cursor").GetString()=="cursor-fixture"&&p.GetProperty("cwd").GetString()==DirectoryFixture,"same cwd and opaque cursor");
        }
        var err=await Browse(ListInitialize,"""{"jsonrpc":"2.0","id":1,"error":{"code":-32602,"message":"fixture"}}""");
        Check(err.List.State==AntigravitySessionState.Unavailable&&err.List.Choices.Count==0&&err.Writes.Length==2,"other error is not empty result or fallback");
        var choice=browsed.List.Choices[0];
        async Task<(AntigravitySessionReplay Replay,string[] Writes)> Replay(params string[] frames){
            using var input=new StringReader(string.Join('\n',frames)+"\n");using var output=new StringWriter();
            var replay=await AntigravityAcp.LoadAsync(input,output,DirectoryFixture,choice,CancellationToken.None);
            return(replay,output.ToString().Split('\n',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries));
        }
        var notifications=new[]{
            Chunk("user_message_chunk","u1","Hello "),Chunk("user_message_chunk","u1","world"),
            Chunk("agent_thought_chunk","thought","private reasoning"),
            Chunk("tool_call_update","tool","tool output must not appear"),
            Chunk("agent_message_chunk","a1","A calm reply"),
            Chunk("agent_message_chunk","a2","api "),Chunk("agent_message_chunk","a2","key example"),
            Chunk("user_message_chunk","u2","A local path /Synthetic/private")
        };
        using(var input=new StringReader(ListInitialize+"\n"+Loaded+"\n"))
        using(var output=new StringWriter())
        {
            var revoked=await AntigravityAcp.LoadBatchAsync(input,output,DirectoryFixture,[choice],CancellationToken.None,()=>false);
            Check(revoked.State==AntigravitySessionState.Unavailable&&revoked.Replays.Count==0&&
                output.ToString().Split('\n',StringSplitOptions.RemoveEmptyEntries).Length==1,
                "revocation after initialize prevents any session/load");
        }
        var loaded=await Replay([ListInitialize,..notifications,Loaded]);
        Check(loaded.Replay.State==AntigravitySessionState.Connected&&loaded.Replay.Title=="A selected conversation"&&
            loaded.Replay.Messages.SequenceEqual([new("user","Hello world"),new("assistant","A calm reply")])&&loaded.Replay.Partial,"matching chunks; no tool/thought/credential/path text");
        using(var req=JsonDocument.Parse(loaded.Writes[1])){
            var p=req.RootElement.GetProperty("params");
            Check(req.RootElement.GetProperty("method").GetString()=="session/load"&&p.GetProperty("cwd").GetString()==OfficialDirectoryFixture&&
                p.GetProperty("sessionId").GetString()=="selected-fixture"&&p.GetProperty("mcpServers").GetArrayLength()==0,"exact selected load and no MCP");
        }
        Check((await Replay(ListInitialize,Chunk("agent_message_chunk","a1","Unrelated","other-fixture"),Loaded)).Replay.Messages.Count==0,"no other-session content");
        Check((await Replay(ListInitialize,Chunk("agent_message_chunk","a1","First"),Chunk("user_message_chunk","u","Second"),Chunk("agent_message_chunk","a1","Third"),Loaded)).Replay.State==AntigravitySessionState.Incompatible,"noncontiguous ID fails closed");
        var reverse=await Replay(ListInitialize,Chunk("agent_message_chunk","a1","Hello"),"""{"jsonrpc":"2.0","id":9,"method":"session/request_permission","params":{}}""",Loaded);
        Check(reverse.Replay.State==AntigravitySessionState.Incompatible&&reverse.Replay.Messages.Count==0&&reverse.Writes.Length==2,"reverse request rejects entire replay, no approval");
        var noLoad=await Replay(ListInitialize.Replace("\"loadSession\":true","\"loadSession\":false"),Loaded);
        Check(noLoad.Replay.State==AntigravitySessionState.Incompatible&&noLoad.Writes.Length==1,"never substitute resume");
        var clipped=AntigravityPreviewText.Safe(string.Concat(Enumerable.Repeat("合成文本 ",100)),AntigravityPreviewText.MessageBytes);
        Check(clipped is not null&&Encoding.UTF8.GetByteCount(clipped)<=384&&clipped.EndsWith('…'),"Unicode byte bound");
        Check(AntigravityPreviewText.Safe("Authorization: example",384)==null&&AntigravityPreviewText.Safe("path C:\\Example",384)==null,"preview filtering");
        var longText=string.Concat(Enumerable.Repeat("A calm sentence.\n\t",64));
        var expanded=await Replay(ListInitialize,Chunk("agent_message_chunk","initial","Welcome"),
            Chunk("user_message_chunk","u1",longText),Chunk("agent_message_chunk","a1","A first reply"),
            Chunk("user_message_chunk","u2","A private path /fixture"),Chunk("agent_message_chunk","a2","A second reply"),
            Chunk("user_message_chunk","u3","Last question"),Loaded);
        Check(expanded.Replay.Filtered&&!expanded.Replay.Truncated&&expanded.Replay.Messages.Count==5&&
            expanded.Replay.Messages[1].Text==longText&&expanded.Replay.Messages.Select(x=>x.Turn).SequenceEqual([0,1,1,2,3]),
            "exact long paragraphs and compact source turns including filtered question");
        var oversized=await Replay(ListInitialize,Chunk("user_message_chunk","u1",string.Concat(Enumerable.Repeat("text ",3400))),Chunk("agent_message_chunk","a1","A reply"),Loaded);
        Check(oversized.Replay.Truncated&&oversized.Replay.Messages.SequenceEqual([new("assistant","A reply")]),"oversized message omitted, never silently clipped");
        var many=await Replay([ListInitialize,..Enumerable.Range(0,513).Select(i=>Chunk("user_message_chunk","u"+i,"Text "+i)),Loaded]);
        Check(many.Replay.Truncated&&many.Replay.Messages.Count==512&&many.Replay.Messages.Last().Turn==511,"ordered message limit, older history retained");
        using(var input=new StringReader(string.Join('\n',new[]{ListInitialize,Chunk("user_message_chunk","u1","First"),Loaded,Chunk("agent_message_chunk","a1","Second","second-fixture"),Loaded.Replace("\"id\":1","\"id\":2")})+"\n"))
        using(var output=new StringWriter()){
            var batch=await AntigravityAcp.LoadBatchAsync(input,output,DirectoryFixture,paged.List.Choices,CancellationToken.None);
            Check(batch.State==AntigravitySessionState.Connected&&batch.Replays.Count==2&&batch.Replays[0].Messages.Single().Text=="First"&&batch.Replays[1].Messages.Single().Text=="Second","explicit distinct session batch with correlated requests");
        }
        var mockList=await SyntheticChildAsync("session/list",ListInitialize,[ListResult],
            (input,output,token)=>AntigravityAcp.ListAsync(input,output,DirectoryFixture,token));
        Check(mockList.Choices.Count==2&&mockList.Partial,"real synthetic child short list frames");
        var mockReplay=await SyntheticChildAsync("session/load",ListInitialize,[..notifications,Loaded],
            (input,output,token)=>AntigravityAcp.LoadAsync(input,output,DirectoryFixture,choice,token));
        Check(mockReplay.Messages.SequenceEqual(loaded.Replay.Messages),"real synthetic child short replay frames");
    }
    private static async Task TestWindowsWorkspaceAsync(){
        const string chosen=@"C:\Example\workspace";
        string[] equivalent=[chosen,@"c:\example\WORKSPACE","C:/Example/workspace","/C:/Example/workspace","/c/Example/workspace","/C:/EXAMPLE/workspace/"];
        Check(equivalent.All(path=>AntigravityAcp.SameDirectory(chosen,path)),"Windows conventional and both ACP absolute aliases match chosen identity");
        string[] rejected=["C:Example/workspace","Example/workspace","/Example/workspace","/D:/Example/workspace","/d/Example/workspace",
            "/C:/Example/elsewhere","/c/Example/workspace/child","/c/Example/../Example/workspace",
            @"\\share\Example\workspace",@"\\?\C:\Example\workspace",@"\\.\C:\Example\workspace",
            "/C:/Example//workspace","/c/Example/workspace.","/c/Example/workspace ","/C:/Example/workspace:stream",
            "/C:/Example/NUL","/C:/Example/workspace\n","/C:/Example/workspace/."];
        Check(rejected.All(path=>!AntigravityAcp.SameDirectory(chosen,path)),"Windows identity rejects relatives, other scope, traversal, UNC, device, invalid components");
        Check(!AntigravityAcp.TryWindowsWorkspace("/C:/Example/workspace",false,out _)&&
              !AntigravityAcp.TryWindowsWorkspace(@"\\?\C:\Example\workspace",false,out _)&&
              !AntigravityAcp.TryWindowsWorkspace(@"C:\Example\..\workspace",false,out _),
            "only legitimate drive absolute chosen folder, no alias/device/traversal as selection");
        if(!OperatingSystem.IsWindows())
            Check(!AntigravityAcp.SameDirectory("/Synthetic/Workspace","/synthetic/workspace"),"POSIX case-sensitive fixture unchanged");

        var variants=AntigravityAcp.ScopedListDirectories(chosen);
        Check(variants.SequenceEqual([chosen,"/C:/Example/workspace","/c/Example/workspace"])&&variants.All(path=>AntigravityAcp.SameDirectory(chosen,path)),
            "only three equivalent query shapes");
        static string Error(int id,int code)=>JsonSerializer.Serialize(new{jsonrpc="2.0",id,error=new{code,message="fixture"}});
        static string Page(int id,string? cursor,params object[] sessions)=>JsonSerializer.Serialize(new{jsonrpc="2.0",id,result=new{sessions,nextCursor=cursor}});
        static object Row(string id,string cwd)=>new{sessionId=id,cwd,title="Fixture"};
        async Task<(AntigravitySessionList Result,string[] Writes)> Browse(params string[] frames){
            using var input=new StringReader(string.Join('\n',frames)+"\n");using var output=new StringWriter();
            var result=await AntigravityAcp.ListAsync(input,output,chosen,CancellationToken.None);
            return(result,output.ToString().Split('\n',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries));
        }
        static string Cwd(string frame){using var doc=JsonDocument.Parse(frame);return doc.RootElement.GetProperty("params").GetProperty("cwd").GetString()!;}
        var filtered=await Browse(ListInitialize,Error(1,-32603),Error(2,-32603),
            Page(3,"cursor-fixture",Row("one","/C:/Example/workspace"),Row("two","/c/Example/workspace"),
                Row("three",chosen),Row("other","/D:/Example/workspace"),
                new{sessionId="multiroot",cwd="/c/Example/workspace",additionalDirectories=new[]{"/d/Other"},title="Fixture"}),
            Page(4,null,Row("four","/C:/EXAMPLE/workspace")));
        Check(filtered.Result.State==AntigravitySessionState.Connected&&filtered.Result.Partial&&
              filtered.Result.Choices.Select(c=>c.Directory).SequenceEqual(["/C:/Example/workspace","/c/Example/workspace",chosen,"/C:/EXAMPLE/workspace"]),
              "scope filter stores exact official cwd only for matching sessions, excludes extra roots");
        Check(filtered.Writes.Skip(1).Select(Cwd).SequenceEqual([chosen,"/C:/Example/workspace","/c/Example/workspace","/c/Example/workspace"]),
            "retry only first page equivalent aliases, cursor keeps winning shape");
        using(var cursorDoc=JsonDocument.Parse(filtered.Writes.Last()))
            Check(cursorDoc.RootElement.GetProperty("params").GetProperty("cursor").GetString()=="cursor-fixture","opaque cursor unchanged");
        var empty=await Browse(ListInitialize,Page(1,null));
        Check(empty.Result.State==AntigravitySessionState.Connected&&empty.Result.Choices.Count==0&&empty.Writes.Length==2,
            "actual empty matching array never retries");
        var failed=await Browse(ListInitialize,Error(1,-32603),Error(2,-32603),Error(3,-32603));
        Check(failed.Result.State==AntigravitySessionState.Unavailable&&failed.Result.Choices.Count==0&&failed.Writes.Length==4,
            "all compatible scoped spellings fail closed; error not empty");
        foreach(int code in new[]{-32000,-32601,-32602}){
            var error=await Browse(ListInitialize,Error(1,code));
            Check(error.Result.State!=AntigravitySessionState.Connected&&error.Writes.Length==2,"no fallback on auth/capability/other errors");
        }
        foreach(var choice in filtered.Result.Choices.Take(3)){
            using var input=new StringReader(ListInitialize+"\n"+Loaded+"\n");using var output=new StringWriter();
            var replay=await AntigravityAcp.LoadAsync(input,output,chosen,choice,CancellationToken.None);
            var requests=output.ToString().Split('\n',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
            Check(replay.State==AntigravitySessionState.Connected&&requests.Length==2&&Cwd(requests[1])==choice.Directory,
                "load exact official returned cwd after chosen identity match");
        }
        using(var input=new StringReader(ListInitialize+"\n"+Loaded+"\n"))
        using(var output=new StringWriter()){
            var invalid=await AntigravityAcp.LoadAsync(input,output,chosen,new("invalid","/d/Example/workspace","Fixture"),CancellationToken.None);
            Check(invalid.State==AntigravitySessionState.Incompatible&&output.ToString().Length==0,"invalid selected load emits no request");
        }
    }

    // A local Python peer uses only constant synthetic JSON and stdin/stdout.
    // It checks the exact two method calls and rejects any additional request.
    private static async Task<T> SyntheticChildAsync<T>(string method,string initialize,string[] responses,
        Func<TextReader,TextWriter,CancellationToken,Task<T>> run)
    {
        const string script="""
import json,sys
request=json.loads(sys.stdin.readline())
assert request["method"]=="initialize"
print(sys.argv[2],flush=True)
request=json.loads(sys.stdin.readline())
assert request["method"]==sys.argv[1]
for value in sys.argv[3:]: print(value,flush=True)
assert sys.stdin.readline()==""
""";
        var start=new ProcessStartInfo(OperatingSystem.IsWindows()?"python":"python3"){
            UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
            CreateNoWindow=true,StandardInputEncoding=new UTF8Encoding(false),StandardOutputEncoding=new UTF8Encoding(false,true)
        };
        start.ArgumentList.Add("-c");start.ArgumentList.Add(script);start.ArgumentList.Add(method);start.ArgumentList.Add(initialize);
        foreach(var response in responses)start.ArgumentList.Add(response);
        using var child=Process.Start(start)??throw new InvalidOperationException("Synthetic ACP peer unavailable");
        try{
            using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(8));
            var result=await run(child.StandardOutput,child.StandardInput,deadline.Token);
            child.StandardInput.Close();
            await child.WaitForExitAsync(deadline.Token);
            Check(child.ExitCode==0,"synthetic peer method sequence");
            return result;
        }finally{if(!child.HasExited)child.Kill(entireProcessTree:true);}
    }

}
