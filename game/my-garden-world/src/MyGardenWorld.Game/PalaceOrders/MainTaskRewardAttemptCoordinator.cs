using MyGardenWorld.Rules.PalaceOrders;

namespace MyGardenWorld.Game.PalaceOrders;

public enum MainTaskAttemptCoordinatorStatus { Applied = 0, Rejected = 1, Unavailable = 2, PersistenceFailed = 3, PersistenceUnverified = 4 }

public sealed record MainTaskAttemptCoordinatorResult(MainTaskAttemptCoordinatorStatus Status, string Reason, MainTaskRewardAttemptLedgerState? State);

/// <summary>
/// Applies explicit main-task reward attempt transitions under the attempt store's cooperative OS lease.
/// It neither claims a reward nor confirms delivery and cannot dispatch gs.taskMain.recv.
/// </summary>
public sealed class MainTaskRewardAttemptCoordinator
{
    private readonly MainTaskRewardAttemptFileStore _store;
    public MainTaskRewardAttemptCoordinator(MainTaskRewardAttemptFileStore store) => _store = store ?? throw new ArgumentNullException(nameof(store));

    public MainTaskAttemptCoordinatorResult Reserve(long taskId) => Execute(state => MainTaskRewardAttemptRules.Reserve(state, taskId));
    public MainTaskAttemptCoordinatorResult MarkInFlight() => Execute(MainTaskRewardAttemptRules.MarkInFlight);
    public MainTaskAttemptCoordinatorResult Settle(MainTaskRewardRoundOutcome outcome) => Execute(state => MainTaskRewardAttemptRules.Settle(state, outcome));
    public MainTaskAttemptCoordinatorResult RollToNextRound() => Execute(MainTaskRewardAttemptRules.RollToNextRound);

    private MainTaskAttemptCoordinatorResult Execute(Func<MainTaskRewardAttemptLedgerState, MainTaskAttemptTransition> transition)
    {
        using var lease = _store.TryAcquireExclusiveLease(out var error);
        if (lease is null) return new(MainTaskAttemptCoordinatorStatus.Unavailable, error ?? "main-task-attempt-file-lock-unavailable", null);
        var read = _store.Read();
        if (read.Status == MainTaskAttemptLedgerFileStatus.Invalid) return new(MainTaskAttemptCoordinatorStatus.Unavailable, read.Error ?? "main-task-attempt-file-invalid", null);
        var state = read.Status == MainTaskAttemptLedgerFileStatus.Missing ? MainTaskRewardAttemptLedgerState.Empty : read.State!;
        if (!MainTaskRewardAttemptRules.IsValid(state)) return new(MainTaskAttemptCoordinatorStatus.Unavailable, "main-task-attempt-state-invalid", null);
        var next = transition(state);
        if (!next.Accepted) return new(MainTaskAttemptCoordinatorStatus.Rejected, next.Reason, state);
        if (Equals(next.State, state)) return new(MainTaskAttemptCoordinatorStatus.Applied, next.Reason, state);
        try { _store.Write(next.State); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        { return new(MainTaskAttemptCoordinatorStatus.PersistenceFailed, "main-task-attempt-persist-failed", null); }
        var verify = _store.Read();
        if (verify.Status != MainTaskAttemptLedgerFileStatus.Valid || !Equals(verify.State, next.State))
            return new(MainTaskAttemptCoordinatorStatus.PersistenceUnverified, "main-task-attempt-persist-unverified", null);
        return new(MainTaskAttemptCoordinatorStatus.Applied, next.Reason, next.State);
    }
}
