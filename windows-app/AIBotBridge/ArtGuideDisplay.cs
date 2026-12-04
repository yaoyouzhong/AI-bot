namespace AIBotBridge;

// Display composition only: the guide and the device/package wire stay unchanged.
internal static class ArtGuideDisplay
{
    internal static string Introduction(string? brief, string? overview)
    {
        string b = brief?.Trim() ?? "", o = overview?.Trim() ?? "";
        // Only suppress a literal, complete leading summary. Never delete a
        // substring from overview or infer equivalence from similar wording.
        bool repeated = b.Length > 0 && o.StartsWith(b, StringComparison.Ordinal) &&
            (o.Length == b.Length || "。！？.!?".Contains(b[^1]) || " \t\r\n".Contains(o[b.Length]));
        if (repeated || b.Length == 0) return o.Length == 0 ? "此图库尚未提供作品简介。" : overview!;
        if (o.Length == 0) return brief!;
        return brief + Environment.NewLine + Environment.NewLine + overview;
    }
}
