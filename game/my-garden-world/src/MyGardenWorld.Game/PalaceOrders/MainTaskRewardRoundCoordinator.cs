using MyGardenWorld.Rules.PalaceOrders;

namespace MyGardenWorld.Game.PalaceOrders;

/// <summary>
/// Local coordinator for the durable main-task reward round budget. It persists only the states the pure
/// <see cref="MainTaskRewardRoundRules"/> transitions produce; rejected transitions and invalid stored state
/// or IO failures report Unavailable without writing. It never sends a claim or confirms a reward.
/// </summary>
public static class MainTaskRewardRoundCoordinator
{
    public enum CoordinatorOutcome
    {
        Applied = 0,
        Rejected = 1,
        Unavailable = 2,
    }

    public static CoordinatorOutcome Reserve(MainTaskRewardRoundFileStore store, long taskId)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        return Apply(store, current => MainTaskRewardRoundRules.Reserve(current, taskId));
    }

    public static CoordinatorOutcome MarkInFlight(MainTaskRewardRoundFileStore store)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        return Apply(store, MainTaskRewardRoundRules.MarkInFlight);
    }

    public static CoordinatorOutcome Settle(MainTaskRewardRoundFileStore store, MainTaskRewardRoundOutcome outcome)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        return Apply(store, state => MainTaskRewardRoundRules.Settle(state, outcome));
    }

    public static CoordinatorOutcome RollToNextRound(MainTaskRewardRoundFileStore store)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        return Apply(store, MainTaskRewardRoundRules.RollToNextRound);
    }

    private static CoordinatorOutcome Apply(MainTaskRewardRoundFileStore store, Func<MainTaskRewardRoundState?, MainTaskRewardRoundTransition> transition)
    {
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status == MainTaskRewardRoundFileStatus.Invalid) return CoordinatorOutcome.Unavailable;
        var current = read.Status == MainTaskRewardRoundFileStatus.Valid ? read.State! : MainTaskRewardRoundRules.Empty;
        var next = transition(current);
        if (!next.Accepted) return CoordinatorOutcome.Rejected;
        try { store.Write(next.State); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException) { return CoordinatorOutcome.Unavailable; }
        var verify = store.Read();
        return verify.Status == MainTaskRewardRoundFileStatus.Valid && verify.State is not null && verify.State.Equals(next.State)
            ? CoordinatorOutcome.Applied
            : CoordinatorOutcome.Unavailable;
    }
}