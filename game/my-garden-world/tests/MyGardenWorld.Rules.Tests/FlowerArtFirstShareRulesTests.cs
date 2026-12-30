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
            var r = FlowerArtFirstShareRules.Reserve(state, i, $"2026-{1 + (i - 1) / 28 % 12:D2}-{1 + (i - 1) % 28:D2}", 300000 + i, 0);
            Assert.True(r.Accepted); state = r.State;
        }
        var over = FlowerArtFirstShareRules.Reserve(state, FlowerArtFirstShareRules.MaxKeptAttempts + 1, "2027-01-01", 400001, 0);
        Assert.False(over.Accepted); Assert.Equal("flower-art-first-share-ledger-full", over.Reason);
        Assert.Equal(state, over.State);
        var locked = FlowerArtFirstShareRules.MarkLockedUnknown(state, FlowerArtFirstShareRules.MaxKeptAttempts);
        Assert.False(locked.Accepted); Assert.Equal("flower-art-first-share-not-pending", locked.Reason);
    }

    [Fact]
    public void max_archived_attempts_per_month_is_500() => Assert.Equal(500, FlowerArtFirstShareRules.MaxArchivedAttemptsPerMonth);

    [Theory]
    [InlineData("2026-02-03")]
    [InlineData("2026-12-28")]
    [InlineData("2024-02-29")]
    public void canonical_day_keys_are_valid(string dayKey) => Assert.True(FlowerArtFirstShareRules.IsValidDayKey(dayKey));

    [Theory]
    [InlineData("2026-2-3")]
    [InlineData("2026-02-30")]
    [InlineData("2026-02-29")]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(" 2026-02-03")]
    [InlineData("2026-02-03 ")]
    [InlineData("2026/02/03")]
    [InlineData("2026-02-03T00:00:00")]
    [InlineData("2026-13-01")]
    [InlineData("2026-00-10")]
    [InlineData("2026-01-00")]
    [InlineData(null)]
    public void non_canonical_day_keys_are_rejected(string? dayKey) => Assert.False(FlowerArtFirstShareRules.IsValidDayKey(dayKey));

    [Theory]
    [InlineData("2026-02", true)]
    [InlineData("2026-13", false)]
    [InlineData("2026-2", false)]
    [InlineData("2026-02 ", false)]
    [InlineData("", false)]
    public void month_key_must_be_canonical(string monthKey, bool expected) => Assert.Equal(expected, FlowerArtFirstShareRules.IsValidMonthKey(monthKey));

    [Fact]
    public void reserve_rejects_non_canonical_day_key()
    {
        foreach (var dayKey in new[] { "2026-2-3", "2026-02-30", " 2026-02-03", "2026-02-03 " })
        {
            var r = FlowerArtFirstShareRules.Reserve(FlowerArtFirstShareLedger.Empty, 1, dayKey, 301722, 0);
            Assert.False(r.Accepted);
            Assert.Equal("flower-art-first-share-input-invalid", r.Reason);
        }
    }

    [Fact]
    public void is_valid_rejects_non_canonical_day_key_entry()
    {
        var bad = new FlowerArtFirstShareLedger(ImmutableArray.Create(new FlowerArtFirstShareEntry(1, "2026-2-3", 301722, FlowerArtFirstSharePhase.Confirmed, FlowerArtFirstShareRules.NoRejection)));
        Assert.False(FlowerArtFirstShareRules.IsValid(bad));
    }

    private static FlowerArtFirstShareLedger Ledger(params FlowerArtFirstShareEntry[] entries) => new(ImmutableArray.Create(entries));

    private static FlowerArtFirstShareEntry Confirmed(long id, string day, long art) => new(id, day, art, FlowerArtFirstSharePhase.Confirmed, FlowerArtFirstShareRules.NoRejection);

    private static FlowerArtFirstShareEntry Rejected(long id, string day, long art) => new(id, day, art, FlowerArtFirstSharePhase.Rejected, 0);

    [Theory]
    [InlineData(FlowerArtFirstSharePhase.Confirmed, "2026-02-01", true)]
    [InlineData(FlowerArtFirstSharePhase.Rejected, "2026-02-01", true)]
    [InlineData(FlowerArtFirstSharePhase.Reserved, "2026-02-01", false)]
    [InlineData(FlowerArtFirstSharePhase.Pending, "2026-02-01", false)]
    [InlineData(FlowerArtFirstSharePhase.LockedUnknown, "2026-02-01", false)]
    [InlineData(FlowerArtFirstSharePhase.Confirmed, "2026-03-01", false)]
    [InlineData(FlowerArtFirstSharePhase.Rejected, "2026-03-02", false)]
    [InlineData(FlowerArtFirstSharePhase.Confirmed, "2026-02-28", true)]
    public void partition_archives_only_terminal_entries_strictly_before_current_day(FlowerArtFirstSharePhase phase, string day, bool archivable)
    {
        var entry = phase == FlowerArtFirstSharePhase.Rejected ? Rejected(1, day, 301722) : new FlowerArtFirstShareEntry(1, day, 301722, phase, FlowerArtFirstShareRules.NoRejection);
        Assert.True(FlowerArtFirstShareRules.TryPartition(Ledger(entry), "2026-03-01", out var kept, out var archived));
        Assert.Equal(archivable ? 0 : 1, kept!.Entries.Length);
        Assert.Equal(archivable ? 1 : 0, archived!.Entries.Length);
    }

    [Fact]
    public void partition_rejects_invalid_current_day_key_and_dirty_ledger()
    {
        Assert.False(FlowerArtFirstShareRules.TryPartition(Ledger(Confirmed(1, "2026-02-01", 301722)), "2026-2-3", out _, out _));
        var dirty = Ledger(new FlowerArtFirstShareEntry(1, "2026-2-1", 301722, FlowerArtFirstSharePhase.Confirmed, FlowerArtFirstShareRules.NoRejection));
        Assert.False(FlowerArtFirstShareRules.TryPartition(dirty, "2026-03-01", out _, out _));
    }

    [Fact]
    public void partition_splits_multiple_months_and_keeps_ascending_ids()
    {
        var state = Ledger(Confirmed(1, "2025-12-31", 301723), Confirmed(2, "2026-01-15", 301722), Rejected(3, "2026-02-01", 301724), new FlowerArtFirstShareEntry(4, "2026-03-01", 301725, FlowerArtFirstSharePhase.Reserved, FlowerArtFirstShareRules.NoRejection));
        Assert.True(FlowerArtFirstShareRules.TryPartition(state, "2026-03-01", out var kept, out var archived));
        Assert.Equal(new long[] { 4 }, kept!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 1, 2, 3 }, archived!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void merge_archive_is_idempotent_for_identical_entries()
    {
        var existing = Ledger(Confirmed(1, "2026-01-15", 301722));
        Assert.True(FlowerArtFirstShareRules.TryMergeArchive(existing, new[] { Confirmed(1, "2026-01-15", 301722) }, FlowerArtFirstShareRules.MaxArchivedAttemptsPerMonth, out var merged));
        Assert.Equal(existing, merged);
    }

    [Fact]
    public void merge_archive_rejects_business_key_and_attempt_id_conflicts()
    {
        var existing = Ledger(Confirmed(1, "2026-01-15", 301722));
        Assert.False(FlowerArtFirstShareRules.TryMergeArchive(existing, new[] { Confirmed(2, "2026-01-15", 301722) }, FlowerArtFirstShareRules.MaxArchivedAttemptsPerMonth, out _));
        Assert.False(FlowerArtFirstShareRules.TryMergeArchive(existing, new[] { Confirmed(1, "2026-01-16", 301723) }, FlowerArtFirstShareRules.MaxArchivedAttemptsPerMonth, out _));
        Assert.False(FlowerArtFirstShareRules.TryMergeArchive(existing, new[] { new FlowerArtFirstShareEntry(2, "2026-01-16", 301723, FlowerArtFirstSharePhase.Reserved, FlowerArtFirstShareRules.NoRejection) }, FlowerArtFirstShareRules.MaxArchivedAttemptsPerMonth, out _));
    }

    [Fact]
    public void merge_archive_rejects_month_overflow()
    {
        var entries = Enumerable.Range(1, 501).Select(i => Confirmed(i, "2026-01-15", 300000 + i)).ToArray();
        Assert.False(FlowerArtFirstShareRules.TryMergeArchive(FlowerArtFirstShareLedger.Empty, entries, FlowerArtFirstShareRules.MaxArchivedAttemptsPerMonth, out _));
        Assert.True(FlowerArtFirstShareRules.TryMergeArchive(FlowerArtFirstShareLedger.Empty, entries.Take(500).ToArray(), FlowerArtFirstShareRules.MaxArchivedAttemptsPerMonth, out var merged));
        Assert.Equal(500, merged!.Entries.Length);
    }

    [Fact]
    public void merge_archive_sorts_by_attempt_id()
    {
        Assert.True(FlowerArtFirstShareRules.TryMergeArchive(Ledger(Confirmed(3, "2026-01-15", 301724)), new[] { Confirmed(1, "2026-01-15", 301722), Confirmed(2, "2026-01-16", 301723) }, FlowerArtFirstShareRules.MaxArchivedAttemptsPerMonth, out var merged));
        Assert.Equal(new long[] { 1, 2, 3 }, merged!.Entries.Select(e => e.AttemptId).ToArray());
    }
}
