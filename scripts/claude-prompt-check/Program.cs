using AIBotBridge;
using static AIBotBridge.ClaudePromptBindings;
Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR",null);
int n=0;
void Check(bool ok,string label){
    if(!ok)throw new Exception(label);
    n++; Console.WriteLine("PASS "+label);
}
const string good="""{"bindings":[{"context":"Help","bindings":{"ctrl+g":"help:dismiss"}}]}""";
var dir=Directory.CreateTempSubdirectory("prompt-fixture-");
string path=Path.Combine(dir.FullName,"keybindings.json");
ClaudePromptBindings Read(bool eligible=true)=>Capture(dir.FullName,eligible,long.MaxValue);
try {
    using(var none=Read())Check(none.Matches(null),"missing-file");
    File.WriteAllText(path,good);
    string? stamp;
    using(var first=Read()){
        stamp=first.Stamp;
        using var second=Read();
        Check(stamp!=null&&second.Matches(stamp)&&!second.Matches(null),"shared-unrelated");
        using var other=Read(false);
        Check(!other.Allowed,"not-reviewed");
        using var hot=Capture(dir.FullName,true,1);
        Check(!hot.Allowed,"post-start-change");
    }
    File.WriteAllText(path,good.Replace("ctrl+g","ctrl+l"));
    using(var changed=Read())Check(changed.Allowed&&!changed.Matches(stamp),"unrelated-replaced");
    File.Delete(path);
    using(var deleted=Read())Check(!deleted.Matches(stamp),"deleted");
    string[] keys={"enter","return","ctrl+m","ctrl+j","ctrl+x enter","escape","left","backspace","space","x","CTRL+G"};
    var bad=keys.Select(k=>(k,good.Replace("ctrl+g",k))).ToList();
    foreach(string ctx in new[]{"Unknown","Chat","Global","Footer","Confirmation","PermissionPrompt"})
        bad.Add((ctx,good.Replace("Help",ctx)));
    foreach(string action in new[]{"chat:submit","chat:queueSubmit","chat:sendNow","command:example","other"})
        bad.Add((action,good.Replace("help:dismiss",action)));
    bad.Add(("duplicate-key",good.Replace("\"ctrl+g\"","\"ctrl+g\":null,\"ctrl+g\"")));
    bad.Add(("duplicate-group",good.Replace("[{","[{\"context\":\"Help\",\"bindings\":{}},{")));
    bad.Add(("duplicate-root",good.Insert(1,"\"bindings\":[], ")));
    bad.Add(("duplicate-context",good.Replace("\"context\"","\"context\":\"Chat\",\"context\"")));
    bad.Add(("malformed","{"));
    bad.Add(("null-map",good.Replace("\"help:dismiss\"","null")));
    bad.Add(("large",new string(' ',16385)));
    foreach(var (name,json) in bad){
        File.WriteAllText(path,json);
        using var blocked=Read();
        Check(!blocked.Allowed&&!blocked.Matches(stamp),name);
    }
    File.Delete(path);
    Directory.CreateDirectory(path);
    using(var invalid=Read())Check(!invalid.Allowed,"not-file");
} finally {dir.Delete(true);}
bool Screen(string text,string footer="? for shortcuts",bool visible=true,int? x=null,int bottom=3,string prompt="❯ "){
    string[] rows={"────────",prompt+text,"────────",footer};
    return Prompt(y=>rows[y],0,bottom,1,x??(text.Length+2),visible,text);
}
Check(Screen("")&&Screen("sample")&&Screen("样本",x:6),"positive-caret");
foreach(var footer in new[]{"❯ selected footer","pending chord","mode change","","? for shortcuts   selected"})
    Check(!Screen("",footer)&&!Screen("sample",footer),"footer-"+footer);
Check(!Screen("sample",visible:false),"hidden");
Check(!Screen("sample",x:2),"suggestion");
Check(!Screen("sample",x:7),"cursor");
Check(!Screen("sample",bottom:4),"unknown-layout");
Check(!Screen("sample",prompt:"> "),"ambiguous-prompt");
Check(!Screen("sample "),"hidden-space");
Console.WriteLine($"TOTAL {n} synthetic");
