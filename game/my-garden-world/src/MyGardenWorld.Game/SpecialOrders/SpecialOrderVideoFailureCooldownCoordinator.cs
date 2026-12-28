using System.Collections.Immutable;
using MyGardenWorld.Rules.SpecialOrders;

namespace MyGardenWorld.Game.SpecialOrders;

public enum SpecialOrderVideoCooldownCoordinatorStatus
{
    Applied = 0,
    Rejected = 1,
    Unavailable = 2,
    PersistenceFailed = 3,
    PersistenceUnverified = 4,
    Evaluated = 5,
}

public sealed record SpecialOrderVideoCooldownCoordinatorResult(
    SpecialOrderVideoCooldownCoordinatorStatus Status,
    string Reason,
    ImmutableDictionary<SpecialOrderVideoCooldownKey, long>? Failures,
    bool? CoolingDown,
    long? UntilMs);

/// <summary>
/// Explicit operations over one bound canonical video-cooldown key in an explicit file store. The key binding
/// prevents touching another share/box/kind scope. The coordinator never observes failures, never sends video
/// actions, never grants video rewards and never auto-removes expired entries.
/// </summary>
public sealed class SpecialOrderVideoFailureCooldownCoordinator
{
    private readonly SpecialOrderVideoFailureCooldownFileStore _store;
    private readonly SpecialOrderVideoCooldownKey _expectedKey;

    public SpecialOrderVideoFailureCooldownCoordinator(
        SpecialOrderVideoFailureCooldownFileStore store,
        SpecialOrderVideoCooldownKey expectedKey)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        if (!SpecialOrderVideoFailureCooldownRules.IsValid(expectedKey))
            throw new ArgumentException("A valid canonical expected video cooldown key is required.", nameof(expectedKey));
        _expectedKey = expectedKey;
    }

    public SpecialOrderVideoCooldownCoordinatorResult RecordExplicitFailure(long failedAtMs) =>
        Execute(state => SpecialOrderVideoFailureCooldownRules.RecordExplicitFailure(state, _expectedKey, failedAtMs));

    public SpecialOrderVideoCooldownCoordinatorResult ClearAfterExplicitConfirmedSuccess() =>
        Execute(state => SpecialOrderVideoFailureCooldownRules.ClearAfterExplicitConfirmedSuccess(state, _expectedKey));

    private SpecialOrderVideoCooldownCoordinatorResult Execute(
        Func<ImmutableDictionary<SpecialOrderVideoCooldownKey, long>, SpecialOrderVideoCooldownUpdate> transition)
    {
        using var lease = _store.TryAcquireExclusiveLease(out var leaseError);
        if (lease is null) return Unavailable(leaseError ?? "special-video-cooldown-file-lock-unavailable");
        var read = ReadState();
        if (read.Failures is null) return Unavailable(read.Error!);
        var state = read.Failures;
        var update = transition(state);
        if (!update.Applied) return new(SpecialOrderVideoCooldownCoordinatorStatus.Rejected, update.Reason, state, null, null);
        var next = update.Failures!;
        if (Same(next, state)) return new(SpecialOrderVideoCooldownCoordinatorStatus.Applied, update.Reason, state, null, null);
        try { _store.Write(next); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        { return new(SpecialOrderVideoCooldownCoordinatorStatus.PersistenceFailed, "special-video-cooldown-persist-failed", null, null, null); }
        var verify = _store.Read();
        if (verify.Status != SpecialOrderVideoFailureCooldownFileStatus.Valid || verify.Failures is null || !Same(verify.Failures, next))
            return new(SpecialOrderVideoCooldownCoordinatorStatus.PersistenceUnverified, "special-video-cooldown-persist-unverified", null, null, null);
        return new(SpecialOrderVideoCooldownCoordinatorStatus.Applied, update.Reason, next, null, null);
    }

    /// <summary>Read-only scoped evaluation. Missing state is an empty set; invalid/unreadable state is unavailable.</summary>
    public SpecialOrderVideoCooldownCoordinatorResult Inspect(long nowMs)
    {
        using var lease = _store.TryAcquireExclusiveLease(out var leaseError);
        if (lease is null) return Unavailable(leaseError ?? "special-video-cooldown-file-lock-unavailable");
        var read = ReadState();
        if (read.Failures is null) return Unavailable(read.Error!);
        var decision = SpecialOrderVideoFailureCooldownRules.Evaluate(read.Failures, _expectedKey, nowMs);
        return new(SpecialOrderVideoCooldownCoordinatorStatus.Evaluated, decision.Reason, read.Failures, decision.CoolingDown, decision.UntilMs);
    }

    private (ImmutableDictionary<SpecialOrderVideoCooldownKey, long>? Failures, string? Error) ReadState()
    {
        var read = _store.Read();
        if (read.Status == SpecialOrderVideoFailureCooldownFileStatus.Invalid) return (null, read.Error ?? "special-video-cooldown-file-invalid");
        return (read.Status == SpecialOrderVideoFailureCooldownFileStatus.Missing
            ? ImmutableDictionary<SpecialOrderVideoCooldownKey, long>.Empty
            : read.Failures ?? ImmutableDictionary<SpecialOrderVideoCooldownKey, long>.Empty, null);
    }

    private static SpecialOrderVideoCooldownCoordinatorResult Unavailable(string reason) =>
        new(SpecialOrderVideoCooldownCoordinatorStatus.Unavailable, reason, null, null, null);

    private static bool Same(ImmutableDictionary<SpecialOrderVideoCooldownKey, long> left, ImmutableDictionary<SpecialOrderVideoCooldownKey, long> right)
    {
        if (left.Count != right.Count) return false;
        foreach (var pair in left)
        {
            if (!right.TryGetValue(pair.Key, out var until) || until != pair.Value) return false;
        }
        return true;
    }
}
