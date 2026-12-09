using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
namespace AIBotBridge;
internal static class PinnedAsciiResource {
    internal const string CanonicalSha256="92d026ae1bccc9b23208e4df85bc760b0081f3e343809c0fa38fca5a5c78460d";
    internal static byte[] CanonicalBytes(byte[] bytes)=>Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(bytes).Replace("\r\n","\n",StringComparison.Ordinal));
    internal static bool IsPinned(byte[] bytes) {
        var canonical=CanonicalBytes(bytes);
        if(canonical.Length!=17468||!Convert.ToHexString(SHA256.HashData(canonical)).Equals(CanonicalSha256,StringComparison.OrdinalIgnoreCase))return false;
        using var json=JsonDocument.Parse(canonical);
        return json.RootElement.GetProperty("fonts").EnumerateObject().Sum(p=>p.Value.GetProperty("glyphs").GetArrayLength())==285;
    }
}
