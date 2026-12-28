using System.Collections.Immutable;
using MyGardenWorld.Rules.FlowerRack;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class FlowerArtFirstShareRulesTests
{
    [Fact]
    public void reserve_then_pending_then_confirmed_flow()
    {
        var r = FlowerArtFirstShareRules.Reserve(FlowerArtFirstShareLedger.Empty, 1, "2026-12-28", 301722, 0);
        Assert.True(r.Accepted); Assert.Equal(FlowerArtFirstSharePhase.Reserved, r.State.Entries[0].Phase);
        var p = FlowerArtFirstShareRules.MarkPending(r.State, 1);
        Assert.True(p.Accepted); Assert.Equal(FlowerArtFirstSharePhase.Pending, p.State.Entries[0].Phase);
        var c = FlowerArtFirstShareRules.MarkConfirmed(p.State, 1);
        Assert.True(c.Accepted); Assert.Equal(FlowerArtFirstSharePhase.Confirmed, c.State.Entries[0].Phase);
    }

    [Fact]
    public void duplicate_day_and_art_blocked_regardless_of_phase()
    {
        var r = FlowerArtFirstShareRules.Reserve(FlowerArtFirstShareLedger.Empty, 1, "2026-12-28", 301722, 0);
        var dup = FlowerArtFirstShareRules.Reserve(r.State, 2, "2026-12-28", 301722, 0);
        Assert.False(dup.Accepted); Assert.Equal("flower-art-first-share-already-recorded", dup.Reason);
        var otherDay = FlowerArtFirstShareRules.Reserve(r.State, 2, "2026-12-29", 301722, 0);
        Assert.True(otherDay.Accepted);
    }

    [Fact]
    public void cycle_limit_blocks_second_reservation()
    {
        var r = FlowerArtFirstShareRules.Reserve(FlowerArtFirstShareLedger.Empty, 1, "2026-12-28", 301722, cycleAttempts: 1);
        Assert.False(r.Accepted); Assert.Equal("flower-art-first-share-cycle-limit", r.Reason);
    }

    [Fact]
    public void daily_cap_of_five_blocks_sixth()
    {
        var state = FlowerArtFirstShareLedger.Empty;
        for (var i = 1; i <= 5; i++)
        {
            var r = FlowerArtFirstShareRules.Reserve(state, i, "2026-12-28", 300000 + i, 0);
            Assert.True(r.Accepted); state = r.State;
        }
        var sixth = FlowerArtFirstShareRules.Reserve(state, 6, "2026-12-28", 300006, 0);
        Assert.False(sixth.Accepted); Assert.Equal("flower-art-first-share-daily-limit", sixth.Reason);
    }

    [Fact]
    public void confirm_requires_pending_first()
    {
        var r = FlowerArtFirstShareRules.Reserve(FlowerArtFirstShareLedger.Empty, 1, "2026-12-28", 301722, 0);
        var early = FlowerArtFirstShareRules.MarkConfirmed(r.State, 1);
        Assert.False(early.Accepted); Assert.Equal("flower-art-first-share-not-pending", early.Reason);
        Assert.Equal(FlowerArtFirstSharePhase.Reserved, early.State.Entries[0].Phase);
    }

    [Fact]
    public void invalid_state_fails_closed()
    {
        var bad = new FlowerArtFirstShareLedger(ImmutableArray.Create(new FlowerArtFirstShareEntry(1, "2026-12-28", 301722, FlowerArtFirstSharePhase.Reserved), new FlowerArtFirstShareEntry(1, "2026-12-28", 301723, FlowerArtFirstSharePhase.Reserved)));
        Assert.False(FlowerArtFirstShareRules.IsValid(bad));
        var r = FlowerArtFirstShareRules.Reserve(bad, 2, "2026-12-28", 301724, 0);
        Assert.False(r.Accepted); Assert.Equal(FlowerArtFirstShareLedger.Empty, r.State);
    }

    [Fact]
    public void invalid_inputs_rejected()
    {
        Assert.False(FlowerArtFirstShareRules.Reserve(FlowerArtFirstShareLedger.Empty, 0, "2026-12-28", 301722, 0).Accepted);
        Assert.False(FlowerArtFirstShareRules.Reserve(FlowerArtFirstShareLedger.Empty, 1, " ", 301722, 0).Accepted);
        Assert.False(FlowerArtFirstShareRules.Reserve(FlowerArtFirstShareLedger.Empty, 1, "2026-12-28", 0, 0).Accepted);
    }

    [Fact]
    public void pending_can_lock_unknown_and_terminal_blocks_duplicate()
    {
        var r = FlowerArtFirstShareRules.Reserve(FlowerArtFirstShareLedger.Empty, 1, "2026-12-28", 301722, 0);
        var locked = FlowerArtFirstShareRules.MarkLockedUnknown(r.State, 1);
        Assert.False(locked.Accepted); Assert.Equal("flower-art-first-share-not-pending", locked.Reason);
        var p = FlowerArtFirstShareRules.MarkPending(r.State, 1);
        var l = FlowerArtFirstShareRules.MarkLockedUnknown(p.State, 1);
        Assert.True(l.Accepted); Assert.Equal(FlowerArtFirstSharePhase.LockedUnknown, l.State.Entries[0].Phase);
        Assert.Equal(-1, l.State.Entries[0].Rejection);
        Assert.False(FlowerArtFirstShareRules.MarkConfirmed(l.State, 1).Accepted);
        var dup = FlowerArtFirstShareRules.Reserve(l.State, 2, "2026-12-28", 301722, 0);
        Assert.False(dup.Accepted); Assert.Equal("flower-art-first-share-already-recorded", dup.Reason);
    }

    [Fact]
    public void pending_can_be_rejected_with_category_and_requires_pending()
    {
        var r = FlowerArtFirstShareRules.Reserve(FlowerArtFirstShareLedger.Empty, 1, "2026-12-28", 301722, 0);
        var early = FlowerArtFirstShareRules.MarkRejected(r.State, 1, FlowerArtFirstShareRejectionCategory.ServerRejected);
        Assert.False(early.Accepted); Assert.Equal("flower-art-first-share-not-pending", early.Reason);
        var p = FlowerArtFirstShareRules.MarkPending(r.State, 1);
        var rej = FlowerArtFirstShareRules.MarkRejected(p.State, 1, FlowerArtFirstShareRejectionCategory.EvidenceInsufficient);
        Assert.True(rej.Accepted);
        Assert.Equal(FlowerArtFirstSharePhase.Rejected, rej.State.Entries[0].Phase);
        Assert.Equal((int)FlowerArtFirstShareRejectionCategory.EvidenceInsufficient, rej.State.Entries[0].Rejection);
        var badCategory = FlowerArtFirstShareRules.MarkRejected(p.State, 1, (FlowerArtFirstShareRejectionCategory)99);
        Assert.False(badCategory.Accepted); Assert.Equal("flower-art-first-share-rejection-category-invalid", badCategory.Reason);
    }

    [Fact]
    public void rejection_field_must_match_phase()
    {
        var rejectedNoCategory = new FlowerArtFirstShareLedger(ImmutableArray.Create(new FlowerArtFirstShareEntry(1, "2026-12-28", 301722, FlowerArtFirstSharePhase.Rejected)));
        Assert.False(FlowerArtFirstShareRules.IsValid(rejectedNoCategory));
        var pendingWithCategory = new FlowerArtFirstShareLedger(ImmutableArray.Create(new FlowerArtFirstShareEntry(1, "2026-12-28", 301722, FlowerArtFirstSharePhase.Pending, 0)));
        Assert.False(FlowerArtFirstShareRules.IsValid(pendingWithCategory));
        var rejectedOk = new FlowerArtFirstShareLedger(ImmutableArray.Create(new FlowerArtFirstShareEntry(1, "2026-12-28", 301722, FlowerArtFirstSharePhase.Rejected, 2)));
        Assert.True(FlowerArtFirstShareRules.IsValid(rejectedOk));
    }

    [Fact]
    public void full_ledger_rejects_new_reserve_and_keeps_locked_unknown()
    {
        var state = FlowerArtFirstShareLedger.Empty;
        for (var i = 1; i <= FlowerArtFirstShareRules.MaxKeptAttempts; i++)
        {
            var r = FlowerArtFirstShareRules.Reserve(state, i, $"2026-12-{1 + (i - 1) / 5:D2}", 300000 + i, 0);
            Assert.True(r.Accepted); state = r.State;
        }
        var over = FlowerArtFirstShareRules.Reserve(state, FlowerArtFirstShareRules.MaxKeptAttempts + 1, "2027-01-01", 400001, 0);
        Assert.False(over.Accepted); Assert.Equal("flower-art-first-share-ledger-full", over.Reason);
        Assert.Equal(state, over.State);
        var locked = FlowerArtFirstShareRules.MarkLockedUnknown(state, FlowerArtFirstShareRules.MaxKeptAttempts);
        Assert.False(locked.Accepted); Assert.Equal("flower-art-first-share-not-pending", locked.Reason);
    }
}
