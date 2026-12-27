using MyGardenWorld.Rules.CustomerOrders;

namespace MyGardenWorld.Rules.Tests;

public sealed class CustomerOrderRejectCooldownRulesTests
{
    private const long Now = 1_800_000_000_000;

    [Fact]
    public void Recorded_call_failure_blocks_only_that_npc_until_boundary_and_never_shortens_existing_deadline()
    {
        Assert.False(CustomerOrderRejectCooldownRules.IsBlocked(CustomerOrderRejectCooldownRules.Empty, 5, Now));
        Assert.Equal(600_000, CustomerOrderRejectCooldownRules.FailureCooldownMilliseconds);
        var failure = CustomerOrderRejectCooldownRules.RecordRejectCallFailure(CustomerOrderRejectCooldownRules.Empty, 5, Now);
        Assert.True(failure.Accepted); Assert.Equal("customer-order-reject-cooldown-recorded", failure.Reason); Assert.Equal(Now + 600_000, Assert.Single(failure.Snapshot!.Entries).BlockedUntilUnixMs);
        Assert.True(CustomerOrderRejectCooldownRules.IsBlocked(failure.Snapshot, 5, Now + 1)); Assert.True(CustomerOrderRejectCooldownRules.IsBlocked(failure.Snapshot, 5, Now + 599_999));
        Assert.False(CustomerOrderRejectCooldownRules.IsBlocked(failure.Snapshot, 5, Now + 600_000)); Assert.False(CustomerOrderRejectCooldownRules.IsBlocked(failure.Snapshot, 6, Now + 1));
        var later = CustomerOrderRejectCooldownRules.RecordRejectCallFailure(failure.Snapshot, 5, Now + 1_000); Assert.Equal(Now + 601_000, Assert.Single(later.Snapshot!.Entries).BlockedUntilUnixMs);
        var earlierCandidate = CustomerOrderRejectCooldownRules.RecordRejectCallFailure(later.Snapshot, 5, Now + 500); Assert.Equal(Now + 601_000, Assert.Single(earlierCandidate.Snapshot!.Entries).BlockedUntilUnixMs);
        var other = CustomerOrderRejectCooldownRules.RecordRejectCallFailure(later.Snapshot, 2, Now); Assert.Equal([2L, 5L], other.Snapshot!.Entries.Select(static e => e.NpcId));
        Assert.False(CustomerOrderRejectCooldownRules.IsBlocked(other.Snapshot, 2, Now + 600_000));
    }

    [Fact]
    public void Invalid_snapshots_keys_records_and_overflow_fail_closed_or_saturate_without_clearing_other_entries()
    {
        var duplicate = new CustomerOrderRejectCooldownSnapshot([new(5, Now + 1), new(5, Now + 2)]);
        var zero = new CustomerOrderRejectCooldownSnapshot([new(0, Now + 1)]); var negativeUntil = new CustomerOrderRejectCooldownSnapshot([new(5, -1)]);
        foreach (var bad in new[] { duplicate, zero, negativeUntil, new CustomerOrderRejectCooldownSnapshot(null!) })
        {
            Assert.False(CustomerOrderRejectCooldownRules.IsValid(bad)); Assert.True(CustomerOrderRejectCooldownRules.IsBlocked(bad, 5, Now));
            Assert.False(CustomerOrderRejectCooldownRules.RecordRejectCallFailure(bad, 5, Now).Accepted); Assert.Equal("customer-order-reject-cooldown-snapshot-invalid", CustomerOrderRejectCooldownRules.RecordRejectCallFailure(bad, 5, Now).Reason);
        }
        Assert.True(CustomerOrderRejectCooldownRules.IsBlocked(null, 5, Now)); Assert.True(CustomerOrderRejectCooldownRules.IsBlocked(CustomerOrderRejectCooldownRules.Empty, 0, Now)); Assert.True(CustomerOrderRejectCooldownRules.IsBlocked(CustomerOrderRejectCooldownRules.Empty, 5, 0));
        var missing = CustomerOrderRejectCooldownRules.RecordRejectCallFailure(null, 5, Now); Assert.False(missing.Accepted); Assert.Equal("customer-order-reject-cooldown-snapshot-missing", missing.Reason); Assert.Null(missing.Snapshot);
        var empty = CustomerOrderRejectCooldownRules.RecordRejectCallFailure(CustomerOrderRejectCooldownRules.Empty, 5, Now); Assert.True(empty.Accepted);
        Assert.False(CustomerOrderRejectCooldownRules.RecordRejectCallFailure(empty.Snapshot, 0, Now).Accepted); Assert.False(CustomerOrderRejectCooldownRules.RecordRejectCallFailure(empty.Snapshot, 5, 0).Accepted); Assert.Equal("customer-order-reject-cooldown-arguments-invalid", CustomerOrderRejectCooldownRules.RecordRejectCallFailure(empty.Snapshot, 5, -1).Reason);
        var saturated = CustomerOrderRejectCooldownRules.RecordRejectCallFailure(empty.Snapshot, 5, long.MaxValue - 10); Assert.Equal(long.MaxValue, Assert.Single(saturated.Snapshot!.Entries).BlockedUntilUnixMs); Assert.True(CustomerOrderRejectCooldownRules.IsBlocked(saturated.Snapshot, 5, Now));
    }
}
