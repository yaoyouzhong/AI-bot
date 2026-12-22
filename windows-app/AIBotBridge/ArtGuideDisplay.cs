using System.Text;

namespace AIBotBridge;

// Display composition only: the guide and the device/package wire stay unchanged.
internal static class ArtGuideDisplay
{
    internal static string Introduction(string? brief, string? overview, string? displayTitle = null, bool orderDetails = false)
    {
        string b = LogicalLines(brief ?? "").Trim(), o = LogicalLines(overview ?? "").Trim();
        // Only suppress a literal, complete leading summary. Never delete a
        // substring from overview or infer equivalence from similar wording.
        bool repeated = b.Length > 0 && o.StartsWith(b, StringComparison.Ordinal) &&
            (o.Length == b.Length || "。！？.!?".Contains(b[^1]) || " \t\r\n".Contains(o[b.Length]));
        string text = repeated || b.Length == 0 ? (o.Length == 0 ? "此图库尚未提供作品简介。" : o)
            : o.Length == 0 ? b : b + "\n\n" + o;
        return (orderDetails ? ArrangeIntroduction(text, displayTitle) : text).Replace("\n", "\r\n");
    }


    private static string ArrangeIntroduction(string text, string? displayTitle)
    {
        static int Group(string line)
        {
            string t = line.TrimStart();
            if (t.StartsWith("馆藏原题：", StringComparison.Ordinal)) return 0;
            if (t.StartsWith("中文译名：", StringComparison.Ordinal) ||
                t.StartsWith("中文名：", StringComparison.Ordinal) ||
                t.StartsWith("馆录汉字题名：", StringComparison.Ordinal)) return 1;
            if (t.StartsWith("年代：", StringComparison.Ordinal) ||
                t.StartsWith("材质与形制：", StringComparison.Ordinal) ||
                t.StartsWith("尺寸：", StringComparison.Ordinal)) return 2;
            return 3;
        }
        string[] lines = LogicalLines(text).Split('\n');
        if (!lines.Any(line => Group(line) <= 2)) return text;
        var groups = Enumerable.Range(0, 4).Select(_ => new List<string>()).ToArray();
        foreach (string line in lines)
        {
            var group = groups[Group(line)];
            if (string.IsNullOrWhiteSpace(line) && (group.Count == 0 || string.IsNullOrWhiteSpace(group[^1])))
                continue;
            group.Add(line);
        }
        // One long catalog title was kept in the heading to stay under the guide wire limit.
        if (groups[0].Count == 0 && groups[1].Count != 0 && !string.IsNullOrWhiteSpace(displayTitle))
            groups[0].Add("馆藏原题：" + LogicalLines(displayTitle).Replace('\n', ' ').Trim());
        var titles = groups[0].Concat(groups[1]);
        string[] parts = [string.Join("\n", titles), string.Join("\n", groups[2]), string.Join("\n", groups[3]).Trim()];
        return string.Join("\n\n", parts.Where(part => !string.IsNullOrWhiteSpace(part)));
    }

    private static string LogicalLines(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n');

    // Work title + complete, regular punctuated Han clauses corroborate verse/couplet
    // structure. No punctuation, headings, marginalia or mixed compositions are guessed.
    private static readonly string[] VerseEnds = ["诗","詩","绝句","絶句","絕句","诗句","詩句","词","詞"];
    private static readonly string[] CoupletEnds = ["联","聯","联句","聯句"];
    private static readonly string[] ProseEnds = ["记","記","序","说","說","论","論"];
    private static readonly string[] Forms = ["（拓本）","(拓本)","扇面","轴","軸","卷","册","冊"];
    private const string VerseStops = "，。！？；";
    private const string SentenceStops = "。！？";
    private const string AmbiguousMarks = "「」『』“”‘’《》〈〉（）()【】[]〔〕\"'";
    private static bool Ends(string value, string[] endings) => endings.Any(e => value.EndsWith(e, StringComparison.Ordinal));
    private static string TitleForm(string? title)
    {
        string value = title?.Trim() ?? "";
        // Strip only a physical form suffix, retaining the literary designation.
        foreach (string form in Forms)
            if (value.EndsWith(form, StringComparison.Ordinal)) return value[..^form.Length];
        return value;
    }
    private static bool Han(Rune r) => r.Value is >= 0x3400 and <= 0x4dbf or >= 0x4e00 and <= 0x9fff
        or >= 0xf900 and <= 0xfaff or >= 0x20000 and <= 0x323af;
    private static bool Mark(Rune r, string set) => r.IsBmp && set.Contains((char)r.Value);
    internal static string OriginalBody(string? title, string text)
    {
        // The logical LF layout remains identical on both platforms. WinForms receives CRLF
        // only at the final control boundary. Existing line/paragraph boundaries win.
        string body = text.Replace("\r\n", "\n").Replace('\r', '\n');
        if (body.Contains('\n') || body.Contains('\u2028') || body.Contains('\u2029')) return body;
        string kind = TitleForm(title);
        bool couplet = Ends(kind, CoupletEnds), verse = Ends(kind, VerseEnds);
        Rune[] chars = body.EnumerateRunes().ToArray();
        if (couplet || verse)
        {
            var lines = new List<string>(); var sizes = new List<int>();
            int start = 0, count = 0;
            for (int i = 0; i < chars.Length; i++)
            {
                if (Han(chars[i])) { count++; continue; }
                if (Rune.IsWhiteSpace(chars[i])) continue;
                if (!Mark(chars[i], VerseStops) || count == 0) return body;
                lines.Add(string.Concat(chars[start..(i + 1)].Select(r => r.ToString())));
                sizes.Add(count); count = 0; start = i + 1;
            }
            // Require punctuation on every line, including the final one.
            if (count != 0 || sizes.Count == 0 || sizes.Any(n => n != sizes[0])) return body;
            bool confirmed = couplet ? sizes.Count == 2 && sizes[0] is >= 4 and <= 20
                : sizes.Count is 2 or 4 or 8 && sizes[0] is 5 or 7;
            if (confirmed) return string.Join("\n", lines) + string.Concat(chars[start..].Select(r => r.ToString()));
            return body;
        }
        // Visual blocks for explicit prose only, at existing sentence ends. A single
        // continuous text containing quotes/annotations or mixed structure stays untouched.
        if (!Ends(kind, ProseEnds) || kind.IndexOfAny("札帖牍牘信".ToCharArray()) >= 0 ||
            chars.Length < 160 || chars.Count(r => Mark(r, SentenceStops)) < 4 ||
            chars.Any(r => Mark(r, AmbiguousMarks))) return body;
        var output = new StringBuilder(body.Length + 32);
        int blockStart = 0;
        for (int i = 0; i < chars.Length; i++)
        {
            output.Append(chars[i].ToString());
            if (i - blockStart + 1 >= 100 && chars.Length - i - 1 >= 48 &&
                Mark(chars[i], SentenceStops) && Han(chars[i + 1]))
            { output.Append("\n\n"); blockStart = i + 1; }
        }
        return output.ToString();
    }

    internal static string Original(string? title, string? text, string? explanation)
    {
        if (string.IsNullOrWhiteSpace(text)) return "此作品暂无已核实原文。";
        string body = OriginalBody(title, text);
        if (!string.IsNullOrWhiteSpace(explanation))
            body += "\n\n" + explanation.Replace("\r\n", "\n").Replace('\r', '\n');
        // The native multiline EDIT control requires CRLF, unlike NSTextView.
        return body.Replace("\n", "\r\n");
    }
}
