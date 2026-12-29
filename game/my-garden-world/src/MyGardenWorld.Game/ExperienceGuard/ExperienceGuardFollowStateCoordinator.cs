using MyGardenWorld.Rules.ExperienceGuard;

namespace MyGardenWorld.Game.ExperienceGuard;

/// <summary>
/// Durable follow-state coordinator. Applies pure state-machine transitions to the stored state and writes
/// only when the transition changes the state; invalid stored state or IO failures report Unavailable
/// without writing. It never observes, dispatches or confirms anything about the real game.
/// </summary>
public static class ExperienceGuardFollowStateCoordinator
{
    public enum CoordinatorOutcome
    {
        Applied = 0,
        Unchanged = 1,
        Unavailable = 2,
    }

    public static (CoordinatorOutcome Outcome, FollowStateTransition? Transition) ApplyAuthoritativeObservation(
        IExperienceGuardFollowStateStore store, long observedLevel, decimal? observedCurrentExp,
        decimal? observedRequiredExp, decimal? actualExpDelta, decimal? deduplicatedDelta,
        ExperienceGuardFollowPolicy? policy = null)
    {
        if (store is null) return (CoordinatorOutcome.Unavailable, null);
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return (CoordinatorOutcome.Unavailable, null);
        var read = store.Read();
        if (read.Status == ExperienceGuardFollowStateFileStatus.Invalid) return (CoordinatorOutcome.Unavailable, null);
        var current = read.Status == ExperienceGuardFollowStateFileStatus.Valid ? read.State! : ExperienceGuardFollowState.Initial();
        var transition = ExperienceGuardFollowStateMachine.ApplyAuthoritativeObservation(current, observedLevel, observedCurrentExp,
            observedRequiredExp, actualExpDelta, deduplicatedDelta, policy);
        if (transition.State.Equals(current)) return (CoordinatorOutcome.Unchanged, transition);
        return TryWriteAndVerify(store, transition.State) ? (CoordinatorOutcome.Applied, transition) : (CoordinatorOutcome.Unavailable, null);
    }

    public static (CoordinatorOutcome Outcome, FollowStateTransition? Transition) TryManualRearm(
        IExperienceGuardFollowStateStore store, bool confirmed, long ceilingLevel)
    {
        if (store is null) return (CoordinatorOutcome.Unavailable, null);
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return (CoordinatorOutcome.Unavailable, null);
        var read = store.Read();
        if (read.Status == ExperienceGuardFollowStateFileStatus.Invalid) return (CoordinatorOutcome.Unavailable, null);
        var current = read.Status == ExperienceGuardFollowStateFileStatus.Valid ? read.State! : ExperienceGuardFollowState.Initial();
        var transition = ExperienceGuardFollowStateMachine.TryManualRearm(current, confirmed, ceilingLevel);
        if (transition.State.Equals(current)) return (CoordinatorOutcome.Unchanged, transition);
        return TryWriteAndVerify(store, transition.State) ? (CoordinatorOutcome.Applied, transition) : (CoordinatorOutcome.Unavailable, null);
    }

    private static bool TryWriteAndVerify(IExperienceGuardFollowStateStore store, ExperienceGuardFollowState next)
    {
        try { store.Write(next); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException) { return false; }
        var read = store.Read();
        return read.Status == ExperienceGuardFollowStateFileStatus.Valid && read.State is not null && read.State.Equals(next);
    }
}
