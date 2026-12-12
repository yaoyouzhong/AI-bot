using System.Text;
using System.Text.Json;
using AIBotBridge;

using var fixture = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "desktop-wire-v1.json")));
var spec = fixture.RootElement;
var prefix = spec.GetProperty("prefix").GetString()!;
var sample = spec.GetProperty("sample").GetString()!;
var snapshot = new StatusSnapshot(1, "00:00:00", 0, 0, DateTimeOffset.UnixEpoch,
    new("working", 0), new("idle", 0), FollowApp: sample);
string Encode(string value) => prefix + DeviceStatusFrame.Create(snapshot with { FollowApp = value }).ToJsonString(JsonDefaults.Options);

// Pad after serialization. Swift and .NET may escape non-ASCII scalars differently.
int initial = Encoding.UTF8.GetByteCount(Encode(sample));
var lines = spec.GetProperty("statusLines");
if (lines.GetArrayLength() < 3) throw new InvalidDataException("Incomplete ESP boundary cases");
foreach (var row in lines.EnumerateArray())
{
    int bytes = row.GetProperty("bytes").GetInt32();
    bool accepted = row.GetProperty("accepted").GetBoolean();
    string value = sample + new string('x', bytes - initial);
    string line;
    try { line = Encode(value); }
    catch (InvalidOperationException ex) when (!accepted && ex.Message.Contains("6144-byte wire limit")) { continue; }
    if (!accepted || Encoding.UTF8.GetByteCount(line) != bytes)
        throw new InvalidDataException($"Unexpected ESP frame length at {bytes}");
    using var frame = JsonDocument.Parse(line[prefix.Length..]);
    if (frame.RootElement.GetProperty("data").GetProperty("followApp").GetString() != value)
        throw new InvalidDataException("Truncated ESP frame");
}
var rpc = spec.GetProperty("rpc");
if (Tab5RpcBinary.MailboxMaximum != rpc.GetProperty("mailbox").GetInt32() ||
    Tab5RpcBinary.RequestMaximum != rpc.GetProperty("request").GetInt32() ||
    Tab5RpcBinary.BulkData != rpc.GetProperty("bulk").GetInt32())
    throw new InvalidDataException("TAB5 RPC limits changed");
int bulk = rpc.GetProperty("bulk").GetInt32();
var payload = new byte[bulk];
payload[^1] = 0x5a;
var packet = Tab5RpcBinary.Pack("{}"u8.ToArray(), payload, response: false, bulk: true);
var opened = Tab5RpcBinary.Open(packet);
using (opened.Metadata)
    if (!opened.Data.Span.SequenceEqual(payload)) throw new InvalidDataException("Truncated TAB5 bulk payload");
try
{
    Tab5RpcBinary.Pack("{}"u8.ToArray(), new byte[bulk + 1], response: false, bulk: true);
    throw new InvalidDataException("Oversized TAB5 bulk payload accepted");
}
catch (ArgumentException ex) when (ex.Message == "rpc_binary_bounds") { }
Console.WriteLine($"DESKTOP_WIRE_OK ESP={lines.GetArrayLength()} TAB5=limits+bulk");
