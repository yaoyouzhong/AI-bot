using System.Globalization;
using System.Resources;
using System.Text.RegularExpressions;

namespace AIBotBridge;

/// Only explicit UI resource lookups are translated. Content and wire values never enter this class.
internal static partial class UiText
{
    internal sealed record Value(string Key, object?[] Arguments);
    internal static Value Message(string key, params object?[] arguments) => new(key, arguments);
    internal const string SettingKey = "ui_language";
    private static string _language = "zh-CN";
    internal static string Language => Volatile.Read(ref _language);
    private static readonly ResourceManager Resources = new("AIBotBridge.Resources.DesktopUi", typeof(UiText).Assembly);
    private static readonly Regex Placeholder = new(@"\{(\d+)\}", RegexOptions.CultureInvariant);
    internal static bool IsSupported(string? value) => value is "zh-CN" or "en";
    internal static string Normalize(string? value) => IsSupported(value) ? value! : "zh-CN";
    // Called once when the normal tray starts. Apply refreshes explicit bindings after a successful save.
    internal static void Initialize(string? value) => Volatile.Write(ref _language, Normalize(value));
    static partial void RefreshBindings();
    internal static void Apply(string language)
    {
        if (!IsSupported(language)) throw new ArgumentException(nameof(language));
        Initialize(language);
        RefreshBindings();
    }
    internal static string Get(string key, string? language = null) =>
        Resources.GetString(key, CultureInfo.GetCultureInfo(Normalize(language ?? Language)))
        ?? Resources.GetString(key, CultureInfo.InvariantCulture) ?? key;
    internal static string Format(string key, params object?[] arguments) => FormatFor(Language, key, arguments);
    internal static string FormatFor(string language, string key, params object?[] arguments) =>
        Placeholder.Replace(Get(key, language), match => {
            int index = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
            if(index>=arguments.Length)return match.Value;
            return arguments[index] is Value value?FormatFor(language,value.Key,value.Arguments):Convert.ToString(arguments[index],CultureInfo.InvariantCulture)??"";
        });
}
