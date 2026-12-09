using System.Globalization;
using System.Text.Json;
using AIBotBridge;

static void Check(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
var catalog = JsonDocument.Parse(File.ReadAllText(args[0]));
int checkedKeys = 0;
foreach (var entry in catalog.RootElement.GetProperty("entries").EnumerateObject())
    foreach (string language in new[] { "zh-CN", "en" }) {
        Check(UiText.Get(entry.Name, language) == entry.Value.GetProperty(language).GetString(), "Native resource differs: " + entry.Name + "/" + language);
        checkedKeys++;
    }
Check(UiText.Normalize(null) == "zh-CN" && UiText.Normalize("fr") == "zh-CN", "Old/unknown setting fallback");
Check(!UiText.IsSupported("EN") && UiText.IsSupported("en"), "Persisted language values must be canonical");
var culture = CultureInfo.CurrentCulture;
UiText.Initialize("zh-CN"); Check(UiText.Get("common.save") == "保存", "Chinese startup");
UiText.Apply("en"); Check(UiText.Get("common.save") == "Save", "Apply must affect the current process immediately");
Check(CultureInfo.CurrentCulture == culture, "UI language changed numeric/date culture");
string content = "保存 / 会话 {1} / 音乐 🎵";
string formatted = UiText.Format("devices.remove_confirm", content);
Check(formatted.Contains(content, StringComparison.Ordinal), "Content was translated or recursively formatted");
UiText.Apply("zh-CN"); Check(UiText.Format("devices.remove_confirm", content).Contains(content, StringComparison.Ordinal), "Chinese content formatting");
Check(UiText.FormatFor("en","window.title",UiText.Message("gallery.browser"))=="AI-bot · Browse artworks","Explicit nested UI value did not use target language");
Check(UiText.FormatFor("zh-CN","window.title",UiText.Message("gallery.browser"))=="AI-bot · 浏览作品","Nested UI value lost Chinese language");
Check(UiText.FormatFor("en","gallery.metadata",content,UiText.Message("gallery.hd",1280,720))==content+" · HD original 1280×720","Nested UI formatting changed opaque content or recursively expanded placeholders");
Check(UiText.Get("unknown.key", "en") == "unknown.key", "Missing resource fallback must be visible");
Console.WriteLine($"DESKTOP_UI_PORTABLE_OK resources={checkedKeys} immediate_switch opaque_parameters invariant_culture");
