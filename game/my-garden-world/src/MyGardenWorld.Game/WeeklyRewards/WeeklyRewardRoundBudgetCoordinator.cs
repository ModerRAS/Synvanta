using MyGardenWorld.Rules.WeeklyRewards;

namespace MyGardenWorld.Game.WeeklyRewards;

public enum WeeklyRewardBudgetCoordinatorStatus { Applied = 0, Rejected = 1, Unavailable = 2, PersistenceFailed = 3, PersistenceUnverified = 4 }

public sealed record WeeklyRewardBudgetCoordinatorResult(WeeklyRewardBudgetCoordinatorStatus Status, string Reason, WeeklyRewardRoundState? State);

/// <summary>
/// Lease-coordinated mutation of one explicit round budget file. Operations are explicit caller decisions; no
/// dispatch, settlement observation, clock reset or failure cooldown is inferred here.
/// </summary>
public sealed class WeeklyRewardRoundBudgetCoordinator
{
    private readonly WeeklyRewardRoundBudgetFileStore _store;
    public WeeklyRewardRoundBudgetCoordinator(WeeklyRewardRoundBudgetFileStore store) => _store = store ?? throw new ArgumentNullException(nameof(store));

    public WeeklyRewardBudgetCoordinatorResult Reserve(WeeklyRewardActionIdentity? action) => Execute(state => WeeklyRewardRoundBudgetRules.Reserve(state, action));
    public WeeklyRewardBudgetCoordinatorResult MarkInFlight() => Execute(WeeklyRewardRoundBudgetRules.MarkInFlight);
    public WeeklyRewardBudgetCoordinatorResult Settle(WeeklyRewardRoundOutcome outcome) => Execute(state => WeeklyRewardRoundBudgetRules.Settle(state, outcome));
    public WeeklyRewardBudgetCoordinatorResult RollToNextRound() => Execute(WeeklyRewardRoundBudgetRules.RollToNextRound);

    private WeeklyRewardBudgetCoordinatorResult Execute(Func<WeeklyRewardRoundState, WeeklyRewardRoundTransition> transition)
    {
        using var lease = _store.TryAcquireExclusiveLease(out var leaseError);
        if (lease is null) return new(WeeklyRewardBudgetCoordinatorStatus.Unavailable, leaseError ?? "weekly-round-file-lock-unavailable", null);
        var read = _store.Read();
        if (read.Status == WeeklyRewardRoundBudgetFileStatus.Invalid) return new(WeeklyRewardBudgetCoordinatorStatus.Unavailable, read.Error ?? "weekly-round-file-invalid", null);
        var state = read.Status == WeeklyRewardRoundBudgetFileStatus.Missing ? WeeklyRewardRoundBudgetRules.Empty : read.State!;
        if (!WeeklyRewardRoundBudgetRules.IsValid(state)) return new(WeeklyRewardBudgetCoordinatorStatus.Unavailable, "weekly-round-state-invalid", null);
        var next = transition(state);
        if (!next.Accepted) return new(WeeklyRewardBudgetCoordinatorStatus.Rejected, next.Reason, state);
        if (Equals(next.State, state)) return new(WeeklyRewardBudgetCoordinatorStatus.Applied, next.Reason, state);
        try { _store.Write(next.State); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        { return new(WeeklyRewardBudgetCoordinatorStatus.PersistenceFailed, "weekly-round-persist-failed", null); }
        var verify = _store.Read();
        if (verify.Status != WeeklyRewardRoundBudgetFileStatus.Valid || !Equals(verify.State, next.State))
            return new(WeeklyRewardBudgetCoordinatorStatus.PersistenceUnverified, "weekly-round-persist-unverified", null);
        return new(WeeklyRewardBudgetCoordinatorStatus.Applied, next.Reason, next.State);
    }
}
