using MyGardenWorld.Rules.PalaceOrders;

namespace MyGardenWorld.Rules.Tests;

public sealed class PalaceOrderShortageRecoveryRulesTests
{
    private static PalaceOrderShortageRecord Record() => new(801, 20);
    private static PalaceOrderRecoveryObservation Obs() => new(true, 801, 21, false);

    [Fact]
    public void Recording_requires_positive_order_and_nonnegative_inventory_and_no_record_never_reevaluates()
    {
        Assert.Equal(new PalaceOrderShortageRecord(801, 0), PalaceOrderShortageRecoveryRules.TryRecordShortage(801, 0)); Assert.Null(PalaceOrderShortageRecoveryRules.TryRecordShortage(0, 20)); Assert.Null(PalaceOrderShortageRecoveryRules.TryRecordShortage(-1, 20)); Assert.Null(PalaceOrderShortageRecoveryRules.TryRecordShortage(801, -1));
        Assert.True(PalaceOrderShortageRecoveryRules.IsValid(Record())); foreach (var invalid in new PalaceOrderShortageRecord?[] { null, new(0, 20), new(-1, 20), new(801, -1) }) { Assert.False(PalaceOrderShortageRecoveryRules.IsValid(invalid)); var d = PalaceOrderShortageRecoveryRules.Evaluate(invalid, Obs()); Assert.False(d.MayReevaluate); Assert.Equal("palace-shortage-record-invalid", d.Reason); }
        var ok = PalaceOrderShortageRecoveryRules.Evaluate(Record(), Obs()); Assert.True(ok.MayReevaluate); Assert.Equal("palace-shortage-inventory-recovered-reevaluation-only", ok.Reason);
    }

    [Fact]
    public void Same_order_needs_fresh_authoritative_sync_and_strictly_higher_inventory_not_equal_or_lower()
    {
        Assert.Equal("palace-shortage-observation-missing", PalaceOrderShortageRecoveryRules.Evaluate(Record(), null).Reason); Assert.Equal("palace-shortage-observation-not-fresh-authoritative", PalaceOrderShortageRecoveryRules.Evaluate(Record(), Obs() with { FreshAuthoritativeSync = false }).Reason); Assert.Equal("palace-shortage-refresh-or-pending-incomplete", PalaceOrderShortageRecoveryRules.Evaluate(Record(), Obs() with { PendingOrRefreshIncomplete = true }).Reason);
        Assert.Equal("palace-shortage-inventory-not-recovered", PalaceOrderShortageRecoveryRules.Evaluate(Record(), Obs() with { ObservedInventory = 20 }).Reason); Assert.Equal("palace-shortage-inventory-not-recovered", PalaceOrderShortageRecoveryRules.Evaluate(Record(), Obs() with { ObservedInventory = 19 }).Reason); Assert.Equal("palace-shortage-inventory-not-recovered", PalaceOrderShortageRecoveryRules.Evaluate(Record(), Obs() with { ObservedInventory = 0 }).Reason);
        foreach (var bad in new long?[] { null, -1 }) Assert.Equal("palace-shortage-observed-inventory-unknown-or-invalid", PalaceOrderShortageRecoveryRules.Evaluate(Record(), Obs() with { ObservedInventory = bad }).Reason);
        Assert.True(PalaceOrderShortageRecoveryRules.Evaluate(Record(), Obs() with { ObservedInventory = 21 }).MayReevaluate); Assert.True(PalaceOrderShortageRecoveryRules.Evaluate(Record(), Obs() with { ObservedInventory = long.MaxValue }).MayReevaluate); Assert.False(PalaceOrderShortageRecoveryRules.Evaluate(Record(), Obs() with { ObservedInventory = 20 }).MayReevaluate);
    }

    [Fact]
    public void Changed_order_allows_reevaluation_only_and_invalid_observed_identity_is_unknown_even_if_inventory_rises()
    {
        var changed = PalaceOrderShortageRecoveryRules.Evaluate(Record(), Obs() with { ObservedOrderId = 802, ObservedInventory = 0 }); Assert.True(changed.MayReevaluate); Assert.Equal("palace-shortage-order-changed-reevaluation-only", changed.Reason);
        Assert.True(PalaceOrderShortageRecoveryRules.Evaluate(Record(), Obs() with { ObservedOrderId = 802, ObservedInventory = null }).MayReevaluate); Assert.True(PalaceOrderShortageRecoveryRules.Evaluate(Record(), Obs() with { ObservedOrderId = 802, ObservedInventory = -1 }).MayReevaluate);
        foreach (var bad in new long?[] { null, 0, -1 }) Assert.Equal("palace-shortage-observed-order-unknown", PalaceOrderShortageRecoveryRules.Evaluate(Record(), Obs() with { ObservedOrderId = bad, ObservedInventory = 100 }).Reason);
        var same = PalaceOrderShortageRecoveryRules.Evaluate(Record(), Obs() with { FreshAuthoritativeSync = false, ObservedOrderId = 802 }); Assert.False(same.MayReevaluate); Assert.Equal("palace-shortage-observation-not-fresh-authoritative", same.Reason);
        var held = PalaceOrderShortageRecoveryRules.Evaluate(Record(), Obs() with { PendingOrRefreshIncomplete = true, ObservedOrderId = 802 }); Assert.False(held.MayReevaluate); Assert.Equal("palace-shortage-refresh-or-pending-incomplete", held.Reason);
        Assert.True(PalaceOrderShortageRecoveryRules.Evaluate(new(123, 1), new(true, 123, 2, false)).MayReevaluate);
    }
}
