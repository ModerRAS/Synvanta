using MyGardenWorld.Rules.CustomerOrders;

namespace MyGardenWorld.Game.CustomerOrders;

public enum CustomerOrderRejectCooldownCoordinatorStatus
{
    Applied = 0,
    Rejected = 1,
    Unavailable = 2,
    PersistenceFailed = 3,
    PersistenceUnverified = 4,
    Inspected = 5,
}

public sealed record CustomerOrderRejectCooldownCoordinatorResult(
    CustomerOrderRejectCooldownCoordinatorStatus Status,
    string Reason,
    CustomerOrderRejectCooldownSnapshot? Snapshot,
    bool? Blocked);

/// <summary>
/// Applies explicit call-failure facts or reads the cooldown under a cooperative sibling lease of one explicit
/// store path. It never classifies server errors, never executes or authorizes an auto-reject, never sends and
/// never auto-clears expired entries. Account isolation depends on the caller supplying an account-scoped path.
/// </summary>
public sealed class CustomerOrderRejectCooldownCoordinator
{
    private readonly CustomerOrderRejectCooldownFileStore _store;

    public CustomerOrderRejectCooldownCoordinator(CustomerOrderRejectCooldownFileStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
    }

    public CustomerOrderRejectCooldownCoordinatorResult Inspect(long npcId, long nowUnixMs)
    {
        using var lease = _store.TryAcquireExclusiveLease(out var leaseError);
        if (lease is null) return Unavailable(leaseError ?? "customer-order-cooldown-file-lock-unavailable");
        var read = ReadState();
        if (read.Snapshot is null) return Unavailable(read.Error!);
        var blocked = CustomerOrderRejectCooldownRules.IsBlocked(read.Snapshot, npcId, nowUnixMs);
        var reason = npcId <= 0 || nowUnixMs <= 0 ? "customer-order-reject-cooldown-arguments-invalid-conservative"
            : blocked ? "customer-order-reject-cooldown-blocked" : "customer-order-reject-cooldown-not-blocked";
        return new(CustomerOrderRejectCooldownCoordinatorStatus.Inspected, reason, read.Snapshot, blocked);
    }

    /// <summary>Records only a caller-supplied explicit auto-reject call failure; written snapshot is structurally verified.</summary>
    public CustomerOrderRejectCooldownCoordinatorResult RecordExplicitRejectCallFailure(long npcId, long nowUnixMs)
    {
        using var lease = _store.TryAcquireExclusiveLease(out var leaseError);
        if (lease is null) return Unavailable(leaseError ?? "customer-order-cooldown-file-lock-unavailable");
        var read = ReadState();
        if (read.Snapshot is null) return Unavailable(read.Error!);
        var current = read.Snapshot;
        var update = CustomerOrderRejectCooldownRules.RecordRejectCallFailure(current, npcId, nowUnixMs);
        if (!update.Accepted || update.Snapshot is null)
            return new(CustomerOrderRejectCooldownCoordinatorStatus.Rejected, update.Reason, current, null);
        var next = update.Snapshot;
        if (Same(next, current)) return new(CustomerOrderRejectCooldownCoordinatorStatus.Applied, update.Reason, current, null);
        try { _store.Write(next); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        { return new(CustomerOrderRejectCooldownCoordinatorStatus.PersistenceFailed, "customer-order-reject-cooldown-persist-failed", null, null); }
        var verify = _store.Read();
        if (verify.Status != CustomerOrderRejectCooldownFileStatus.Valid || verify.Snapshot is null || !Same(verify.Snapshot, next))
            return new(CustomerOrderRejectCooldownCoordinatorStatus.PersistenceUnverified, "customer-order-reject-cooldown-persist-unverified", null, null);
        return new(CustomerOrderRejectCooldownCoordinatorStatus.Applied, update.Reason, next, null);
    }

    private (CustomerOrderRejectCooldownSnapshot? Snapshot, string? Error) ReadState()
    {
        var read = _store.Read();
        if (read.Status == CustomerOrderRejectCooldownFileStatus.Invalid) return (null, read.Error ?? "customer-order-cooldown-file-invalid");
        var snapshot = read.Status == CustomerOrderRejectCooldownFileStatus.Missing ? CustomerOrderRejectCooldownRules.Empty : read.Snapshot;
        if (!CustomerOrderRejectCooldownRules.IsValid(snapshot)) return (null, "customer-order-reject-cooldown-snapshot-invalid");
        return (snapshot, null);
    }

    private static CustomerOrderRejectCooldownCoordinatorResult Unavailable(string reason) =>
        new(CustomerOrderRejectCooldownCoordinatorStatus.Unavailable, reason, null, null);

    private static bool Same(CustomerOrderRejectCooldownSnapshot left, CustomerOrderRejectCooldownSnapshot right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left.Entries is null || right.Entries is null || left.Entries.Count != right.Entries.Count) return false;
        for (var i = 0; i < left.Entries.Count; i++)
        {
            var a = left.Entries[i]; var b = right.Entries[i];
            if (a is null || b is null || a.NpcId != b.NpcId || a.BlockedUntilUnixMs != b.BlockedUntilUnixMs) return false;
        }
        return true;
    }
}
