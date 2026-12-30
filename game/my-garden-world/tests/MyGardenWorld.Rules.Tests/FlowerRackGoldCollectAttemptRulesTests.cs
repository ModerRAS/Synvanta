using System.Collections.Immutable;
using MyGardenWorld.Rules.FlowerRack;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class FlowerRackGoldCollectAttemptRulesTests
{
    private static FlowerRackGoldCollectAttemptLedger Ledger(params FlowerRackGoldCollectAttemptEntry[] entries) => new(entries.ToImmutableArray());

    [Fact]
    public void reserve_then_full_lifecycle_confirms()
    {
        var reserved = FlowerRackGoldCollectAttemptRules.Reserve(FlowerRackGoldCollectAttemptLedger.Empty, 1, "2026-12-28", "rack-batch-1", 3, 1000);
        Assert.True(reserved.Accepted);
        var pending = FlowerRackGoldCollectAttemptRules.MarkPending(reserved.State, 1);
        Assert.True(pending.Accepted);
        var confirmed = FlowerRackGoldCollectAttemptRules.MarkConfirmed(pending.State, 1);
        Assert.True(confirmed.Accepted);
        Assert.Equal(FlowerRackGoldCollectAttemptPhase.Confirmed, confirmed.State.Entries[0].Phase);
    }

    [Fact]
    public void duplicate_collect_day_rejected()
    {
        var first = FlowerRackGoldCollectAttemptRules.Reserve(FlowerRackGoldCollectAttemptLedger.Empty, 1, "2026-12-28", "rack-batch-1", 3, 1000);
        Assert.Equal("flower-rack-gold-collect-attempt-collect-day-already-attempted", FlowerRackGoldCollectAttemptRules.Reserve(first.State, 2, "2026-12-28", "rack-batch-1", 3, 1001).Reason);
        Assert.True(FlowerRackGoldCollectAttemptRules.Reserve(first.State, 2, "2026-12-28", "rack-batch-2", 1, 1001).Accepted);
        Assert.True(FlowerRackGoldCollectAttemptRules.Reserve(first.State, 3, "2026-12-29", "rack-batch-1", 3, 1001).Accepted);
    }

    [Fact]
    public void transitions_require_phase_order_and_rejection_categories()
    {
        var reserved = FlowerRackGoldCollectAttemptRules.Reserve(FlowerRackGoldCollectAttemptLedger.Empty, 1, "2026-12-28", "rack-batch-1", 3, 1000);
        Assert.Equal("flower-rack-gold-collect-attempt-not-pending", FlowerRackGoldCollectAttemptRules.MarkConfirmed(reserved.State, 1).Reason);
        var pending = FlowerRackGoldCollectAttemptRules.MarkPending(reserved.State, 1);
        var rejected = FlowerRackGoldCollectAttemptRules.MarkRejected(pending.State, 1, FlowerRackGoldCollectRejectionCategory.NoMatureGold);
        Assert.True(rejected.Accepted);
        Assert.Equal((int)FlowerRackGoldCollectRejectionCategory.NoMatureGold, rejected.State.Entries[0].Rejection);
        Assert.False(FlowerRackGoldCollectAttemptRules.IsValid(Ledger(new FlowerRackGoldCollectAttemptEntry(1, "2026-12-28", "rack-batch-1", 3, 1000, FlowerRackGoldCollectAttemptPhase.Reserved, 0))));
        Assert.False(FlowerRackGoldCollectAttemptRules.IsValid(Ledger(new FlowerRackGoldCollectAttemptEntry(1, "2026-12-28", "rack-batch-1", 0, 1000, FlowerRackGoldCollectAttemptPhase.Reserved, -1))));
    }

    [Fact]
    public void attempted_and_locked_collect_keys_for_day()
    {
        var first = FlowerRackGoldCollectAttemptRules.Reserve(FlowerRackGoldCollectAttemptLedger.Empty, 1, "2026-12-28", "batch-b", 2, 1000);
        var second = FlowerRackGoldCollectAttemptRules.Reserve(first.State, 2, "2026-12-28", "batch-a", 1, 1000);
        var locked = FlowerRackGoldCollectAttemptRules.MarkLockedUnknown(FlowerRackGoldCollectAttemptRules.MarkPending(second.State, 2).State, 2);
        Assert.True(locked.Accepted);
        var attempted = FlowerRackGoldCollectAttemptRules.AttemptedCollectKeysForDay(locked.State, "2026-12-28");
        Assert.Equal(2, attempted.Count); Assert.Equal("batch-a", attempted[0]); Assert.Equal("batch-b", attempted[1]);
        var lockedKeys = FlowerRackGoldCollectAttemptRules.LockedCollectKeysForDay(locked.State, "2026-12-28");
        Assert.Single(lockedKeys); Assert.Equal("batch-a", lockedKeys[0]);
        Assert.Empty(FlowerRackGoldCollectAttemptRules.AttemptedCollectKeysForDay(locked.State, "2026-12-29"));
    }

    [Fact]
    public void reserve_rejects_smaller_unique_id_but_accepts_next_increasing()
    {
        var first = FlowerRackGoldCollectAttemptRules.Reserve(FlowerRackGoldCollectAttemptLedger.Empty, 5, "2026-12-28", "rack-batch-1", 3, 1000);
        Assert.True(first.Accepted);
        var smaller = FlowerRackGoldCollectAttemptRules.Reserve(first.State, 2, "2026-12-28", "rack-batch-2", 3, 1001);
        Assert.False(smaller.Accepted); Assert.Equal("flower-rack-gold-collect-attempt-id-not-increasing", smaller.Reason); Assert.True(first.State.Equals(smaller.State));
        Assert.True(FlowerRackGoldCollectAttemptRules.Reserve(first.State, 6, "2026-12-28", "rack-batch-2", 3, 1001).Accepted);
    }

    [Theory]
    [InlineData("2026-12-28", true)]
    [InlineData("2026-2-3", false)]
    [InlineData("2026-02-30", false)]
    [InlineData(" ", false)]
    [InlineData("", false)]
    [InlineData(" 2026-12-28", false)]
    [InlineData("2026-12-28 ", false)]
    [InlineData("2026/12/28", false)]
    [InlineData("2026-13-01", false)]
    [InlineData("2026-12-32", false)]
    [InlineData("2026-12-28x", false)]
    public void canonical_day_key_strictness(string dayKey, bool expected) =>
        Assert.Equal(expected, FlowerRackGoldCollectAttemptRules.IsCanonicalDayKey(dayKey));

    [Fact]
    public void reserve_and_is_valid_reject_non_canonical_day_key()
    {
        Assert.False(FlowerRackGoldCollectAttemptRules.Reserve(FlowerRackGoldCollectAttemptLedger.Empty, 1, "2026-2-3", "rack-batch-1", 3, 1000).Accepted);
        Assert.False(FlowerRackGoldCollectAttemptRules.Reserve(FlowerRackGoldCollectAttemptLedger.Empty, 1, " 2026-12-28", "rack-batch-1", 3, 1000).Accepted);
        Assert.False(FlowerRackGoldCollectAttemptRules.IsValid(Ledger(new FlowerRackGoldCollectAttemptEntry(1, "2026-02-30", "rack-batch-1", 3, 1000, FlowerRackGoldCollectAttemptPhase.Reserved, -1))));
        Assert.Equal("2026-11", FlowerRackGoldCollectAttemptRules.MonthKeyOf("2026-11-30"));
        Assert.Null(FlowerRackGoldCollectAttemptRules.MonthKeyOf("2026-2-3"));
    }

    [Fact]
    public void partition_archivable_phase_by_date_matrix()
    {
        var state = Ledger(
            new FlowerRackGoldCollectAttemptEntry(1, "2026-12-27", "a", 1, 1000, FlowerRackGoldCollectAttemptPhase.Confirmed, -1),
            new FlowerRackGoldCollectAttemptEntry(2, "2026-12-27", "b", 1, 1000, FlowerRackGoldCollectAttemptPhase.Rejected, 1),
            new FlowerRackGoldCollectAttemptEntry(3, "2026-12-27", "c", 1, 1000, FlowerRackGoldCollectAttemptPhase.Reserved, -1),
            new FlowerRackGoldCollectAttemptEntry(4, "2026-12-27", "d", 1, 1000, FlowerRackGoldCollectAttemptPhase.Pending, -1),
            new FlowerRackGoldCollectAttemptEntry(5, "2026-12-27", "e", 1, 1000, FlowerRackGoldCollectAttemptPhase.LockedUnknown, -1),
            new FlowerRackGoldCollectAttemptEntry(6, "2026-12-28", "f", 1, 1000, FlowerRackGoldCollectAttemptPhase.Confirmed, -1),
            new FlowerRackGoldCollectAttemptEntry(7, "2026-12-29", "g", 1, 1000, FlowerRackGoldCollectAttemptPhase.Confirmed, -1));
        Assert.True(FlowerRackGoldCollectAttemptRules.TryPartitionArchivable(state, "2026-12-28", out var byMonth, out var remaining));
        Assert.Single(byMonth);
        Assert.Equal(new long[] { 1, 2 }, byMonth["2026-12"].Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 3, 4, 5, 6, 7 }, remaining.Entries.Select(e => e.AttemptId).ToArray());
        Assert.False(FlowerRackGoldCollectAttemptRules.TryPartitionArchivable(state, "2026-12-2", out _, out _));
        Assert.False(FlowerRackGoldCollectAttemptRules.TryPartitionArchivable(state, "2026/12/28", out _, out _));
    }

    [Fact]
    public void merge_archive_rejects_dirty_phase_bad_rejection_and_conflicts()
    {
        var existing = Ledger(new FlowerRackGoldCollectAttemptEntry(1, "2026-12-27", "a", 1, 1000, FlowerRackGoldCollectAttemptPhase.Confirmed, -1));
        var dirty = new FlowerRackGoldCollectAttemptEntry(2, "2026-12-27", "b", 1, 1000, FlowerRackGoldCollectAttemptPhase.Pending, -1);
        Assert.False(FlowerRackGoldCollectAttemptRules.TryMergeArchive(existing, new[] { dirty }, out _));
        var badRejection = new FlowerRackGoldCollectAttemptEntry(2, "2026-12-27", "b", 1, 1000, FlowerRackGoldCollectAttemptPhase.Rejected, -1);
        Assert.False(FlowerRackGoldCollectAttemptRules.TryMergeArchive(existing, new[] { badRejection }, out _));
        var confirmedWithRejection = new FlowerRackGoldCollectAttemptEntry(2, "2026-12-27", "b", 1, 1000, FlowerRackGoldCollectAttemptPhase.Confirmed, 1);
        Assert.False(FlowerRackGoldCollectAttemptRules.TryMergeArchive(existing, new[] { confirmedWithRejection }, out _));
        var idConflict = new FlowerRackGoldCollectAttemptEntry(1, "2026-12-27", "a", 2, 1000, FlowerRackGoldCollectAttemptPhase.Confirmed, -1);
        Assert.False(FlowerRackGoldCollectAttemptRules.TryMergeArchive(existing, new[] { idConflict }, out _));
        var keyConflict = new FlowerRackGoldCollectAttemptEntry(2, "2026-12-27", "a", 1, 1000, FlowerRackGoldCollectAttemptPhase.Confirmed, -1);
        Assert.False(FlowerRackGoldCollectAttemptRules.TryMergeArchive(existing, new[] { keyConflict }, out _));
        var identical = new FlowerRackGoldCollectAttemptEntry(1, "2026-12-27", "a", 1, 1000, FlowerRackGoldCollectAttemptPhase.Confirmed, -1);
        Assert.True(FlowerRackGoldCollectAttemptRules.TryMergeArchive(existing, new[] { identical }, out var merged));
        Assert.Single(merged.Entries);
        var unsorted = new FlowerRackGoldCollectAttemptEntry(3, "2026-12-26", "c", 1, 1000, FlowerRackGoldCollectAttemptPhase.Confirmed, -1);
        Assert.True(FlowerRackGoldCollectAttemptRules.TryMergeArchive(existing, new[] { unsorted }, out merged));
        Assert.Equal(new long[] { 1, 3 }, merged.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Theory]
    [InlineData(FlowerRackGoldCollectAttemptPhase.Reserved, -1)]
    [InlineData(FlowerRackGoldCollectAttemptPhase.Pending, -1)]
    [InlineData(FlowerRackGoldCollectAttemptPhase.LockedUnknown, -1)]
    [InlineData(FlowerRackGoldCollectAttemptPhase.Rejected, -1)]
    [InlineData(FlowerRackGoldCollectAttemptPhase.Rejected, 99)]
    [InlineData(FlowerRackGoldCollectAttemptPhase.Confirmed, 1)]
    public void merge_archive_rejects_non_terminal_or_bad_rejection_in_existing(FlowerRackGoldCollectAttemptPhase phase, int rejection)
    {
        var existing = Ledger(new FlowerRackGoldCollectAttemptEntry(1, "2026-12-27", "a", 1, 1000, phase, rejection));
        var incoming = new[] { new FlowerRackGoldCollectAttemptEntry(2, "2026-12-27", "b", 1, 1000, FlowerRackGoldCollectAttemptPhase.Confirmed, -1) };
        Assert.False(FlowerRackGoldCollectAttemptRules.TryMergeArchive(existing, incoming, out _));
    }

    [Fact]
    public void merge_archive_month_capacity_499_500_501()
    {
        FlowerRackGoldCollectAttemptEntry Make(long id) => new(id, "2026-12-27", "k-" + id, 1, 1000, FlowerRackGoldCollectAttemptPhase.Confirmed, -1);
        var existing499 = Ledger(Enumerable.Range(1, 499).Select(i => Make(i)).ToArray());
        Assert.True(FlowerRackGoldCollectAttemptRules.TryMergeArchive(existing499, new[] { Make(500) }, out var merged));
        Assert.Equal(FlowerRackGoldCollectAttemptRules.MaxArchivedAttemptsPerMonth, merged.Entries.Length);
        var existing500 = Ledger(Enumerable.Range(1, 500).Select(i => Make(i)).ToArray());
        Assert.False(FlowerRackGoldCollectAttemptRules.TryMergeArchive(existing500, new[] { Make(501) }, out _));
        Assert.False(FlowerRackGoldCollectAttemptRules.TryMergeArchive(existing499, new[] { Make(500), Make(501) }, out _));
    }
}
