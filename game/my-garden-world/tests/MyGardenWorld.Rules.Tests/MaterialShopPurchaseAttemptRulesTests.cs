using System.Collections.Immutable;
using MyGardenWorld.Rules.MaterialShop;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class MaterialShopPurchaseAttemptRulesTests
{
    private static MaterialShopPurchaseAttemptLedger Ledger(params MaterialShopPurchaseAttemptEntry[] entries) =>
        new(ImmutableArray.Create(entries));

    [Fact]
    public void reserve_pending_confirm_flow()
    {
        var reserved = MaterialShopPurchaseAttemptRules.Reserve(MaterialShopPurchaseAttemptLedger.Empty, 1, "2026-12-28", 7, 100, 100);
        Assert.True(reserved.Accepted);
        Assert.Equal(MaterialShopPurchaseAttemptPhase.Reserved, reserved.State.Entries[0].Phase);
        var pending = MaterialShopPurchaseAttemptRules.MarkPending(reserved.State, 1);
        Assert.True(pending.Accepted);
        var confirmed = MaterialShopPurchaseAttemptRules.MarkConfirmed(pending.State, 1);
        Assert.True(confirmed.Accepted);
        Assert.Equal(MaterialShopPurchaseAttemptPhase.Confirmed, confirmed.State.Entries[0].Phase);
        Assert.Equal(new long[] { 7 }, MaterialShopPurchaseAttemptRules.AttemptedShopIdsForDay(confirmed.State, "2026-12-28"));
    }

    [Fact]
    public void same_shop_same_day_blocked_next_day_allowed()
    {
        var first = MaterialShopPurchaseAttemptRules.Reserve(MaterialShopPurchaseAttemptLedger.Empty, 1, "2026-12-28", 7, 100, 100);
        Assert.True(first.Accepted);
        var dup = MaterialShopPurchaseAttemptRules.Reserve(first.State, 2, "2026-12-28", 7, 100, 200);
        Assert.False(dup.Accepted);
        Assert.Equal("material-shop-purchase-attempt-shop-day-already-attempted", dup.Reason);
        var nextDay = MaterialShopPurchaseAttemptRules.Reserve(first.State, 2, "2026-12-29", 7, 100, 200);
        Assert.True(nextDay.Accepted);
        var otherShop = MaterialShopPurchaseAttemptRules.Reserve(nextDay.State, 3, "2026-12-28", 8, 50, 300);
        Assert.True(otherShop.Accepted);
    }

    [Fact]
    public void reserve_rejects_smaller_unique_id_but_accepts_next_increasing()
    {
        var first = MaterialShopPurchaseAttemptRules.Reserve(MaterialShopPurchaseAttemptLedger.Empty, 5, "2026-12-28", 7, 100, 100);
        Assert.True(first.Accepted);
        var smaller = MaterialShopPurchaseAttemptRules.Reserve(first.State, 2, "2026-12-28", 8, 50, 200);
        Assert.False(smaller.Accepted);
        Assert.Equal("material-shop-purchase-attempt-id-not-increasing", smaller.Reason);
        Assert.True(MaterialShopPurchaseAttemptRules.IsValid(smaller.State));
        Assert.True(first.State.Equals(smaller.State));
        var next = MaterialShopPurchaseAttemptRules.Reserve(first.State, 6, "2026-12-28", 8, 50, 200);
        Assert.True(next.Accepted);
        Assert.True(MaterialShopPurchaseAttemptRules.IsValid(next.State));
        Assert.Equal(new long[] { 5, 6 }, next.State.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void lock_unknown_and_reject_block_same_day_and_validate()
    {
        var r1 = MaterialShopPurchaseAttemptRules.Reserve(MaterialShopPurchaseAttemptLedger.Empty, 1, "2026-12-28", 7, 100, 100);
        var p1 = MaterialShopPurchaseAttemptRules.MarkPending(r1.State, 1);
        var locked = MaterialShopPurchaseAttemptRules.MarkLockedUnknown(p1.State, 1);
        Assert.True(locked.Accepted);
        Assert.Equal(new long[] { 7 }, MaterialShopPurchaseAttemptRules.LockedShopIdsForDay(locked.State, "2026-12-28"));
        Assert.False(MaterialShopPurchaseAttemptRules.Reserve(locked.State, 2, "2026-12-28", 7, 100, 200).Accepted);
        var r2 = MaterialShopPurchaseAttemptRules.Reserve(locked.State, 2, "2026-12-28", 9, 50, 100);
        var p2 = MaterialShopPurchaseAttemptRules.MarkPending(r2.State, 2);
        var rejected = MaterialShopPurchaseAttemptRules.MarkRejected(p2.State, 2, MaterialShopPurchaseRejectionCategory.InsufficientGold);
        Assert.True(rejected.Accepted);
        Assert.Equal((int)MaterialShopPurchaseRejectionCategory.InsufficientGold, rejected.State.Entries[1].Rejection);
        Assert.False(MaterialShopPurchaseAttemptRules.Reserve(rejected.State, 3, "2026-12-28", 9, 50, 200).Accepted);
    }

    [Fact]
    public void invalid_inputs_and_transitions_rejected()
    {
        Assert.False(MaterialShopPurchaseAttemptRules.Reserve(MaterialShopPurchaseAttemptLedger.Empty, 0, "2026-12-28", 7, 100, 100).Accepted);
        Assert.False(MaterialShopPurchaseAttemptRules.Reserve(MaterialShopPurchaseAttemptLedger.Empty, 1, "", 7, 100, 100).Accepted);
        Assert.False(MaterialShopPurchaseAttemptRules.Reserve(MaterialShopPurchaseAttemptLedger.Empty, 1, "2026-12-28", 0, 100, 100).Accepted);
        Assert.False(MaterialShopPurchaseAttemptRules.Reserve(MaterialShopPurchaseAttemptLedger.Empty, 1, "2026-12-28", 7, 0, 100).Accepted);
        Assert.False(MaterialShopPurchaseAttemptRules.Reserve(MaterialShopPurchaseAttemptLedger.Empty, 1, "2026-12-28", 7, 100, -1).Accepted);
        var r = MaterialShopPurchaseAttemptRules.Reserve(MaterialShopPurchaseAttemptLedger.Empty, 1, "2026-12-28", 7, 100, 100);
        Assert.False(MaterialShopPurchaseAttemptRules.MarkConfirmed(r.State, 1).Accepted);
        Assert.False(MaterialShopPurchaseAttemptRules.MarkPending(r.State, 99).Accepted);
        var p = MaterialShopPurchaseAttemptRules.MarkPending(r.State, 1);
        Assert.False(MaterialShopPurchaseAttemptRules.MarkPending(p.State, 1).Accepted);
        Assert.False(MaterialShopPurchaseAttemptRules.IsValid(Ledger(new(2, "2026-12-28", 7, 100, 100, MaterialShopPurchaseAttemptPhase.Reserved, -1), new(1, "2026-12-28", 8, 100, 100, MaterialShopPurchaseAttemptPhase.Reserved, -1))));
        Assert.False(MaterialShopPurchaseAttemptRules.IsValid(Ledger(new MaterialShopPurchaseAttemptEntry(1, "2026-12-28", 7, 100, 100, MaterialShopPurchaseAttemptPhase.Reserved, 0))));
    }
}