using MyGardenWorld.Rules.SpecialOrders;

namespace MyGardenWorld.Rules.Tests;

public sealed class SpecialOrderStockFreezeRulesTests
{
    private static SpecialOrderFingerprint Fingerprint(long npc = 1, long dialog = 2, long finish = 3, long time = 1000, params long[] ids) => SpecialOrderStockFreezeRules.TryCreateFingerprint(npc, dialog, finish, time, ids.Length == 0 ? new long[] { 10, 20 } : ids)!;
    private static SpecialOrderStockFreeze? Freeze(long observed = 3) => SpecialOrderStockFreezeRules.TryRecordShortage(Fingerprint(), 10, observed);

    [Fact]
    public void Fingerprint_sorts_deduplicates_lists_and_requires_positive_identity_time_and_flower_ids()
    {
        var fp = Fingerprint(ids: new long[] { 20, 10, 20 }); Assert.True(SpecialOrderStockFreezeRules.IsValidFingerprint(fp)); Assert.Equal(new long[] { 10, 20 }, fp.RequiredFlowerIds); Assert.True(SpecialOrderStockFreezeRules.Matches(fp, Fingerprint()));
        foreach (var ids in new long[][] { Array.Empty<long>(), new long[] { 0 }, new long[] { -1 }, new long[] { 10, 0 } }) Assert.Null(SpecialOrderStockFreezeRules.TryCreateFingerprint(1, 2, 3, 1000, ids)); Assert.Null(SpecialOrderStockFreezeRules.TryCreateFingerprint(1, 2, 3, 1000, null));
        foreach (var bad in new[] { (0L, 2L, 3L, 1000L), (1L, 0L, 3L, 1000L), (1L, 2L, -1L, 1000L), (1L, 2L, 3L, 0L), (1L, 2L, 3L, -1L) }) Assert.Null(SpecialOrderStockFreezeRules.TryCreateFingerprint(bad.Item1, bad.Item2, bad.Item3, bad.Item4, new long[] { 10 }));
        Assert.True(SpecialOrderStockFreezeRules.TryCreateFingerprint(1, 2, 0, 1, new long[] { long.MaxValue }) is not null); Assert.False(SpecialOrderStockFreezeRules.IsValidFingerprint(fp with { RequiredFlowerIds = default })); Assert.False(SpecialOrderStockFreezeRules.IsValidFingerprint(fp with { RequiredFlowerIds = System.Collections.Immutable.ImmutableArray.Create(20L, 10L) })); Assert.False(SpecialOrderStockFreezeRules.IsValidFingerprint(null));
    }

    [Fact]
    public void Shortage_only_records_missing_flower_in_required_set_and_valid_nonnegative_observation()
    {
        var fp = Fingerprint(); var freeze = SpecialOrderStockFreezeRules.TryRecordShortage(fp, 10, 3); Assert.NotNull(freeze); Assert.True(SpecialOrderStockFreezeRules.IsValid(freeze)); Assert.Equal(10, freeze!.MissingFlowerId); Assert.Equal(3, freeze.ObservedInventoryAtError); Assert.Equal(0, SpecialOrderStockFreezeRules.TryRecordShortage(fp, 10, 0)!.ObservedInventoryAtError);
        Assert.Null(SpecialOrderStockFreezeRules.TryRecordShortage(fp, 30, 3)); Assert.Null(SpecialOrderStockFreezeRules.TryRecordShortage(fp, 0, 3)); Assert.Null(SpecialOrderStockFreezeRules.TryRecordShortage(fp, 10, -1)); Assert.Null(SpecialOrderStockFreezeRules.TryRecordShortage(null, 10, 3)); Assert.Null(SpecialOrderStockFreezeRules.TryRecordShortage(fp with { NpcId = 0 }, 10, 3));
        Assert.False(SpecialOrderStockFreezeRules.IsValid(freeze with { MissingFlowerId = 30 })); Assert.False(SpecialOrderStockFreezeRules.IsValid(freeze with { ObservedInventoryAtError = -1 })); Assert.False(SpecialOrderStockFreezeRules.IsValid(freeze with { Fingerprint = fp with { DialogId = 0 } })); Assert.False(SpecialOrderStockFreezeRules.IsValid(null));
    }

    [Fact]
    public void Same_fingerprint_stays_frozen_at_equal_or_lower_unless_strictly_higher_inventory_or_changed_order_releases()
    {
        var freeze = Freeze(3)!; Assert.False(SpecialOrderStockFreezeRules.EvaluateFreeze(null, Fingerprint(), 100).FreezeActive); Assert.Equal("special-stock-no-freeze-recorded", SpecialOrderStockFreezeRules.EvaluateFreeze(null, Fingerprint(), 100).Reason);
        foreach (var fp in new SpecialOrderFingerprint[] { Fingerprint(npc: 9), Fingerprint(dialog: 9), Fingerprint(finish: 9), Fingerprint(time: 1001), Fingerprint(ids: new long[] { 10 }), Fingerprint(ids: new long[] { 10, 20, 30 }) }) { Assert.False(SpecialOrderStockFreezeRules.Matches(freeze.Fingerprint, fp)); var d = SpecialOrderStockFreezeRules.EvaluateFreeze(freeze, fp, 999); Assert.False(d.FreezeActive); Assert.Equal("special-stock-fingerprint-changed-released", d.Reason); }
        Assert.True(SpecialOrderStockFreezeRules.Matches(freeze.Fingerprint, Fingerprint(ids: new long[] { 20, 10 }))); Assert.False(SpecialOrderStockFreezeRules.Matches(freeze.Fingerprint, null)); Assert.False(SpecialOrderStockFreezeRules.Matches(null, freeze.Fingerprint)); Assert.False(SpecialOrderStockFreezeRules.Matches(freeze.Fingerprint, freeze.Fingerprint with { NpcId = 0 }));
        foreach (var (inventory, reason) in new (long?, string)[] { (3, "special-stock-inventory-not-above-error"), (0, "special-stock-inventory-not-above-error"), (4, "special-stock-inventory-recovered-released"), (long.MaxValue, "special-stock-inventory-recovered-released"), (null, "special-stock-inventory-unknown-conservative"), (-1, "special-stock-inventory-unknown-conservative") }) { var d = SpecialOrderStockFreezeRules.EvaluateFreeze(freeze, Fingerprint(), inventory); Assert.Equal(inventory is > 3, !d.FreezeActive); Assert.Equal(reason, d.Reason); }
        Assert.True(SpecialOrderStockFreezeRules.EvaluateFreeze(freeze with { ObservedInventoryAtError = -1 }, Fingerprint(), 99).FreezeActive); Assert.Equal("special-stock-freeze-invalid-conservative", SpecialOrderStockFreezeRules.EvaluateFreeze(freeze with { ObservedInventoryAtError = -1 }, Fingerprint(), 99).Reason); Assert.Equal("special-stock-current-fingerprint-unknown-conservative", SpecialOrderStockFreezeRules.EvaluateFreeze(freeze, null, 99).Reason); Assert.True(SpecialOrderStockFreezeRules.EvaluateFreeze(freeze, null, 99).FreezeActive);
    }
}
