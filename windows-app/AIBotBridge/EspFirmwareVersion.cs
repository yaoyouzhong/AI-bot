using System.Text.RegularExpressions;

namespace AIBotBridge;

internal static class EspFirmwareVersion
{
    internal const string Legacy = "版本未知（旧固件未上报）";
    internal const string Invalid = "固件版本上报无效";
    internal static string Read(string? value) => value is null ? Legacy :
        ReportedBase(value) is null ? Invalid : value;

    // Only device reports may carry a revision. Keep the full identity for display and rechecks.
    internal static string? ReportedBase(string value)
    {
        if (value.Length is < 5 or > 32 ||
            !Regex.IsMatch(value, @"\A(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(?:-R[1-9][0-9]*)?\z")) return null;
        int revision = value.IndexOf('-');
        string numeric = revision < 0 ? value : value[..revision];
        return Version.TryParse(numeric, out _) ? numeric : null;
    }
}
