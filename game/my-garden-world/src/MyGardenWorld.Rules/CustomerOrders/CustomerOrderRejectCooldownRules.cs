namespace MyGardenWorld.Rules.CustomerOrders;

public sealed record CustomerOrderRejectCooldownEntry(long NpcId, long BlockedUntilUnixMs);

public sealed record CustomerOrderRejectCooldownSnapshot(IReadOnlyList<CustomerOrderRejectCooldownEntry> Entries);

public sealed record CustomerOrderRejectCooldownUpdate(bool Accepted, string Reason, CustomerOrderRejectCooldownSnapshot? Snapshot);

/// <summary>
/// Pure account-scoped snapshot of auto-reject call-failure cooldowns keyed by npcId. Only explicit failure recording
/// extends a deadline; unknown/pending outcomes must not call it. No persistence, timer, rejection, or dispatch exists.
/// </summary>
public static class CustomerOrderRejectCooldownRules
{
    public const long FailureCooldownMilliseconds = 10 * 60 * 1000;
    public static CustomerOrderRejectCooldownSnapshot Empty { get; } = new([]);

    public static bool IsValid(CustomerOrderRejectCooldownSnapshot? snapshot) =>
        snapshot?.Entries is not null && snapshot.Entries.All(static e => e is not null && e.NpcId > 0 && e.BlockedUntilUnixMs > 0)
        && snapshot.Entries.Select(static e => e.NpcId).Distinct().Count() == snapshot.Entries.Count;

    public static bool IsBlocked(CustomerOrderRejectCooldownSnapshot? snapshot, long npcId, long nowUnixMs)
    {
        if (npcId <= 0 || nowUnixMs <= 0 || !IsValid(snapshot)) return true;
        return snapshot!.Entries.Any(entry => entry.NpcId == npcId && entry.BlockedUntilUnixMs > nowUnixMs);
    }

    public static CustomerOrderRejectCooldownUpdate RecordRejectCallFailure(CustomerOrderRejectCooldownSnapshot? snapshot, long npcId, long nowUnixMs)
    {
        if (npcId <= 0 || nowUnixMs <= 0) return new(false, "customer-order-reject-cooldown-arguments-invalid", snapshot);
        if (snapshot is null) return new(false, "customer-order-reject-cooldown-snapshot-missing", null);
        if (!IsValid(snapshot)) return new(false, "customer-order-reject-cooldown-snapshot-invalid", snapshot);
        var current = snapshot;
        var until = nowUnixMs > long.MaxValue - FailureCooldownMilliseconds ? long.MaxValue : nowUnixMs + FailureCooldownMilliseconds;
        var entries = current.Entries.Where(entry => entry.NpcId != npcId).ToList();
        var existing = current.Entries.FirstOrDefault(entry => entry.NpcId == npcId);
        if (existing is not null && existing.BlockedUntilUnixMs > until) until = existing.BlockedUntilUnixMs;
        entries.Add(new(npcId, until));
        entries.Sort(static (a, b) => a.NpcId.CompareTo(b.NpcId));
        return new(true, "customer-order-reject-cooldown-recorded", new(entries));
    }
}
