"""Exercise the production C# capture adapter with an offline synthetic CLI."""
import argparse
from pathlib import Path
import shutil
import subprocess
import tempfile
from xml.sax.saxutils import escape

ROOT = Path(__file__).resolve().parents[1]
PROJECT = '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net8.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup>{links}</Project>'
FIXTURE = r'''
using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
string mode = Environment.GetEnvironmentVariable("AIBOT_FAKE_MODE")!;
string audit = Environment.GetEnvironmentVariable("AIBOT_FAKE_AUDIT")!;
string cwd = Directory.GetCurrentDirectory();
string quote = "\"" + cwd.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
void Require(bool ok) { if (!ok) Environment.Exit(71); }
Require(args.Length >= 7 && args[0] == "-c" && args[1] == "sqlite_home=" + quote &&
    args[2] == "-c" && args[3] == "log_dir=" + quote);
Require(Environment.GetEnvironmentVariable("HOME") == Environment.GetEnvironmentVariable("AIBOT_FAKE_HOME") &&
    Environment.GetEnvironmentVariable("CODEX_HOME") == Environment.GetEnvironmentVariable("AIBOT_FAKE_CODEX_HOME"));
Require(Directory.Exists("error.log"));
if (OperatingSystem.IsWindows()) {
    using var identity = WindowsIdentity.GetCurrent();
    var acl = new DirectoryInfo(cwd).GetAccessControl();
    Require(acl.AreAccessRulesProtected);
    var rules = acl.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().ToArray();
    Require(rules.Length > 0);
    foreach (var rule in rules) Require(!rule.IsInherited && rule.IdentityReference.Equals(identity.User));
} else {
    Require(File.GetUnixFileMode(cwd) == (UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute));
}
bool blocked = false;
try { File.AppendAllText("error.log", "synthetic account marker"); }
catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { blocked = true; }
Require(blocked);
File.AppendAllText("other-diagnostic.log", "synthetic marker");
File.AppendAllText(audit, JsonSerializer.Serialize(new { cwd, pid = Environment.ProcessId, command = args[4] }) + "\n");
if (args[4] == "cloud") {
    Require(args.Skip(4).SequenceEqual(new[]{"cloud","list","--json","--limit","20"}));
    File.WriteAllText("list-seen", "synthetic");
    if (mode == "nonzero") return 17;
    if (mode == "oversize") { Console.Write(new string('x', 300_000)); return 0; }
    if (mode == "timeout") { Thread.Sleep(30_000); return 0; }
    Console.Write("{\"tasks\":[]}"); return 0;
}
Require(args.Skip(4).SequenceEqual(new[]{"app-server","--listen","stdio://"}));
if (mode == "owner-timeout") { Thread.Sleep(30_000); return 0; }
if (mode == "owner-nonzero") return 18;
while (Console.ReadLine() is string line) {
    using var doc = JsonDocument.Parse(line);
    var request = doc.RootElement;
    string? method = request.GetProperty("method").GetString();
    if (method == "initialized") continue;
    var id = request.GetProperty("id").GetInt32();
    if (method == "initialize") Console.WriteLine(JsonSerializer.Serialize(new { id, result = new { } }));
    else if (method == "account/read") {
        Require(request.GetProperty("params").GetProperty("refreshToken").ValueKind == JsonValueKind.False);
        string workspace = mode == "switch" && File.Exists("list-seen") ? "changed" : "fake-workspace";
        Console.WriteLine(JsonSerializer.Serialize(new { id, result = new {
            account = new { type = "chatgpt" }, userId = "fake-user", workspaceRouting = new { chatgptAccountId = workspace }
        }}));
    } else return 19;
    Console.Out.Flush();
}
return 0;
'''
HARNESS = r'''
using AIBotBridge;
using System.Diagnostics;
using System.Text.Json;
void Require(bool ok, string name) { if (!ok) throw new Exception("Capture regression: " + name); }
string fixture = args[0], root = args[1], original = Path.Combine(root, "original-cwd");
Directory.CreateDirectory(original);
Directory.SetCurrentDirectory(original);
File.WriteAllText("error.log", "synthetic pre-existing sentinel");
string home = Path.Combine(root, "fake-home"), codexHome = Path.Combine(root, "fake-codex-home");
Directory.CreateDirectory(home); Directory.CreateDirectory(codexHome);
Environment.SetEnvironmentVariable("HOME", home);
Environment.SetEnvironmentVariable("CODEX_HOME", codexHome);
Environment.SetEnvironmentVariable("AIBOT_FAKE_HOME", home);
Environment.SetEnvironmentVariable("AIBOT_FAKE_CODEX_HOME", codexHome);
var seen = new HashSet<string>();
foreach (var (mode, count) in new[] { ("success",3),("nonzero",2),("oversize",2),("timeout",2),
    ("switch",3),("owner-timeout",1),("owner-nonzero",1) }) {
    string audit = Path.Combine(root, mode + ".jsonl");
    Environment.SetEnvironmentVariable("AIBOT_FAKE_MODE", mode);
    Environment.SetEnvironmentVariable("AIBOT_FAKE_AUDIT", audit);
    string? owner = "previous-fake-owner";
    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(mode.Contains("timeout") ? 4 : 12));
    var watch = Stopwatch.StartNew();
    bool success = false;
    try {
        var list = await Tab5CloudCli.ReadAsync(fixture, v => owner = v, deadline.Token);
        Require(System.Text.Encoding.UTF8.GetString(list) == "{\"tasks\":[]}", "empty list");
        success = true;
    } catch (Exception ex) when (ex is IOException or OperationCanceledException or UnauthorizedAccessException) { }
    Require(success == (mode == "success"), mode + " result");
    Require(success ? owner is not null : owner is null, mode + " owner purge");
    Require(watch.Elapsed < TimeSpan.FromSeconds(18), mode + " bounded");
    var records = File.ReadAllLines(audit).Select(line => JsonDocument.Parse(line)).ToArray();
    Require(records.Length == count, mode + " child count");
    string cwd = records[0].RootElement.GetProperty("cwd").GetString()!;
    Require(seen.Add(cwd) && cwd != original && !Directory.Exists(cwd), mode + " unique cleaned directory");
    Require(records.All(r => r.RootElement.GetProperty("cwd").GetString() == cwd), mode + " common cwd");
    foreach (var r in records) {
        int pid = r.RootElement.GetProperty("pid").GetInt32();
        try { using var process = Process.GetProcessById(pid); Require(process.HasExited, mode + " child exited"); }
        catch (ArgumentException) { }
        r.Dispose();
    }
    Require(File.ReadAllText("error.log") == "synthetic pre-existing sentinel", mode + " original cwd unchanged");
    Console.WriteLine("SYNTHETIC_CAPTURE_OK " + mode);
}
Tab5CloudActivitySelfTest.Run();
'''

