using MyGardenWorld.Rules.FlowerUpgrade;

namespace MyGardenWorld.Game.FlowerUpgrade;

/// <summary>
/// Local coordinator for the durable flower upgrade attempt. Every transition goes only through the pure
/// <see cref="FlowerUpgradeAttemptRules"/>; accepted transitions are written and read back before the caller
/// may send. Invalid stored state or IO failures report Unavailable without writing. It never dispatches,
/// observes or confirms a level increase on its own.
/// </summary>
public static class FlowerUpgradeAttemptCoordinator
{
    public enum CoordinatorOutcome
    {
        Applied = 0,
        Rejected = 1,
        Unavailable = 2,
    }

    public static CoordinatorOutcome Create(FlowerUpgradeAttemptFileStore store, long attemptId, long flowerId, int fromLevel, FlowerUpgradeCostRow? cost)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status == FlowerUpgradeAttemptFileStatus.Invalid) return CoordinatorOutcome.Unavailable;
        if (read.Attempt is not null) return CoordinatorOutcome.Rejected;
        var transition = FlowerUpgradeAttemptRules.Create(attemptId, flowerId, fromLevel, cost);
        return Apply(store, transition);
    }

    public static CoordinatorOutcome MarkDispatched(FlowerUpgradeAttemptFileStore store, long nowUnixMs)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status == FlowerUpgradeAttemptFileStatus.Invalid) return CoordinatorOutcome.Unavailable;
        return Apply(store, FlowerUpgradeAttemptRules.MarkDispatched(read.Attempt, nowUnixMs));
    }

    public static CoordinatorOutcome MarkOutcomeUnknown(FlowerUpgradeAttemptFileStore store)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status == FlowerUpgradeAttemptFileStatus.Invalid) return CoordinatorOutcome.Unavailable;
        return Apply(store, FlowerUpgradeAttemptRules.MarkOutcomeUnknown(read.Attempt));
    }

    public static CoordinatorOutcome RecordBusinessRejection(FlowerUpgradeAttemptFileStore store)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status == FlowerUpgradeAttemptFileStatus.Invalid) return CoordinatorOutcome.Unavailable;
        return Apply(store, FlowerUpgradeAttemptRules.RecordBusinessRejection(read.Attempt));
    }

    public static CoordinatorOutcome Observe(FlowerUpgradeAttemptFileStore store, FlowerUpgradeEvidence? evidence)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status == FlowerUpgradeAttemptFileStatus.Invalid) return CoordinatorOutcome.Unavailable;
        return Apply(store, FlowerUpgradeAttemptRules.Observe(read.Attempt, evidence));
    }

    private static CoordinatorOutcome Apply(FlowerUpgradeAttemptFileStore store, FlowerUpgradeAttemptTransition transition)
    {
        if (!transition.Accepted) return CoordinatorOutcome.Rejected;
        if (transition.State is null) return CoordinatorOutcome.Rejected;
        try { store.Write(transition.State); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException) { return CoordinatorOutcome.Unavailable; }
        var verify = store.Read();
        return verify.Status == FlowerUpgradeAttemptFileStatus.Valid && verify.Attempt is not null && verify.Attempt.Equals(transition.State)
            ? CoordinatorOutcome.Applied
            : CoordinatorOutcome.Unavailable;
    }
}
