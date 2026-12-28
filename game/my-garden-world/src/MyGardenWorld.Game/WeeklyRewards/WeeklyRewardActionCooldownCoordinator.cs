using MyGardenWorld.Rules.WeeklyRewards;

namespace MyGardenWorld.Game.WeeklyRewards;

public enum WeeklyRewardCooldownCoordinatorStatus { Applied = 0, Rejected = 1, Unavailable = 2, PersistenceFailed = 3, PersistenceUnverified = 4 }

public sealed record WeeklyRewardCooldownCoordinatorResult(WeeklyRewardCooldownCoordinatorStatus Status, string Reason, WeeklyRewardActionCooldown? Cooldown);

/// <summary>
/// Applies explicit rejection or authoritative-success input to one file already bound to one expected structural
/// identity. No rejection is inferred, expiry is not auto-cleared and no request is dispatched.
/// </summary>
public sealed class WeeklyRewardActionCooldownCoordinator
{
    private readonly WeeklyRewardActionCooldownFileStore _store;
    private readonly WeeklyRewardActionIdentity _identity;
    public WeeklyRewardActionCooldownCoordinator(WeeklyRewardActionCooldownFileStore store, WeeklyRewardActionIdentity identity)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        if (!WeeklyRewardActionIdentity.IsValid(identity)) throw new ArgumentException("A valid expected weekly action identity is required.", nameof(identity));
        _identity = identity;
    }

    public WeeklyRewardCooldownCoordinatorResult RecordBusinessRejection(long nowUnixMs) => Execute(cooldown => WeeklyRewardActionCooldownRules.RecordBusinessRejection(cooldown, nowUnixMs));
    public WeeklyRewardCooldownCoordinatorResult RecordAuthoritativeSuccess() => Execute(WeeklyRewardActionCooldownRules.RecordAuthoritativeSuccess);

    private WeeklyRewardCooldownCoordinatorResult Execute(Func<WeeklyRewardActionCooldown, WeeklyRewardCooldownTransition> transition)
    {
        using var lease = _store.TryAcquireExclusiveLease(out var leaseError);
        if (lease is null) return new(WeeklyRewardCooldownCoordinatorStatus.Unavailable, leaseError ?? "weekly-cooldown-file-lock-unavailable", null);
        var read = _store.Read();
        if (read.Status == WeeklyRewardActionCooldownFileStatus.Invalid) return new(WeeklyRewardCooldownCoordinatorStatus.Unavailable, read.Error ?? "weekly-cooldown-file-invalid", null);
        var cooldown = read.Status == WeeklyRewardActionCooldownFileStatus.Missing ? WeeklyRewardActionCooldownRules.Empty(_identity) : read.Cooldown!;
        if (!WeeklyRewardActionCooldownRules.IsValid(cooldown)) return new(WeeklyRewardCooldownCoordinatorStatus.Unavailable, "weekly-cooldown-state-invalid", null);
        if (cooldown.Identity != _identity) return new(WeeklyRewardCooldownCoordinatorStatus.Unavailable, "weekly-cooldown-identity-mismatch", null);
        var changed = transition(cooldown);
        if (!changed.Accepted) return new(WeeklyRewardCooldownCoordinatorStatus.Rejected, changed.Reason, cooldown);
        var next = changed.State!;
        if (Equals(next, cooldown)) return new(WeeklyRewardCooldownCoordinatorStatus.Applied, changed.Reason, cooldown);
        try { _store.Write(next); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        { return new(WeeklyRewardCooldownCoordinatorStatus.PersistenceFailed, "weekly-cooldown-persist-failed", null); }
        var verify = _store.Read();
        if (verify.Status != WeeklyRewardActionCooldownFileStatus.Valid || !Equals(verify.Cooldown, next))
            return new(WeeklyRewardCooldownCoordinatorStatus.PersistenceUnverified, "weekly-cooldown-persist-unverified", null);
        return new(WeeklyRewardCooldownCoordinatorStatus.Applied, changed.Reason, next);
    }
}
