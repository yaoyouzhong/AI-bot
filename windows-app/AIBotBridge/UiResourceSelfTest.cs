using System.Collections;
using System.Globalization;
using System.Resources;
using System.Security.Cryptography;
using System.Text.Json;

namespace AIBotBridge;

internal static class UiResourceSelfTest
{
    // Read-only: run this exact installed executable, without starting the tray or loading settings.
    internal static void Run()
    {
        string expected=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"en","AIBotBridge.resources.dll"));
        var satellite=typeof(UiText).Assembly.GetSatelliteAssembly(CultureInfo.GetCultureInfo("en"));
        if(!File.Exists(expected)||!string.Equals(Path.GetFullPath(satellite.Location),expected,StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("English resources did not load from this application's en directory.");
        using var stream=satellite.GetManifestResourceStream("AIBotBridge.Resources.DesktopUi.en.resources")??throw new InvalidOperationException("English resource table missing.");
        using var reader=new ResourceReader(stream);int count=0;
        foreach(DictionaryEntry item in reader){if(item.Key is not string key||item.Value is not string value||UiText.Get(key,"en")!=value)throw new InvalidOperationException("English resource lookup mismatch.");count++;}
        if(UiText.Get("common.save","en")!="Save"||UiText.Get("common.save","zh-CN")!="保存")throw new InvalidOperationException("Explicit language lookup failed.");
        Console.WriteLine(JsonSerializer.Serialize(new {result="DESKTOP_UI_LOCAL_RESOURCES_OK",relativePath="en/AIBotBridge.resources.dll",englishEntries=count,sha256=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(expected))).ToLowerInvariant()}));
    }
}
