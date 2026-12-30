using System.Collections.Immutable;
using System.Globalization;
using MyGardenWorld.Rules.GardenLand;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class GardenLandHarvestAttemptRulesTests
{
    private static GardenLandHarvestAttemptLedger Ledger(params GardenLandHarvestAttemptEntry[] entries) => new(entries.ToImmutableArray());

    [Fact]
    public void reserve_then_full_lifecycle_confirms()
    {
        var reserved = GardenLandHarvestAttemptRules.Reserve(GardenLandHarvestAttemptLedger.Empty, 1, "2026-12-28", 1001, 1000);
        Assert.True(reserved.Accepted);
        var pending = GardenLandHarvestAttemptRules.MarkPending(reserved.State, 1);
        Assert.True(pending.Accepted);
        var confirmed = GardenLandHarvestAttemptRules.MarkConfirmed(pending.State, 1);
        Assert.True(confirmed.Accepted);
        Assert.Equal(GardenLandHarvestAttemptPhase.Confirmed, confirmed.State.Entries[0].Phase);
    }

    [Fact]
    public void duplicate_land_day_and_duplicate_id_rejected()
    {
        var first = GardenLandHarvestAttemptRules.Reserve(GardenLandHarvestAttemptLedger.Empty, 1, "2026-12-28", 1001, 1000);
        Assert.Equal("garden-land-harvest-attempt-id-already-recorded", GardenLandHarvestAttemptRules.Reserve(first.State, 1, "2026-12-28", 1002, 1001).Reason);
        Assert.Equal("garden-land-harvest-attempt-land-day-already-attempted", GardenLandHarvestAttemptRules.Reserve(first.State, 2, "2026-12-28", 1001, 1001).Reason);
        Assert.True(GardenLandHarvestAttemptRules.Reserve(first.State, 2, "2026-12-29", 1001, 1001).Accepted);
    }

    [Fact]
    public void transitions_require_phase_order()
    {
        var reserved = GardenLandHarvestAttemptRules.Reserve(GardenLandHarvestAttemptLedger.Empty, 1, "2026-12-28", 1001, 1000);
        Assert.Equal("garden-land-harvest-attempt-not-pending", GardenLandHarvestAttemptRules.MarkConfirmed(reserved.State, 1).Reason);
        Assert.Equal("garden-land-harvest-attempt-not-pending", GardenLandHarvestAttemptRules.MarkRejected(reserved.State, 1, GardenLandHarvestRejectionCategory.ServerRejected).Reason);
        var pending = GardenLandHarvestAttemptRules.MarkPending(reserved.State, 1);
        Assert.Equal("garden-land-harvest-attempt-not-reserved", GardenLandHarvestAttemptRules.MarkPending(pending.State, 1).Reason);
    }

    [Fact]
    public void rejection_categories_and_invalid_states()
    {
        var reserved = GardenLandHarvestAttemptRules.Reserve(GardenLandHarvestAttemptLedger.Empty, 1, "2026-12-28", 1001, 1000);
        var pending = GardenLandHarvestAttemptRules.MarkPending(reserved.State, 1);
        var rejected = GardenLandHarvestAttemptRules.MarkRejected(pending.State, 1, GardenLandHarvestRejectionCategory.GuardBlocked);
        Assert.True(rejected.Accepted);
        Assert.Equal((int)GardenLandHarvestRejectionCategory.GuardBlocked, rejected.State.Entries[0].Rejection);
        Assert.False(GardenLandHarvestAttemptRules.IsValid(Ledger(new GardenLandHarvestAttemptEntry(1, "2026-12-28", 1001, 1000, GardenLandHarvestAttemptPhase.Reserved, 0))));
        Assert.False(GardenLandHarvestAttemptRules.IsValid(Ledger(new GardenLandHarvestAttemptEntry(1, "2026-12-28", 0, 1000, GardenLandHarvestAttemptPhase.Reserved, -1))));
        Assert.False(GardenLandHarvestAttemptRules.IsValid(Ledger(new GardenLandHarvestAttemptEntry(1, "2026-12-28", 1001, -1, GardenLandHarvestAttemptPhase.Reserved, -1))));
    }

    [Fact]
    public void attempted_and_locked_land_ids_for_day()
    {
        var first = GardenLandHarvestAttemptRules.Reserve(GardenLandHarvestAttemptLedger.Empty, 1, "2026-12-28", 1002, 1000);
        var second = GardenLandHarvestAttemptRules.Reserve(first.State, 2, "2026-12-28", 1001, 1001);
        var pending = GardenLandHarvestAttemptRules.MarkPending(second.State, 2);
        var locked = GardenLandHarvestAttemptRules.MarkLockedUnknown(pending.State, 2);
        Assert.Equal(new long[] { 1001, 1002 }, GardenLandHarvestAttemptRules.AttemptedLandIdsForDay(locked.State, "2026-12-28"));
        Assert.Equal(new long[] { 1001 }, GardenLandHarvestAttemptRules.LockedLandIdsForDay(locked.State, "2026-12-28"));
        Assert.Empty(GardenLandHarvestAttemptRules.AttemptedLandIdsForDay(locked.State, "2026-12-29"));
    }

    [Fact]
    public void reserve_rejects_smaller_unique_id_but_accepts_next_increasing()
    {
        var first = GardenLandHarvestAttemptRules.Reserve(GardenLandHarvestAttemptLedger.Empty, 5, "2026-12-28", 1001, 1000);
        Assert.True(first.Accepted);
        var smaller = GardenLandHarvestAttemptRules.Reserve(first.State, 2, "2026-12-28", 1002, 1001);
        Assert.False(smaller.Accepted); Assert.Equal("garden-land-harvest-attempt-id-not-increasing", smaller.Reason); Assert.True(first.State.Equals(smaller.State));
        Assert.True(GardenLandHarvestAttemptRules.Reserve(first.State, 6, "2026-12-28", 1002, 1001).Accepted);
    }

    private static GardenLandHarvestAttemptEntry Entry(long id, string dayKey, long landId, GardenLandHarvestAttemptPhase phase, int rejection = -1)
        => new(id, dayKey, landId, 1000 + id, phase, rejection);

    private static string Day(int offset) => DateOnly.FromDateTime(DateTime.Today.AddDays(-offset)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    [Theory]
    [InlineData("2026-2-3")]
    [InlineData("2026-02-30")]
    [InlineData(" ")]
    [InlineData(" 2026-12-28")]
    [InlineData("2026-12-28 ")]
    [InlineData("2026/12/28")]
    [InlineData("2026-02-29")]
    [InlineData("2026-13-01")]
    [InlineData("2026-12-28T00:00:00")]
    [InlineData("")]
    public void is_valid_day_key_rejects_non_canonical(string dayKey)
    {
        Assert.False(GardenLandHarvestAttemptRules.IsValidDayKey(dayKey));
        Assert.False(GardenLandHarvestAttemptRules.IsValid(Ledger(Entry(1, dayKey, 1001, GardenLandHarvestAttemptPhase.Confirmed))));
        Assert.False(GardenLandHarvestAttemptRules.TryPartition(Ledger(Entry(1, "2026-12-27", 1001, GardenLandHarvestAttemptPhase.Confirmed)), dayKey, out _, out _));
        Assert.False(GardenLandHarvestAttemptRules.Reserve(GardenLandHarvestAttemptLedger.Empty, 1, dayKey, 1001, 1000).Accepted);
    }

    [Fact] public void is_valid_day_key_accepts_leap_day() => Assert.True(GardenLandHarvestAttemptRules.IsValidDayKey("2024-02-29"));
    [Theory] [InlineData("2026-12")] [InlineData("2024-02")] public void is_valid_month_key_accepts_canonical(string monthKey) => Assert.True(GardenLandHarvestAttemptRules.IsValidMonthKey(monthKey));
    [Theory] [InlineData("2026-13")] [InlineData("2026-1")] [InlineData("2026/12")] [InlineData(" 2026-12")] [InlineData("2026-12 ")] [InlineData(" ")] [InlineData("")]
    public void is_valid_month_key_rejects_non_canonical(string monthKey) => Assert.False(GardenLandHarvestAttemptRules.IsValidMonthKey(monthKey));

    [Fact]
    public void try_partition_archives_only_prior_day_terminal_entries()
    {
        var ledger = Ledger(
            Entry(1, "2026-12-27", 1001, GardenLandHarvestAttemptPhase.Confirmed),
            Entry(2, "2026-12-27", 1002, GardenLandHarvestAttemptPhase.Rejected, (int)GardenLandHarvestRejectionCategory.GuardBlocked),
            Entry(3, "2026-12-27", 1003, GardenLandHarvestAttemptPhase.Reserved),
            Entry(4, "2026-12-27", 1004, GardenLandHarvestAttemptPhase.Pending),
            Entry(5, "2026-12-27", 1005, GardenLandHarvestAttemptPhase.LockedUnknown),
            Entry(6, "2026-12-28", 1006, GardenLandHarvestAttemptPhase.Confirmed),
            Entry(7, "2026-12-29", 1007, GardenLandHarvestAttemptPhase.Rejected, (int)GardenLandHarvestRejectionCategory.ServerRejected));
        Assert.True(GardenLandHarvestAttemptRules.TryPartition(ledger, "2026-12-28", out var kept, out var archivable));
        Assert.Equal(new long[] { 1, 2 }, archivable!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 3, 4, 5, 6, 7 }, kept!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void try_partition_requires_at_least_one_calendar_day_before_current_day()
    {
        var ledger = Ledger(Entry(1, "2026-12-27", 1001, GardenLandHarvestAttemptPhase.Confirmed));
        Assert.True(GardenLandHarvestAttemptRules.TryPartition(ledger, "2026-12-28", out _, out var archivable));
        Assert.Single(archivable!.Entries);
        Assert.True(GardenLandHarvestAttemptRules.TryPartition(ledger, "2026-12-27", out _, out var sameDay));
        Assert.Empty(sameDay!.Entries);
        Assert.False(GardenLandHarvestAttemptRules.TryPartition(Ledger(Entry(1, "2026-2-3", 1001, GardenLandHarvestAttemptPhase.Confirmed)), "2026-12-28", out _, out _));
        Assert.False(GardenLandHarvestAttemptRules.TryPartition(null, "2026-12-28", out _, out _));
        Assert.False(GardenLandHarvestAttemptRules.TryPartition(ledger, null, out _, out _));
    }

    [Fact]
    public void try_merge_archive_accepts_terminal_entries_and_sorts_by_attempt_id()
    {
        var existing = Ledger(Entry(2, "2026-12-26", 1002, GardenLandHarvestAttemptPhase.Rejected, (int)GardenLandHarvestRejectionCategory.ServerRejected));
        var incoming = new[] { Entry(3, "2026-12-27", 1003, GardenLandHarvestAttemptPhase.Confirmed), Entry(1, "2026-12-25", 1001, GardenLandHarvestAttemptPhase.Confirmed) };
        Assert.True(GardenLandHarvestAttemptRules.TryMergeArchive(existing, incoming, out var merged));
        Assert.Equal(new long[] { 1, 2, 3 }, merged!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void try_merge_archive_skips_identical_entry_already_in_archive()
    {
        var entry = Entry(1, "2026-12-27", 1001, GardenLandHarvestAttemptPhase.Confirmed);
        Assert.True(GardenLandHarvestAttemptRules.TryMergeArchive(Ledger(entry), new[] { entry }, out var merged));
        Assert.Equal(new long[] { 1 }, merged!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Theory]
    [InlineData(GardenLandHarvestAttemptPhase.Reserved)]
    [InlineData(GardenLandHarvestAttemptPhase.Pending)]
    [InlineData(GardenLandHarvestAttemptPhase.LockedUnknown)]
    public void try_merge_archive_rejects_non_terminal_incoming(GardenLandHarvestAttemptPhase phase)
        => Assert.False(GardenLandHarvestAttemptRules.TryMergeArchive(GardenLandHarvestAttemptLedger.Empty, new[] { Entry(1, "2026-12-27", 1001, phase) }, out _));

    [Fact]
    public void try_merge_archive_rejects_dirty_rejection_and_non_terminal_existing()
    {
        Assert.False(GardenLandHarvestAttemptRules.TryMergeArchive(GardenLandHarvestAttemptLedger.Empty, new[] { Entry(1, "2026-12-27", 1001, GardenLandHarvestAttemptPhase.Rejected, 99) }, out _));
        Assert.False(GardenLandHarvestAttemptRules.TryMergeArchive(GardenLandHarvestAttemptLedger.Empty, new[] { Entry(1, "2026-12-27", 1001, GardenLandHarvestAttemptPhase.Confirmed, 0) }, out _));
        Assert.False(GardenLandHarvestAttemptRules.TryMergeArchive(Ledger(Entry(1, "2026-12-27", 1001, GardenLandHarvestAttemptPhase.Reserved)), new[] { Entry(2, "2026-12-28", 1002, GardenLandHarvestAttemptPhase.Confirmed) }, out _));
        Assert.True(GardenLandHarvestAttemptRules.TryMergeArchive(GardenLandHarvestAttemptLedger.Empty, new[] { Entry(1, "2026-12-27", 1001, GardenLandHarvestAttemptPhase.Confirmed) }, out _));
    }

    [Fact]
    public void try_merge_archive_rejects_conflicting_attempt_id_and_business_key()
    {
        var existing = Ledger(Entry(1, "2026-12-27", 1001, GardenLandHarvestAttemptPhase.Confirmed));
        Assert.False(GardenLandHarvestAttemptRules.TryMergeArchive(existing, new[] { Entry(1, "2026-12-28", 1002, GardenLandHarvestAttemptPhase.Confirmed) }, out _));
        Assert.False(GardenLandHarvestAttemptRules.TryMergeArchive(existing, new[] { Entry(2, "2026-12-27", 1001, GardenLandHarvestAttemptPhase.Confirmed) }, out _));
        Assert.False(GardenLandHarvestAttemptRules.TryMergeArchive(existing, new[] { Entry(2, "2026-12-27", 1001, GardenLandHarvestAttemptPhase.Rejected, (int)GardenLandHarvestRejectionCategory.GuardBlocked) }, out _));
        Assert.False(GardenLandHarvestAttemptRules.TryMergeArchive(existing, null, out _));
        Assert.False(GardenLandHarvestAttemptRules.TryMergeArchive(null, new[] { Entry(1, "2026-12-27", 1001, GardenLandHarvestAttemptPhase.Confirmed) }, out _));
    }

    [Fact]
    public void try_merge_archive_enforces_monthly_capacity_499_500_501()
    {
        var fill = Enumerable.Range(1, GardenLandHarvestAttemptRules.MaxArchivedAttemptsPerMonth - 1)
            .Select(i => Entry(i, Day(i - 1), 1000 + i, GardenLandHarvestAttemptPhase.Confirmed)).ToArray();
        var archive = Ledger(fill);
        Assert.True(GardenLandHarvestAttemptRules.TryMergeArchive(archive, new[] { Entry(500, Day(499), 1500, GardenLandHarvestAttemptPhase.Confirmed) }, out var merged));
        Assert.Equal(GardenLandHarvestAttemptRules.MaxArchivedAttemptsPerMonth, merged!.Entries.Length);
        Assert.False(GardenLandHarvestAttemptRules.TryMergeArchive(merged, new[] { Entry(501, Day(500), 1501, GardenLandHarvestAttemptPhase.Confirmed) }, out _));
        var full = Ledger(Enumerable.Range(1, GardenLandHarvestAttemptRules.MaxArchivedAttemptsPerMonth).Select(i => Entry(i, Day(i - 1), 1000 + i, GardenLandHarvestAttemptPhase.Confirmed)).ToArray());
        Assert.False(GardenLandHarvestAttemptRules.TryMergeArchive(full, new[] { Entry(501, Day(500), 1501, GardenLandHarvestAttemptPhase.Confirmed) }, GardenLandHarvestAttemptRules.MaxArchivedAttemptsPerMonth, out _));
        Assert.True(GardenLandHarvestAttemptRules.TryMergeArchive(full, new[] { Entry(501, Day(500), 1501, GardenLandHarvestAttemptPhase.Confirmed) }, GardenLandHarvestAttemptRules.MaxArchivedAttemptsPerMonth + 1, out _));
    }
}