def run(dotnet):
    with tempfile.TemporaryDirectory(prefix="aibot-cloud-capture-test-") as tmp:
        root = Path(tmp)
        fixture = root / "fixture"
        harness = root / "harness"
        for d in (fixture, harness):
            d.mkdir()
        (fixture / "Fixture.csproj").write_text(PROJECT.format(links=""))
        (fixture / "Program.cs").write_text(FIXTURE)
        names = ("Tab5CloudCli.cs", "Tab5CloudActivity.cs", "Tab5CloudActivitySelfTest.cs")
        links = "<ItemGroup>" + "".join(f'<Compile Include="{escape(str(ROOT / "windows-app/AIBotBridge" / n))}" />' for n in names) + "</ItemGroup>"
        (harness / "Harness.csproj").write_text(PROJECT.format(links=links))
        (harness / "Program.cs").write_text(HARNESS)
        for project in (fixture / "Fixture.csproj", harness / "Harness.csproj"):
            subprocess.run([dotnet, "build", str(project), "-c", "Release", "--nologo", "-v", "quiet"], check=True)
        output = fixture / "bin/Release/net8.0"
        executable = output / ("Fixture.exe" if __import__("os").name == "nt" else "Fixture")
        subprocess.run([dotnet, str(harness / "bin/Release/net8.0/Harness.dll"), str(executable), str(root)], check=True)

if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet", default=shutil.which("dotnet"), required=shutil.which("dotnet") is None)
    run(parser.parse_args().dotnet)
