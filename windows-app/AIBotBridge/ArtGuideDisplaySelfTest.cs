namespace AIBotBridge;

internal static class ArtGuideDisplaySelfTest
{
    internal static void Run()
    {
        var cases = new (string? Brief,string? Overview,string Expected)[] {
            ("简介。", "简介。独有背景。\n\n年代：明\r材质：纸本\r\n收藏：馆藏", "简介。独有背景。\r\n\r\n年代：明\r\n材质：纸本\r\n收藏：馆藏"),
            ("独立简介。", "另一段。\n\n年代：明", "独立简介。\r\n\r\n另一段。\r\n\r\n年代：明"),
            ("首行\r\n次行。", "首行\n次行。独有后缀。", "首行\r\n次行。独有后缀。"),
            ("首行\r次行。", null, "首行\r\n次行。"),
            (null, "首行\n次行。", "首行\r\n次行。"),
            ("art", "artifact", "art\r\n\r\nartifact"),
            ("相同。", "前文。相同。", "相同。\r\n\r\n前文。相同。"),
            ("相同", "相同 背景", "相同 背景"),
            ("相同", "相同", "相同"),
            ("  ", " \n ", "此图库尚未提供作品简介。")
        };
        foreach (var item in cases) {
            string actual = ArtGuideDisplay.Introduction(item.Brief,item.Overview);
            if(actual!=item.Expected)throw new Exception($"Introduction differs: {actual}");
            if(actual.Replace("\r\n", "").IndexOfAny(['\r','\n'])>=0)throw new Exception("Bare newline reached Windows display");
        }
        Console.WriteLine($"ART_GUIDE_INTRODUCTION_OK cases={cases.Length}; production formatter, metadata paragraphs, exact prefix deduplication, mixed line endings");
    }
}
