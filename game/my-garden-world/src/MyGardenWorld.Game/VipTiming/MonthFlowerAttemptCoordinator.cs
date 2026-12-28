using MyGardenWorld.Rules.VipTiming;

namespace MyGardenWorld.Game.VipTiming;

public enum MonthFlowerAttemptCoordinatorStatus { Applied = 0, Rejected = 1, Unavailable = 2, PersistenceFailed = 3, PersistenceUnverified = 4 }

public sealed record MonthFlowerAttemptCoordinatorResult(MonthFlowerAttemptCoordinatorStatus Status, string Reason, MonthFlowerAttemptState? State);

/// <summary>
/// Serializes cooperating month-flower attempt transitions under the store's optional OS lease. No request is
/// dispatched, no outcome is classified and no external writer is assumed to honor the lock.
/// </summary>
public sealed class MonthFlowerAttemptCoordinator
{
    private readonly MonthFlowerAttemptFileStore _store;
    public MonthFlowerAttemptCoordinator(MonthFlowerAttemptFileStore store) => _store = store ?? throw new ArgumentNullException(nameof(store));

    public MonthFlowerAttemptCoordinatorResult Reserve(long flowerId) => Execute(state => MonthFlowerAttemptRules.Reserve(state, flowerId));
    public MonthFlowerAttemptCoordinatorResult MarkInFlight() => Execute(MonthFlowerAttemptRules.MarkInFlight);
    public MonthFlowerAttemptCoordinatorResult Settle(MonthFlowerAttemptOutcome outcome) => Execute(state => MonthFlowerAttemptRules.Settle(state, outcome));
    public MonthFlowerAttemptCoordinatorResult RollToNextCycle() => Execute(MonthFlowerAttemptRules.RollToNextCycle);

    private MonthFlowerAttemptCoordinatorResult Execute(Func<MonthFlowerAttemptState, MonthFlowerAttemptTransition> transition)
    {
        using var lease = _store.TryAcquireExclusiveLease(out var leaseError);
        if (lease is null) return new(MonthFlowerAttemptCoordinatorStatus.Unavailable, leaseError ?? "month-flower-attempt-lock-unavailable", null);
        var read = _store.Read();
        if (read.Status == MonthFlowerAttemptFileStatus.Invalid) return new(MonthFlowerAttemptCoordinatorStatus.Unavailable, read.Error ?? "month-flower-attempt-file-invalid", null);
        var before = read.Status == MonthFlowerAttemptFileStatus.Missing ? MonthFlowerAttemptRules.Empty : read.State!;
        if (!MonthFlowerAttemptRules.IsValid(before)) return new(MonthFlowerAttemptCoordinatorStatus.Unavailable, "month-flower-attempt-state-invalid", null);
        var next = transition(before);
        if (!next.Accepted) return new(MonthFlowerAttemptCoordinatorStatus.Rejected, next.Reason, before);
        try { _store.Write(next.State); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        { return new(MonthFlowerAttemptCoordinatorStatus.PersistenceFailed, "month-flower-attempt-persist-failed", null); }
        var verify = _store.Read();
        if (verify.Status != MonthFlowerAttemptFileStatus.Valid || !Equals(verify.State, next.State))
            return new(MonthFlowerAttemptCoordinatorStatus.PersistenceUnverified, "month-flower-attempt-persist-unverified", null);
        return new(MonthFlowerAttemptCoordinatorStatus.Applied, next.Reason, next.State);
    }
}
