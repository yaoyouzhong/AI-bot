using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace AIBotBridge;

internal static class MigrationRegressionSelfTest
{
    private static void Require(bool value,string name) { if(!value)throw new InvalidOperationException(name); }
    internal static async Task RunAsync()
    {
        var now=DateTimeOffset.Now;
        var original=LegacyPetImport.Read(Path.Combine(AppContext.BaseDirectory,"TestFixtures","claude_sprite.h"),"claude");
        using(var colors=original.BitmapAt(0))
            Require(colors.GetPixel(0,0).ToArgb()==Color.Red.ToArgb()&&colors.GetPixel(1,0).G==255&&colors.GetPixel(2,0).ToArgb()==Color.Blue.ToArgb(),"legacy pre-swapped RGB primary colors");
        var signals=new ActivitySignals();var idle=new ToolState("idle",0);
        Require(signals.Record("claude","PermissionRequest",at:now),"permission accepted");
        Require(signals.Apply("claude",idle,now).NeedsInput,"attention on");
        Require(!signals.Apply("claude",idle,now.AddMinutes(5)).NeedsInput,"attention expires");
        signals.Record("claude","PreToolUse",at:now);
        Require(signals.Apply("claude",idle,now).NeedsInput&&signals.Apply("claude",idle,now).State=="working","unbound work preserves attention");
        signals.Record("claude","Stop",at:now);
        Require(signals.Apply("claude",idle,now).NeedsInput&&!signals.Apply("claude",idle,now).CompletionActive,"unbound stop preserves attention without inventing completion");
        signals.Record("claude","UserPromptSubmit",at:now);
        Require(!signals.Apply("claude",idle,now).NeedsInput,"new prompt clears attention");
        signals.Record("codex","Stop",at:now);
        Require(!signals.Apply("codex",idle,now).CompletionActive,"Stop is not completion");
        signals.Record("codex","TaskComplete",at:now);
        Require(signals.Apply("codex",new("working",0),now).CompletionActive,"completion active");
        Require(signals.Apply("codex",new("working",1),now.AddSeconds(1)).CompletionActive,"stale working does not erase completion");
        Require(signals.Apply("codex",new("working",20),now.AddSeconds(20)).CompletionActive,"old working remains settled");
        signals.Acknowledge();Require(!signals.Apply("codex",idle,now).CompletionActive,"ack clears");
        signals.Record("codex","TaskComplete",at:now.AddSeconds(2));signals.Apply("codex",idle,now.AddSeconds(2));
        signals.Record("codex","PreToolUse",at:now.AddSeconds(3));Require(!signals.Apply("codex",idle,now.AddSeconds(3)).CompletionActive,"new work clears");
        Require(!signals.Record("unknown","TaskComplete"),"unknown agent rejected");
        string Row(object message,DateTimeOffset? at=null)=>JsonSerializer.Serialize(new{timestamp=(at??now).ToString("O"),message});
        var rows=new[]{ Row(new{model="qwen3",usage=new{input_tokens=10,output_tokens=20,cache_creation_input_tokens=30,cache_read_input_tokens=40}}),Row(new{model="claude-sonnet",usage=new{input_tokens=7,output_tokens=3}}),Row(new{model="qwen3",usage=new{input_tokens=999}},now.AddDays(-1)),Row(new{model="qwen3",usage=new{input_tokens="bad"}}),"[1,2]","{broken"};
        var usage=LocalUsageReader.Parse(rows,false,now);
        Require(usage["alibaba"].TokensToday==100&&usage["claude"].TokensToday==10,"local provider/day/cache accounting");
        string Codex(long count)=>JsonSerializer.Serialize(new{timestamp=now.ToString("O"),payload=new{type="token_count",info=new{total_token_usage=new{total_tokens=count}}}});
        Require(LocalUsageReader.Parse(new[]{Codex(100),Codex(110),Codex(110)},true,now)["codex"].TokensToday==110,"codex cumulative dedup");

        CheckUsageAppends(now);

        byte[] bytes=[0,1,127,128,255];var resource=new ResourcePayload(BinaryResourceKind.ClaudePetAnimation,1,bytes);
        var crc=BinaryResourceProtocol.Crc32(bytes);var path=$"/resources/10/{crc}";
        Require(LanResourceCatalog.Respond(path,[resource]).Body.SequenceEqual(bytes),"binary bytes unchanged");
        Require(LanResourceCatalog.Respond($"/resources/10/{crc^1}",[resource]).Status.StartsWith("409"),"stale revision refused");
        Require(LanResourceCatalog.Respond("/resources/../../secret",[resource]).Status.StartsWith("404"),"path traversal refused");
        var listener=new TcpListener(IPAddress.Loopback,0);listener.Start();var port=((IPEndPoint)listener.LocalEndpoint).Port;listener.Stop();
        const string token="migration-test-only-token-never-production";
        using var stop=new CancellationTokenSource();int reads=0;
        var server=new LanStatusServer(new(IPAddress.Loopback,port,token),()=>{reads++;return [resource];});
        var run=server.RunAsync(SessionActivityReader.Capture,stop.Token);
        try
        {
            using var http=new HttpClient{BaseAddress=new Uri($"http://127.0.0.1:{port}"),Timeout=TimeSpan.FromSeconds(10)};
            using(var rejected=await http.GetAsync("/resources"))Require(rejected.StatusCode==HttpStatusCode.Unauthorized&&reads==0,"auth before resource reads");
            http.DefaultRequestHeaders.Add("X-AIBot-Token",token);
            using(var catalog=JsonDocument.Parse(await http.GetStringAsync("/resources")))Require(catalog.RootElement.GetProperty("resources")[0].GetProperty("crc").GetUInt32()==crc,"catalog CRC");
            Require((await http.GetByteArrayAsync(path)).SequenceEqual(bytes),"LAN actual binary response");
        }
        finally {stop.Cancel();await run;}
        listener=new TcpListener(IPAddress.Loopback,0);listener.Start();port=((IPEndPoint)listener.LocalEndpoint).Port;listener.Stop();
        using var localStop=new CancellationTokenSource();var local=new LocalStatusServer(port);var localRun=local.RunAsync(SessionActivityReader.Capture,localStop.Token);
        try
        {
            using var http=new HttpClient{BaseAddress=new Uri($"http://127.0.0.1:{port}"),Timeout=TimeSpan.FromSeconds(10)};
            using(var response=await http.PostAsync("/event",new StringContent("{\"agent\":\"claude\",\"event\":\"PermissionRequest\",\"message\":\"等待批准\"}",Encoding.UTF8,"application/json")))Require(response.IsSuccessStatusCode,"UTF8 hook accepted");
            using(var response=await http.PostAsync("/event",new StringContent("{\"agent\":42,\"event\":true}")))Require(!response.IsSuccessStatusCode,"invalid fields rejected without crash");
            http.DefaultRequestHeaders.Add("Origin","https://example.invalid");
            using(var response=await http.PostAsync("/completion/ack",new StringContent("")))Require(!response.IsSuccessStatusCode,"browser mutation rejected");
        }
        finally {localStop.Cancel();await localRun;}
        Console.WriteLine("MIGRATION_REGRESSION_OK signals tokens LAN-resource-auth-CRC loopback-hooks");
    }

