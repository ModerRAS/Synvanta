using MyGardenWorld.Rules.BenefitBox;

namespace MyGardenWorld.Game.BenefitBox;

/// <summary>
/// Local coordinator for the durable benefit-box failure cooldown. It only persists values the pure
/// <see cref="BenefitBoxFailureCooldown"/> transition produces; it never classifies a draw result, reads a
/// snapshot or dispatches a draw. Invalid stored state or IO failures report Unavailable without writing.
/// </summary>
public static class BenefitBoxFailureCooldownCoordinator
{
    public enum CoordinatorOutcome
    {
        Applied = 0,
        Unchanged = 1,
        Unavailable = 2,
    }

    public static CoordinatorOutcome RecordOrdinaryFailure(IBenefitBoxFailureCooldownStore store, long nowUnixMs)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status == BenefitBoxFailureCooldownFileStatus.Invalid) return CoordinatorOutcome.Unavailable;
        var current = read.Status == BenefitBoxFailureCooldownFileStatus.Valid ? read.Cooldown! : BenefitBoxFailureCooldown.Empty;
        return Apply(store, current, current.RecordOrdinaryFailure(nowUnixMs));
    }

    public static CoordinatorOutcome RecordAuthoritativeSuccess(IBenefitBoxFailureCooldownStore store)
    {
        if (store is null) return CoordinatorOutcome.Unavailable;
        using var lease = store.TryAcquireExclusiveLease(out _);
        if (lease is null) return CoordinatorOutcome.Unavailable;
        var read = store.Read();
        if (read.Status == BenefitBoxFailureCooldownFileStatus.Invalid) return CoordinatorOutcome.Unavailable;
        var current = read.Status == BenefitBoxFailureCooldownFileStatus.Valid ? read.Cooldown! : BenefitBoxFailureCooldown.Empty;
        return Apply(store, current, current.RecordAuthoritativeSuccess());
    }

    private static CoordinatorOutcome Apply(IBenefitBoxFailureCooldownStore store, BenefitBoxFailureCooldown current, BenefitBoxFailureCooldown next)
    {
        if (next.Equals(current)) return CoordinatorOutcome.Unchanged;
        try { store.Write(next); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException) { return CoordinatorOutcome.Unavailable; }
        var read = store.Read();
        return read.Status == BenefitBoxFailureCooldownFileStatus.Valid && read.Cooldown is not null && read.Cooldown.Equals(next)
            ? CoordinatorOutcome.Applied
            : CoordinatorOutcome.Unavailable;
    }
}