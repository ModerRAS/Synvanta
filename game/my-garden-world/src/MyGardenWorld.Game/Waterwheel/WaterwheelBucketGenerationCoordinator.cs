using MyGardenWorld.Rules.GardenWater;

namespace MyGardenWorld.Game.Waterwheel;

/// <summary>
/// Local coordinator for the durable waterwheel bucket generation timer. It plans only through the pure
/// <see cref="WaterwheelBucketGenerationRules.Plan"/> and persists the resulting state only when the plan is
/// valid and changed, with a read-back equality check. Invalid stored state or IO failures report Unavailable
/// without writing. It never claims a bucket or selects a reward.
/// </summary>
public static class WaterwheelBucketGenerationCoordinator
{
    public enum CoordinatorOutcome
    {
        Applied = 0,
        Unchanged = 1,
        Unavailable = 2,
    }

    public sealed record GenerationEvaluation(WaterwheelBucketGenerationPlan Plan, CoordinatorOutcome Outcome);

    public static GenerationEvaluation PlanAndPersist(WaterwheelBucketGenerationFileStore store, long remainingDailyClaimCount, WaterwheelStaticConfig? config, long nowUnixMs, TimeZoneInfo timeZone)
    {
        if (store is null || timeZone is null)
            return new(new WaterwheelBucketGenerationPlan(false, false, "waterwheel-generation-arguments-invalid", null, 0, 0, false), CoordinatorOutcome.Unavailable);
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null)
            return new(new WaterwheelBucketGenerationPlan(false, false, "waterwheel-generation-ledger-lock-unavailable", null, 0, 0, false), CoordinatorOutcome.Unavailable);
        var read = store.Read();
        if (read.Status == WaterwheelBucketGenerationFileStatus.Invalid)
            return new(new WaterwheelBucketGenerationPlan(false, false, "waterwheel-generation-state-invalid", null, 0, 0, false), CoordinatorOutcome.Unavailable);
        var plan = WaterwheelBucketGenerationRules.Plan(read.State, remainingDailyClaimCount, config, nowUnixMs, timeZone);
        if (!plan.Valid) return new(plan, CoordinatorOutcome.Unavailable);
        if (!plan.Changed) return new(plan, CoordinatorOutcome.Unchanged);
        try { store.Write(plan.State!); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException) { return new(plan, CoordinatorOutcome.Unavailable); }
        var verify = store.Read();
        return verify.Status == WaterwheelBucketGenerationFileStatus.Valid && verify.State is not null && verify.State.Equals(plan.State)
            ? new(plan, CoordinatorOutcome.Applied)
            : new(plan, CoordinatorOutcome.Unavailable);
    }
}