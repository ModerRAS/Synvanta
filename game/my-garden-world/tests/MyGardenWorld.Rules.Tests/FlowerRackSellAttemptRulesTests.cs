using System.Collections.Immutable;
using MyGardenWorld.Rules.FlowerRack;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class FlowerRackSellAttemptRulesTests
{
    private static FlowerRackSellAttemptLedger Ledger(params FlowerRackSellAttemptEntry[] entries) => new(entries.ToImmutableArray());

    [Fact]
    public void reserve_then_full_lifecycle_confirms()
    {
        var reserved = FlowerRackSellAttemptRules.Reserve(FlowerRackSellAttemptLedger.Empty, 1, "2026-12-28", "sell-batch-1", 3, 1000);
        Assert.True(reserved.Accepted);
        var pending = FlowerRackSellAttemptRules.MarkPending(reserved.State, 1);
        Assert.True(pending.Accepted);
        var confirmed = FlowerRackSellAttemptRules.MarkConfirmed(pending.State, 1);
        Assert.True(confirmed.Accepted);
        Assert.Equal(FlowerRackSellAttemptPhase.Confirmed, confirmed.State.Entries[0].Phase);
    }

    [Fact]
    public void duplicate_collect_day_rejected()
    {
        var first = FlowerRackSellAttemptRules.Reserve(FlowerRackSellAttemptLedger.Empty, 1, "2026-12-28", "sell-batch-1", 3, 1000);
        Assert.Equal("flower-rack-sell-attempt-sell-day-already-attempted", FlowerRackSellAttemptRules.Reserve(first.State, 2, "2026-12-28", "sell-batch-1", 3, 1001).Reason);
        Assert.True(FlowerRackSellAttemptRules.Reserve(first.State, 2, "2026-12-28", "sell-batch-2", 1, 1001).Accepted);
        Assert.True(FlowerRackSellAttemptRules.Reserve(first.State, 3, "2026-12-29", "sell-batch-1", 3, 1001).Accepted);
    }

    [Fact]
    public void transitions_require_phase_order_and_rejection_categories()
    {
        var reserved = FlowerRackSellAttemptRules.Reserve(FlowerRackSellAttemptLedger.Empty, 1, "2026-12-28", "sell-batch-1", 3, 1000);
        Assert.Equal("flower-rack-sell-attempt-not-pending", FlowerRackSellAttemptRules.MarkConfirmed(reserved.State, 1).Reason);
        var pending = FlowerRackSellAttemptRules.MarkPending(reserved.State, 1);
        var rejected = FlowerRackSellAttemptRules.MarkRejected(pending.State, 1, FlowerRackSellRejectionCategory.NoMatureItem);
        Assert.True(rejected.Accepted);
        Assert.Equal((int)FlowerRackSellRejectionCategory.NoMatureItem, rejected.State.Entries[0].Rejection);
        Assert.False(FlowerRackSellAttemptRules.IsValid(Ledger(new FlowerRackSellAttemptEntry(1, "2026-12-28", "sell-batch-1", 3, 1000, FlowerRackSellAttemptPhase.Reserved, 0))));
        Assert.False(FlowerRackSellAttemptRules.IsValid(Ledger(new FlowerRackSellAttemptEntry(1, "2026-12-28", "sell-batch-1", 0, 1000, FlowerRackSellAttemptPhase.Reserved, -1))));
    }

    [Fact]
    public void attempted_and_locked_collect_keys_for_day()
    {
        var first = FlowerRackSellAttemptRules.Reserve(FlowerRackSellAttemptLedger.Empty, 1, "2026-12-28", "batch-b", 2, 1000);
        var second = FlowerRackSellAttemptRules.Reserve(first.State, 2, "2026-12-28", "batch-a", 1, 1000);
        var locked = FlowerRackSellAttemptRules.MarkLockedUnknown(FlowerRackSellAttemptRules.MarkPending(second.State, 2).State, 2);
        Assert.True(locked.Accepted);
        var attempted = FlowerRackSellAttemptRules.AttemptedSellKeysForDay(locked.State, "2026-12-28");
        Assert.Equal(2, attempted.Count); Assert.Equal("batch-a", attempted[0]); Assert.Equal("batch-b", attempted[1]);
        var lockedKeys = FlowerRackSellAttemptRules.LockedSellKeysForDay(locked.State, "2026-12-28");
        Assert.Single(lockedKeys); Assert.Equal("batch-a", lockedKeys[0]);
        Assert.Empty(FlowerRackSellAttemptRules.AttemptedSellKeysForDay(locked.State, "2026-12-29"));
    }

    [Fact]
    public void reserve_rejects_smaller_unique_id_but_accepts_next_increasing()
    {
        var first = FlowerRackSellAttemptRules.Reserve(FlowerRackSellAttemptLedger.Empty, 5, "2026-12-28", "sell-batch-1", 3, 1000);
        Assert.True(first.Accepted);
        var smaller = FlowerRackSellAttemptRules.Reserve(first.State, 2, "2026-12-28", "sell-batch-2", 3, 1001);
        Assert.False(smaller.Accepted); Assert.Equal("flower-rack-sell-attempt-id-not-increasing", smaller.Reason); Assert.True(first.State.Equals(smaller.State));
        Assert.True(FlowerRackSellAttemptRules.Reserve(first.State, 6, "2026-12-28", "sell-batch-2", 3, 1001).Accepted);
    }

    private static FlowerRackSellAttemptEntry E(long id, string day, string key, FlowerRackSellAttemptPhase phase, int rejection = -1) =>
        new(id, day, key, 1, 1000, phase, rejection);

    private static FlowerRackSellAttemptLedger ValidLedger(params FlowerRackSellAttemptEntry[] entries) => Ledger(entries);

    [Fact]
    public void max_archived_attempts_per_month_is_500() =>
        Assert.Equal(500, FlowerRackSellAttemptRules.MaxArchivedAttemptsPerMonth);

    [Theory]
    [InlineData("2026-2-3")]
    [InlineData("2026-02-30")]
    [InlineData(" ")]
    [InlineData(" 2026-12-28")]
    [InlineData("2026-12-28 ")]
    [InlineData("2026/12/28")]
    [InlineData("2026-12-28x")]
    [InlineData("2026-13-01")]
    [InlineData("2026-12-32")]
    public void day_key_must_be_strict_canonical_yyyy_mm_dd(string dayKey) => Assert.False(FlowerRackSellAttemptRules.IsValidDayKey(dayKey));

    [Fact]
    public void day_key_valid_examples() =>
        Assert.True(FlowerRackSellAttemptRules.IsValidDayKey("2026-12-28"));

    [Theory]
    [InlineData("2026-12", true)]
    [InlineData("2026-13", false)]
    [InlineData("2026-1", false)]
    [InlineData("2026-12 ", false)]
    [InlineData(" 2026-12", false)]
    [InlineData("2026/12", false)]
    [InlineData("", false)]
    public void month_key_must_be_strict_yyyy_mm(string monthKey, bool expected) =>
        Assert.Equal(expected, FlowerRackSellAttemptRules.IsValidMonthKey(monthKey));

    [Fact]
    public void reserve_rejects_non_canonical_day_key() =>
        Assert.False(FlowerRackSellAttemptRules.Reserve(FlowerRackSellAttemptLedger.Empty, 1, "2026-2-3", "sell-batch-1", 1, 1000).Accepted);

    [Fact]
    public void try_partition_archives_only_prior_day_terminal_entries()
    {
        var state = Ledger(
            E(1, "2026-12-28", "prior-confirmed", FlowerRackSellAttemptPhase.Confirmed),
            E(2, "2026-12-28", "prior-rejected", FlowerRackSellAttemptPhase.Rejected, (int)FlowerRackSellRejectionCategory.NoMatureItem),
            E(3, "2026-12-29", "same-confirmed", FlowerRackSellAttemptPhase.Confirmed),
            E(4, "2026-12-29", "same-rejected", FlowerRackSellAttemptPhase.Rejected, (int)FlowerRackSellRejectionCategory.NoMatureItem),
            E(5, "2026-12-30", "future-confirmed", FlowerRackSellAttemptPhase.Confirmed),
            E(6, "2026-12-28", "prior-reserved", FlowerRackSellAttemptPhase.Reserved),
            E(7, "2026-12-28", "prior-pending", FlowerRackSellAttemptPhase.Pending),
            E(8, "2026-12-28", "prior-locked", FlowerRackSellAttemptPhase.LockedUnknown));
        Assert.True(FlowerRackSellAttemptRules.TryPartition(state, "2026-12-29", out var kept, out var archivable));
        Assert.NotNull(kept); Assert.NotNull(archivable);
        Assert.Equal(new long[] { 1, 2 }, archivable!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 3, 4, 5, 6, 7, 8 }, kept!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Theory]
    [InlineData("2026-2-3")]
    [InlineData("2026-02-30")]
    [InlineData(" ")]
    [InlineData(" 2026-12-29")]
    [InlineData("2026-12-29 ")]
    [InlineData("2026/12/29")]
    public void try_partition_rejects_non_canonical_current_day_key(string currentDayKey)
    {
        var state = Ledger(E(1, "2026-12-28", "prior-confirmed", FlowerRackSellAttemptPhase.Confirmed));
        Assert.False(FlowerRackSellAttemptRules.TryPartition(state, currentDayKey, out _, out _));
    }

    [Fact]
    public void try_partition_rejects_null_and_invalid_ledger()
    {
        Assert.False(FlowerRackSellAttemptRules.TryPartition(null, "2026-12-29", out _, out _));
        var duplicateIds = Ledger(
            E(1, "2026-12-28", "a", FlowerRackSellAttemptPhase.Confirmed),
            E(1, "2026-12-28", "b", FlowerRackSellAttemptPhase.Confirmed));
        Assert.False(FlowerRackSellAttemptRules.TryPartition(duplicateIds, "2026-12-29", out _, out _));
        var dirtyPhase = Ledger(E(1, "2026-12-28", "a", FlowerRackSellAttemptPhase.Reserved, 3));
        Assert.False(FlowerRackSellAttemptRules.TryPartition(dirtyPhase, "2026-12-29", out _, out _));
    }

    [Fact]
    public void try_merge_archive_merges_sorted_and_is_idempotent_for_identical_duplicate()
    {
        var existing = Ledger(E(2, "2026-11-02", "b", FlowerRackSellAttemptPhase.Confirmed));
        var incoming = new[] {
            E(1, "2026-11-01", "a", FlowerRackSellAttemptPhase.Confirmed),
            E(3, "2026-11-03", "c", FlowerRackSellAttemptPhase.Rejected, (int)FlowerRackSellRejectionCategory.NoMatureItem),
        };
        Assert.True(FlowerRackSellAttemptRules.TryMergeArchive(existing, incoming, FlowerRackSellAttemptRules.MaxArchivedAttemptsPerMonth, out var merged));
        Assert.Equal(new long[] { 1, 2, 3 }, merged!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.True(FlowerRackSellAttemptRules.TryMergeArchive(merged, incoming, FlowerRackSellAttemptRules.MaxArchivedAttemptsPerMonth, out var again));
        Assert.True(merged.Equals(again));
        Assert.True(FlowerRackSellAttemptRules.TryMergeArchive(merged, Array.Empty<FlowerRackSellAttemptEntry>(), FlowerRackSellAttemptRules.MaxArchivedAttemptsPerMonth, out var empty));
        Assert.True(merged.Equals(empty));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public void try_merge_archive_rejects_non_terminal_incoming(int phase)
    {
        var incoming = new[] { E(1, "2026-11-01", "a", (FlowerRackSellAttemptPhase)phase) };
        Assert.False(FlowerRackSellAttemptRules.TryMergeArchive(FlowerRackSellAttemptLedger.Empty, incoming, FlowerRackSellAttemptRules.MaxArchivedAttemptsPerMonth, out _));
    }

    [Fact]
    public void try_merge_archive_rejects_dirty_existing_archive_entry()
    {
        var existing = Ledger(E(1, "2026-11-01", "a", FlowerRackSellAttemptPhase.Pending));
        Assert.False(FlowerRackSellAttemptRules.TryMergeArchive(existing, Array.Empty<FlowerRackSellAttemptEntry>(), FlowerRackSellAttemptRules.MaxArchivedAttemptsPerMonth, out _));
    }

    [Fact]
    public void try_merge_archive_rejects_invalid_rejection_fields()
    {
        Assert.False(FlowerRackSellAttemptRules.TryMergeArchive(FlowerRackSellAttemptLedger.Empty,
            new[] { E(1, "2026-11-01", "a", FlowerRackSellAttemptPhase.Rejected, -1) }, FlowerRackSellAttemptRules.MaxArchivedAttemptsPerMonth, out _));
        Assert.False(FlowerRackSellAttemptRules.TryMergeArchive(FlowerRackSellAttemptLedger.Empty,
            new[] { E(1, "2026-11-01", "a", FlowerRackSellAttemptPhase.Rejected, 99) }, FlowerRackSellAttemptRules.MaxArchivedAttemptsPerMonth, out _));
        Assert.False(FlowerRackSellAttemptRules.TryMergeArchive(FlowerRackSellAttemptLedger.Empty,
            new[] { E(1, "2026-11-01", "a", FlowerRackSellAttemptPhase.Confirmed, (int)FlowerRackSellRejectionCategory.NoMatureItem) }, FlowerRackSellAttemptRules.MaxArchivedAttemptsPerMonth, out _));
    }

    [Fact]
    public void try_merge_archive_rejects_attempt_id_conflict_with_different_content()
    {
        var existing = Ledger(E(1, "2026-11-01", "a", FlowerRackSellAttemptPhase.Confirmed));
        Assert.False(FlowerRackSellAttemptRules.TryMergeArchive(existing,
            new[] { E(1, "2026-11-02", "b", FlowerRackSellAttemptPhase.Confirmed) }, FlowerRackSellAttemptRules.MaxArchivedAttemptsPerMonth, out _));
    }

    [Fact]
    public void try_merge_archive_rejects_business_key_conflict()
    {
        var existing = Ledger(E(1, "2026-11-01", "a", FlowerRackSellAttemptPhase.Confirmed));
        Assert.False(FlowerRackSellAttemptRules.TryMergeArchive(existing,
            new[] { E(2, "2026-11-01", "a", FlowerRackSellAttemptPhase.Confirmed) }, FlowerRackSellAttemptRules.MaxArchivedAttemptsPerMonth, out _));
    }

    [Fact]
    public void try_merge_archive_enforces_monthly_capacity_499_500_501()
    {
        FlowerRackSellAttemptLedger MakeArchive(int count) => Ledger(
            Enumerable.Range(1, count).Select(i => E(i, "2026-11-01", "k" + i, FlowerRackSellAttemptPhase.Confirmed)).ToArray());
        var at499 = MakeArchive(499);
        Assert.True(FlowerRackSellAttemptRules.TryMergeArchive(at499, new[] { E(500, "2026-11-01", "k500", FlowerRackSellAttemptPhase.Confirmed) }, FlowerRackSellAttemptRules.MaxArchivedAttemptsPerMonth, out var at500));
        Assert.Equal(500, at500!.Entries.Length);
        Assert.False(FlowerRackSellAttemptRules.TryMergeArchive(at500, new[] { E(501, "2026-11-01", "k501", FlowerRackSellAttemptPhase.Confirmed) }, FlowerRackSellAttemptRules.MaxArchivedAttemptsPerMonth, out _));
        Assert.False(FlowerRackSellAttemptRules.TryMergeArchive(MakeArchive(500), new[] { E(501, "2026-11-01", "k501", FlowerRackSellAttemptPhase.Confirmed) }, FlowerRackSellAttemptRules.MaxArchivedAttemptsPerMonth, out _));
    }

    [Fact]
    public void try_merge_archive_rejects_invalid_inputs_and_duplicates()
    {
        Assert.False(FlowerRackSellAttemptRules.TryMergeArchive(null, Array.Empty<FlowerRackSellAttemptEntry>(), 500, out _));
        Assert.False(FlowerRackSellAttemptRules.TryMergeArchive(FlowerRackSellAttemptLedger.Empty, null!, 500, out _));
        Assert.False(FlowerRackSellAttemptRules.TryMergeArchive(FlowerRackSellAttemptLedger.Empty, Array.Empty<FlowerRackSellAttemptEntry>(), 0, out _));
        var duplicateIncoming = new[] {
            E(1, "2026-11-01", "a", FlowerRackSellAttemptPhase.Confirmed),
            E(1, "2026-11-01", "b", FlowerRackSellAttemptPhase.Confirmed),
        };
        Assert.False(FlowerRackSellAttemptRules.TryMergeArchive(FlowerRackSellAttemptLedger.Empty, duplicateIncoming, 500, out _));
        Assert.False(FlowerRackSellAttemptRules.TryMergeArchive(FlowerRackSellAttemptLedger.Empty,
            new[] { E(1, "2026-2-3", "a", FlowerRackSellAttemptPhase.Confirmed) }, 500, out _));
    }
}
