using Synvanta.Automation.Contracts.State;

namespace Synvanta.Automation.Contracts.Recovery;

public sealed record RecoveryPhaseResult(string Phase, string Outcome, string Detail, UtcInstant CompletedAt);

public sealed record RecoveryRun(
    RecoveryRunId Id,
    UtcInstant StartedAt,
    UtcInstant? CompletedAt,
    string Outcome,
    IReadOnlyList<RecoveryPhaseResult> Phases);

public interface IRecoveryManager
{
    ValueTask<bool> TryRecoverAsync(CancellationToken cancellationToken = default);

    ValueTask<RecoveryRun?> GetLatestRunAsync(CancellationToken cancellationToken = default);
}

public interface IRecoveryRepository
{
    ValueTask SaveAsync(RecoveryRun run, CancellationToken cancellationToken = default);

    ValueTask<RecoveryRun?> GetAsync(RecoveryRunId runId, CancellationToken cancellationToken = default);

    ValueTask<RecoveryRun?> GetLatestAsync(CancellationToken cancellationToken = default);
}