using MyGardenWorld.Rules.Cultivation;

namespace MyGardenWorld.Game.Cultivation;

public enum CultivationAttemptCoordinatorStatus { Applied = 0, Rejected = 1, Unavailable = 2, PersistenceFailed = 3, PersistenceUnverified = 4 }

public sealed record CultivationAttemptCoordinatorResult(CultivationAttemptCoordinatorStatus Status, string Reason, CultivationAttemptState? State);

/// <summary>
/// Serializes cooperating cultivation attempt transitions under the optional OS lease. The kind is part of the
/// durable state and must match every call. No request is created or sent and no receipt is classified.
/// </summary>
public sealed class CultivationAttemptCoordinator
{
    private readonly CultivationAttemptFileStore _store;
    public CultivationAttemptCoordinator(CultivationAttemptFileStore store) => _store = store ?? throw new ArgumentNullException(nameof(store));

    public CultivationAttemptCoordinatorResult Reserve(CultivationChainKind kind, long flowerId) => Execute(kind, state => CultivationAttemptRules.Reserve(state, flowerId));
    public CultivationAttemptCoordinatorResult MarkInFlight(CultivationChainKind kind) => Execute(kind, CultivationAttemptRules.MarkInFlight);
    public CultivationAttemptCoordinatorResult Settle(CultivationChainKind kind, CultivationAttemptOutcome outcome) => Execute(kind, state => CultivationAttemptRules.Settle(state, outcome));
    public CultivationAttemptCoordinatorResult RollRound(CultivationChainKind kind) => Execute(kind, CultivationAttemptRules.RollRound);
    public CultivationAttemptCoordinatorResult RollDay(CultivationChainKind kind) => Execute(kind, CultivationAttemptRules.RollDay);

    private CultivationAttemptCoordinatorResult Execute(CultivationChainKind kind, Func<CultivationAttemptState, CultivationAttemptTransition> transition)
    {
        if (kind is not (CultivationChainKind.Start or CultivationChainKind.Recv))
            return new(CultivationAttemptCoordinatorStatus.Rejected, "cultivation-attempt-kind-invalid", null);
        using var lease = _store.TryAcquireExclusiveLease(out var leaseError);
        if (lease is null) return new(CultivationAttemptCoordinatorStatus.Unavailable, leaseError ?? "cultivation-attempt-lock-unavailable", null);
        var read = _store.Read();
        if (read.Status == CultivationAttemptFileStatus.Invalid) return new(CultivationAttemptCoordinatorStatus.Unavailable, read.Error ?? "cultivation-attempt-file-invalid", null);
        var state = read.Status == CultivationAttemptFileStatus.Missing ? CultivationAttemptRules.Empty(kind) : read.State!;
        if (!CultivationAttemptRules.IsValid(state)) return new(CultivationAttemptCoordinatorStatus.Unavailable, "cultivation-attempt-state-invalid", null);
        if (state.Kind != kind) return new(CultivationAttemptCoordinatorStatus.Unavailable, "cultivation-attempt-kind-mismatch", null);
        var next = transition(state);
        if (!next.Accepted) return new(CultivationAttemptCoordinatorStatus.Rejected, next.Reason, state);
        if (Equals(next.State, state)) return new(CultivationAttemptCoordinatorStatus.Applied, next.Reason, state);
        try { _store.Write(next.State); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        { return new(CultivationAttemptCoordinatorStatus.PersistenceFailed, "cultivation-attempt-persist-failed", null); }
        var verify = _store.Read();
        if (verify.Status != CultivationAttemptFileStatus.Valid || !Equals(verify.State, next.State))
            return new(CultivationAttemptCoordinatorStatus.PersistenceUnverified, "cultivation-attempt-persist-unverified", null);
        return new(CultivationAttemptCoordinatorStatus.Applied, next.Reason, next.State);
    }
}