    private static void CheckUsageAppends(DateTimeOffset now)
    {
        var root = Directory.CreateTempSubdirectory("aibot-usage-test-");
        try
        {
            var claude = root.CreateSubdirectory("claude").FullName;
            var codex = root.CreateSubdirectory("codex").FullName;
            var file = Path.Combine(claude, "active.jsonl");
            var codexFile = Path.Combine(codex, "active.jsonl");
            string Row(long tokens, DateTimeOffset? at = null) => JsonSerializer.Serialize(new {
                timestamp = (at ?? now).ToString("O"), message = new {model="claude-test", usage=new {input_tokens=tokens}} });
            string Count(long tokens) => JsonSerializer.Serialize(new {
                timestamp=now.ToString("O"), payload=new {type="token_count",info=new {total_token_usage=new {total_tokens=tokens}}} });
            var reader = new LocalUsageReader();
            long Total(string key) => reader.Capture(claude, codex, now).GetValueOrDefault(key)?.TokensToday ?? 0;

            File.WriteAllText(file, Row(3) + "\r\n" + Row(4)[..12], new UTF8Encoding(true));
            Require(Total("claude") == 3, "partial record excluded");
            File.AppendAllText(file, Row(4)[12..]);
            Require(Total("claude") == 7 && Total("claude") == 7, "unterminated full JSON counted once");
            File.AppendAllText(file, "\n" + Row(5) + "\n");
            Require(Total("claude") == 12, "append commits previous provisional line once");

            File.WriteAllText(codexFile, Count(20) + "\n");
            Require(Total("codex") == 20, "first cumulative sample");
            File.AppendAllText(codexFile, Count(18) + "\n" + Count(22) + "\n");
            Require(Total("codex") == 22, "cumulative maximum across append");
            File.WriteAllText(Path.Combine(codex, "second.jsonl"), Count(7));
            Require(Total("codex") == 29, "independent sessions summed");

            File.WriteAllText(file, Row(8));
            Require(Total("claude") == 8, "truncation discards old totals");
            string replacement = Path.Combine(claude, "rotate.tmp");
            File.WriteAllText(replacement, Row(9));
            File.SetLastWriteTimeUtc(replacement, File.GetLastWriteTimeUtc(file));
            File.Move(replacement, file, true);
            Require(Total("claude") == 9, "same length and timestamp replacement changes identity");
            File.WriteAllText(file, Row(15) + "\n" + Row(2));
            Require(Total("claude") == 17, "rewrite and regrowth replace prior totals");

            string padding = "{\"trace\":\"" + new string('x', 2048) + "\"}\n";
            string body = padding + Row(7) + "\n" + string.Concat(Enumerable.Repeat(padding, 5));
            File.WriteAllText(file, body);
            Require(Total("claude") == 7, "checkpoint established before interior rewrite");
            File.WriteAllText(file, body.Replace(Row(7), Row(9)) + Row(2) + "\n");
            _ = Total("claude");
            Require(reader.Capture(claude, codex, now.AddMinutes(3))["claude"].TokensToday == 11,
                "periodic full scan reconciles a rewrite outside the sampled windows");

            using (var handle = File.OpenHandle(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                var stamp = SessionLogStamp.Read(handle);
                File.WriteAllText(replacement, Row(12));
                File.Move(file, Path.Combine(claude, "detached.tmp"));
                File.Move(replacement, file);
                bool rejected = false;
                try { stamp.VerifyCurrent(handle, file); }
                catch (IOException) { rejected = true; }
                Require(rejected, "reader must reject a detached log after path replacement");
            }
            Require(Total("claude") == 12, "the next scan reads the replacement instead of the detached log");
            using (var handle = File.OpenHandle(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                var stamp = SessionLogStamp.Read(handle);
                File.WriteAllText(file, Row(5));
                bool rejected = false;
                try { stamp.VerifyCurrent(handle, file); }
                catch (IOException) { rejected = true; }
                Require(rejected, "reader must reject an in-place rewrite that overlaps a scan");
            }
            File.WriteAllText(file, Row(6) + "\n", Encoding.Unicode);
            Require(Total("claude") == 6, "legacy UTF-16 BOM");
            File.AppendAllText(file, Row(2) + "\n", Encoding.Unicode);
            Require(Total("claude") == 8, "legacy encoding append");
            var tomorrow = now.AddDays(1);
            File.AppendAllText(file, Row(13, tomorrow) + "\n", Encoding.Unicode);
            File.SetLastWriteTime(file, tomorrow.LocalDateTime);
            Require(reader.Capture(claude, codex, tomorrow)["claude"].TokensToday == 13, "new local day rebuilds totals");
        }
        finally { root.Delete(true); }
    }
}
