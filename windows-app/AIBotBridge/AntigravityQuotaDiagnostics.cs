using System.Text.Json;
using System.Text.Json.Serialization;

namespace AIBotBridge;

internal enum AntigravityQuotaPhase { ResolveExecutable,Version,LoginStatus,Usage,Normalize }
internal enum AntigravityQuotaOutcome {
    Success,MissingExecutable,StartFailed,AccessDenied,NonzeroExit,Timeout,Cancelled,Revoked,NotSelected,Busy,NotDue,
    GuardRejected,OutputTooLarge,OutputReadFailed,UnsupportedVersion,LoginRequired,LegacyNotAuthorized,
    UnsupportedFormat,ProviderUnavailable,UnexpectedFailure
}
internal enum AntigravityQuotaSnapshotState { NoSnapshot,Fresh,Stale,Unavailable }
internal sealed record AntigravityQuotaPhaseReceipt(AntigravityQuotaPhase Phase,AntigravityQuotaOutcome Outcome,long ElapsedMs,int? ExitCode);
internal sealed record AntigravityQuotaDiagnostic(AntigravityQuotaOutcome Outcome,string? NormalizedStatus,IReadOnlyList<AntigravityQuotaPhaseReceipt> Phases,AntigravityQuotaSnapshotState SnapshotState=AntigravityQuotaSnapshotState.NoSnapshot,int KnownWindowCount=0)
{
    internal static AntigravityQuotaDiagnostic Empty(AntigravityQuotaOutcome outcome)=>new(outcome,null,[]);
    internal AntigravityQuotaDiagnostic WithSnapshot(AntigravityQuotaSnapshot? snapshot)=>this with {
        SnapshotState=snapshot is null?AntigravityQuotaSnapshotState.NoSnapshot:
            snapshot.UpdatedAt is null?AntigravityQuotaSnapshotState.Unavailable:
            snapshot.Stale?AntigravityQuotaSnapshotState.Stale:AntigravityQuotaSnapshotState.Fresh,
        KnownWindowCount=snapshot?.Groups.SelectMany(g=>g.Windows).Count(w=>w.Disabled!=true&&(w.RemainingPercent.HasValue||w.RemainingCount.HasValue))??0
    };
    internal AntigravityQuotaPhaseReceipt? Failure=>Phases.LastOrDefault(p=>p.Outcome!=AntigravityQuotaOutcome.Success);
    internal static string PhaseId(AntigravityQuotaPhase phase)=>JsonNamingPolicy.SnakeCaseLower.ConvertName(phase.ToString());
    internal static string OutcomeId(AntigravityQuotaOutcome outcome)=>JsonNamingPolicy.SnakeCaseLower.ConvertName(outcome.ToString());
    internal static string Json(AntigravityQuotaDiagnostic value)=>JsonSerializer.Serialize(value,new JsonSerializerOptions{
        PropertyNamingPolicy=JsonNamingPolicy.CamelCase,
        Converters={new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower)}
    });
}
internal sealed record AntigravityQuotaPhaseBudgets(TimeSpan Version,TimeSpan Login,TimeSpan Usage)
{
    // No aggregate short budget that consumes a later command's time.
    internal static AntigravityQuotaPhaseBudgets Production {get;}=new(TimeSpan.FromSeconds(5),TimeSpan.FromSeconds(10),TimeSpan.FromSeconds(30));
    internal TimeSpan For(AntigravityQuotaPhase phase)=>phase switch {
        AntigravityQuotaPhase.Version=>Version,AntigravityQuotaPhase.LoginStatus=>Login,AntigravityQuotaPhase.Usage=>Usage,
        _=>throw new ArgumentOutOfRangeException(nameof(phase))
    };
}
