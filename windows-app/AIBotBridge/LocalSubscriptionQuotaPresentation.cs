using System.Globalization;
using AIBotBridge.MigratedDomestic;

namespace AIBotBridge;

// Read-only presentation of the existing quota service. No account/API/key
// discovery or additional request scheduling is introduced by this surface.
internal sealed record LocalSubscriptionQuotaAccess(
    Func<QuotaSnapshot?> Capture,
    Func<IReadOnlyDictionary<string,ProviderConfigurationStatus>> Configuration,
    Func<string,ProviderConfigurationStatus> ReadLocalConfiguration,
    Func<bool> GoogleSelected,
    Func<Task> RefreshGoogle,
    Func<AntigravityQuotaDiagnostic?>? Diagnostic=null);

internal static class LocalSubscriptionQuotaPresentation
{
    internal const string Unknown = "—";
    internal static string Amount(double? percent,double? count,bool disabled,string unavailable)
    {
        if(disabled)return unavailable;
        if(percent.HasValue&&count.HasValue)return Unknown;
        if(percent is double p&&double.IsFinite(p)&&p is >=0 and <=100)
            return Number(p)+"%";
        if(count is double n&&double.IsFinite(n)&&n>=0)return Number(n);
        return Unknown;
    }
    private static string Number(double value)=>value is >0 and <0.01?"<0.01":value.ToString("0.##",CultureInfo.InvariantCulture);
    // Codex and Claude publish *used* percentages. Do not assume a 5-hour
    // or weekly cycle if the provider omitted the duration or supplied another one.
    internal static (string FiveHour,string Weekly) MainUsed(ProviderQuotaSnapshot? quota)
        =>(quota?.PrimaryWindowSeconds==18000?Amount(quota.PrimaryPercent,null,false,Unknown):Unknown,
           quota?.WeeklyWindowSeconds==604800?Amount(quota.WeeklyPercent,null,false,Unknown):Unknown);
    // Google reports remaining quota of shared model groups. The overview
    // represents only the Gemini group, never another model or Gemini API balance.
    internal static (string FiveHour,string Weekly) GeminiRemaining(AntigravityQuotaSnapshot? quota,string unavailable)
    {
        var group=quota?.Groups.SingleOrDefault(g=>g.Id=="gemini");
        string Window(int seconds){
            var w=group?.Windows.SingleOrDefault(w=>w.DurationSeconds==seconds);
            return w is null?Unknown:Amount(w.RemainingPercent,w.RemainingCount,w.Disabled==true,unavailable);
        }
        return (Window(18000),Window(604800));
    }
}
