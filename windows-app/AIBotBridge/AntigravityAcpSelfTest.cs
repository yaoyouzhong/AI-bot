using System.Text.Json;

namespace AIBotBridge;

internal static class AntigravityAcpSelfTest
{
    private const string Initialize = """{"jsonrpc":"2.0","id":0,"result":{"protocolVersion":1,"agentInfo":{"name":"antigravity-acp-server","title":"Antigravity ACP Server"},"agentCapabilities":{"loadSession":true}}}""";
    private const string Session = """{"jsonrpc":"2.0","id":1,"result":{"sessionId":"fixture-only","contents":"private fixture"}}""";
    private static void Check(bool result, string detail) { if (!result) throw new InvalidOperationException("ACP self-test: " + detail); }

    internal static async Task RunAsync()
    {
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
        Console.WriteLine("""{"antigravityAcpSelfTest":"passed","fixture":"synthetic-stdio","realAccount":false,"modelInvocations":0}""");
    }
}
