using System.Collections.Immutable;
using MyGardenWorld.Rules.GardenLand;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class GardenLandActionAttemptRulesTests
{
    private static GardenLandActionAttemptLedger Ledger(params GardenLandActionAttemptEntry[] entries) => new(entries.ToImmutableArray());

    [Fact]
    public void reserve_then_full_lifecycle_confirms()
    {
        var reserved = GardenLandActionAttemptRules.Reserve(GardenLandActionAttemptLedger.Empty, 1, "2026-12-28", GardenLandActionKind.Plant, 5, 42, 1000);
        Assert.True(reserved.Accepted);
        var pending = GardenLandActionAttemptRules.MarkPending(reserved.State, 1);
        Assert.True(pending.Accepted);
        var confirmed = GardenLandActionAttemptRules.MarkConfirmed(pending.State, 1);
        Assert.True(confirmed.Accepted);
        Assert.Equal(GardenLandActionAttemptPhase.Confirmed, confirmed.State.Entries[0].Phase);
    }

    [Fact]
    public void flower_id_rules_per_action_and_duplicate_land_action_day()
    {
        Assert.Equal("garden-land-action-attempt-input-invalid", GardenLandActionAttemptRules.Reserve(GardenLandActionAttemptLedger.Empty, 1, "2026-12-28", GardenLandActionKind.Water, 5, 42, 1000).Reason);
        Assert.Equal("garden-land-action-attempt-input-invalid", GardenLandActionAttemptRules.Reserve(GardenLandActionAttemptLedger.Empty, 1, "2026-12-28", GardenLandActionKind.Plant, 5, 0, 1000).Reason);
        var first = GardenLandActionAttemptRules.Reserve(GardenLandActionAttemptLedger.Empty, 1, "2026-12-28", GardenLandActionKind.Water, 5, 0, 1000);
        Assert.Equal("garden-land-action-attempt-land-action-day-already-attempted", GardenLandActionAttemptRules.Reserve(first.State, 2, "2026-12-28", GardenLandActionKind.Water, 5, 0, 1001).Reason);
        Assert.True(GardenLandActionAttemptRules.Reserve(first.State, 2, "2026-12-28", GardenLandActionKind.SpeedUpFree, 5, 0, 1001).Accepted);
        Assert.True(GardenLandActionAttemptRules.Reserve(first.State, 3, "2026-12-29", GardenLandActionKind.Water, 5, 0, 1001).Accepted);
    }

    [Fact]
    public void transitions_require_phase_order_and_rejection_categories()
    {
        var reserved = GardenLandActionAttemptRules.Reserve(GardenLandActionAttemptLedger.Empty, 1, "2026-12-28", GardenLandActionKind.SpeedUpFree, 3, 0, 1000);
        Assert.Equal("garden-land-action-attempt-not-pending", GardenLandActionAttemptRules.MarkConfirmed(reserved.State, 1).Reason);
        var pending = GardenLandActionAttemptRules.MarkPending(reserved.State, 1);
        var rejected = GardenLandActionAttemptRules.MarkRejected(pending.State, 1, GardenLandActionRejectionCategory.ThresholdNotMet);
        Assert.True(rejected.Accepted);
        Assert.Equal((int)GardenLandActionRejectionCategory.ThresholdNotMet, rejected.State.Entries[0].Rejection);
        Assert.False(GardenLandActionAttemptRules.IsValid(Ledger(new GardenLandActionAttemptEntry(1, "2026-12-28", GardenLandActionKind.Water, 5, 0, 1000, GardenLandActionAttemptPhase.Reserved, 0))));
        Assert.False(GardenLandActionAttemptRules.IsValid(Ledger(new GardenLandActionAttemptEntry(1, "2026-12-28", (GardenLandActionKind)9, 5, 0, 1000, GardenLandActionAttemptPhase.Reserved, -1))));
    }

    [Fact]
    public void attempted_land_ids_for_day_are_sorted_distinct()
    {
        var first = GardenLandActionAttemptRules.Reserve(GardenLandActionAttemptLedger.Empty, 1, "2026-12-28", GardenLandActionKind.Water, 7, 0, 1000);
        var second = GardenLandActionAttemptRules.Reserve(first.State, 2, "2026-12-28", GardenLandActionKind.Water, 3, 0, 1000);
        var attempted = GardenLandActionAttemptRules.AttemptedLandIdsForDay(second.State, "2026-12-28", GardenLandActionKind.Water);
        Assert.Equal(2, attempted.Count); Assert.Equal(3L, attempted[0]); Assert.Equal(7L, attempted[1]);
        Assert.Empty(GardenLandActionAttemptRules.AttemptedLandIdsForDay(second.State, "2026-12-28", GardenLandActionKind.Plant));
    }

    [Fact]
    public void reserve_rejects_smaller_unique_id_but_accepts_next_increasing()
    {
        var first = GardenLandActionAttemptRules.Reserve(GardenLandActionAttemptLedger.Empty, 5, "2026-12-28", GardenLandActionKind.Plant, 5, 42, 1000);
        Assert.True(first.Accepted);
        var smaller = GardenLandActionAttemptRules.Reserve(first.State, 2, "2026-12-28", GardenLandActionKind.Plant, 6, 42, 1001);
        Assert.False(smaller.Accepted); Assert.Equal("garden-land-action-attempt-id-not-increasing", smaller.Reason); Assert.True(first.State.Equals(smaller.State));
        Assert.True(GardenLandActionAttemptRules.Reserve(first.State, 6, "2026-12-28", GardenLandActionKind.Plant, 6, 42, 1001).Accepted);
    }

    private static GardenLandActionAttemptEntry Entry(long id, string dayKey, GardenLandActionKind action, long landId, long flowerId, GardenLandActionAttemptPhase phase, int rejection = GardenLandActionAttemptRules.NoRejection)
        => new(id, dayKey, action, landId, flowerId, 1000 + id, phase, rejection);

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
        Assert.False(GardenLandActionAttemptRules.IsValidDayKey(dayKey));
        Assert.False(GardenLandActionAttemptRules.IsValid(Ledger(Entry(1, dayKey, GardenLandActionKind.Water, 1, 0, GardenLandActionAttemptPhase.Confirmed))));
        Assert.False(GardenLandActionAttemptRules.TryPartition(Ledger(Entry(1, "2026-12-27", GardenLandActionKind.Water, 1, 0, GardenLandActionAttemptPhase.Confirmed)), dayKey, out _, out _));
        Assert.False(GardenLandActionAttemptRules.Reserve(GardenLandActionAttemptLedger.Empty, 1, dayKey, GardenLandActionKind.Water, 1, 0, 1000).Accepted);
        Assert.Empty(GardenLandActionAttemptRules.AttemptedLandIdsForDay(GardenLandActionAttemptLedger.Empty, dayKey, GardenLandActionKind.Water));
    }

    [Fact] public void is_valid_day_key_accepts_leap_day() => Assert.True(GardenLandActionAttemptRules.IsValidDayKey("2024-02-29"));
    [Theory] [InlineData("2026-12")] [InlineData("2024-02")] public void is_valid_month_key_accepts_canonical(string monthKey) => Assert.True(GardenLandActionAttemptRules.IsValidMonthKey(monthKey));
    [Theory] [InlineData("2026-13")] [InlineData("2026-1")] [InlineData("2026/12")] [InlineData(" 2026-12")] [InlineData("2026-12 ")] [InlineData(" ")] [InlineData("")]
    public void is_valid_month_key_rejects_non_canonical(string monthKey) => Assert.False(GardenLandActionAttemptRules.IsValidMonthKey(monthKey));

    [Fact]
    public void try_partition_archives_only_prior_day_terminal_entries()
    {
        var ledger = Ledger(
            Entry(1, "2026-12-27", GardenLandActionKind.Water, 1, 0, GardenLandActionAttemptPhase.Confirmed),
            Entry(2, "2026-12-27", GardenLandActionKind.Plant, 2, 42, GardenLandActionAttemptPhase.Rejected, (int)GardenLandActionRejectionCategory.SeedUnavailable),
            Entry(3, "2026-12-27", GardenLandActionKind.Water, 3, 0, GardenLandActionAttemptPhase.Reserved),
            Entry(4, "2026-12-27", GardenLandActionKind.SpeedUpFree, 4, 0, GardenLandActionAttemptPhase.Pending),
            Entry(5, "2026-12-27", GardenLandActionKind.Water, 5, 0, GardenLandActionAttemptPhase.LockedUnknown),
            Entry(6, "2026-12-28", GardenLandActionKind.Water, 6, 0, GardenLandActionAttemptPhase.Confirmed),
            Entry(7, "2026-12-29", GardenLandActionKind.Water, 7, 0, GardenLandActionAttemptPhase.Rejected, (int)GardenLandActionRejectionCategory.ServerRejected));
        Assert.True(GardenLandActionAttemptRules.TryPartition(ledger, "2026-12-28", out var kept, out var archivable));
        Assert.Equal(new long[] { 1, 2 }, archivable!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 3, 4, 5, 6, 7 }, kept!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void try_partition_requires_at_least_one_calendar_day_before_current_day()
    {
        var ledger = Ledger(Entry(1, "2026-12-27", GardenLandActionKind.Water, 1, 0, GardenLandActionAttemptPhase.Confirmed));
        Assert.True(GardenLandActionAttemptRules.TryPartition(ledger, "2026-12-28", out _, out var archivable));
        Assert.Single(archivable!.Entries);
        Assert.True(GardenLandActionAttemptRules.TryPartition(ledger, "2026-12-27", out _, out var sameDay));
        Assert.Empty(sameDay!.Entries);
        Assert.False(GardenLandActionAttemptRules.TryPartition(Ledger(Entry(1, "2026-2-3", GardenLandActionKind.Water, 1, 0, GardenLandActionAttemptPhase.Confirmed)), "2026-12-28", out _, out _));
        Assert.False(GardenLandActionAttemptRules.TryPartition(null, "2026-12-28", out _, out _));
        Assert.False(GardenLandActionAttemptRules.TryPartition(ledger, null, out _, out _));
    }

    [Fact]
    public void try_merge_archive_accepts_terminal_entries_and_sorts_by_attempt_id()
    {
        var existing = Ledger(Entry(2, "2026-12-26", GardenLandActionKind.Water, 2, 0, GardenLandActionAttemptPhase.Rejected, (int)GardenLandActionRejectionCategory.ServerRejected));
        var incoming = new[] { Entry(3, "2026-12-27", GardenLandActionKind.Plant, 3, 42, GardenLandActionAttemptPhase.Confirmed), Entry(1, "2026-12-25", GardenLandActionKind.Water, 1, 0, GardenLandActionAttemptPhase.Confirmed) };
        Assert.True(GardenLandActionAttemptRules.TryMergeArchive(existing, incoming, out var merged));
        Assert.Equal(new long[] { 1, 2, 3 }, merged!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void try_merge_archive_skips_identical_entry_already_in_archive()
    {
        var entry = Entry(1, "2026-12-27", GardenLandActionKind.Water, 1, 0, GardenLandActionAttemptPhase.Confirmed);
        Assert.True(GardenLandActionAttemptRules.TryMergeArchive(Ledger(entry), new[] { entry }, out var merged));
        Assert.Equal(new long[] { 1 }, merged!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Theory]
    [InlineData(GardenLandActionAttemptPhase.Reserved)]
    [InlineData(GardenLandActionAttemptPhase.Pending)]
    [InlineData(GardenLandActionAttemptPhase.LockedUnknown)]
    public void try_merge_archive_rejects_non_terminal_incoming(GardenLandActionAttemptPhase phase)
        => Assert.False(GardenLandActionAttemptRules.TryMergeArchive(GardenLandActionAttemptLedger.Empty, new[] { Entry(1, "2026-12-27", GardenLandActionKind.Water, 1, 0, phase) }, out _));

    [Fact]
    public void try_merge_archive_rejects_dirty_rejection_and_non_terminal_existing()
    {
        Assert.False(GardenLandActionAttemptRules.TryMergeArchive(GardenLandActionAttemptLedger.Empty, new[] { Entry(1, "2026-12-27", GardenLandActionKind.Water, 1, 0, GardenLandActionAttemptPhase.Rejected, 99) }, out _));
        Assert.False(GardenLandActionAttemptRules.TryMergeArchive(GardenLandActionAttemptLedger.Empty, new[] { Entry(1, "2026-12-27", GardenLandActionKind.Water, 1, 0, GardenLandActionAttemptPhase.Confirmed, 0) }, out _));
        Assert.False(GardenLandActionAttemptRules.TryMergeArchive(Ledger(Entry(1, "2026-12-27", GardenLandActionKind.Water, 1, 0, GardenLandActionAttemptPhase.Reserved)), new[] { Entry(2, "2026-12-28", GardenLandActionKind.Water, 2, 0, GardenLandActionAttemptPhase.Confirmed) }, out _));
        Assert.True(GardenLandActionAttemptRules.TryMergeArchive(GardenLandActionAttemptLedger.Empty, new[] { Entry(1, "2026-12-27", GardenLandActionKind.Water, 1, 0, GardenLandActionAttemptPhase.Confirmed) }, out _));
    }

    [Fact]
    public void try_merge_archive_rejects_conflicting_attempt_id_and_business_key()
    {
        var existing = Ledger(Entry(1, "2026-12-27", GardenLandActionKind.Water, 1, 0, GardenLandActionAttemptPhase.Confirmed));
        Assert.False(GardenLandActionAttemptRules.TryMergeArchive(existing, new[] { Entry(1, "2026-12-28", GardenLandActionKind.Water, 2, 0, GardenLandActionAttemptPhase.Confirmed) }, out _));
        Assert.False(GardenLandActionAttemptRules.TryMergeArchive(existing, new[] { Entry(2, "2026-12-27", GardenLandActionKind.Water, 1, 0, GardenLandActionAttemptPhase.Confirmed) }, out _));
        Assert.False(GardenLandActionAttemptRules.TryMergeArchive(existing, new[] { Entry(2, "2026-12-27", GardenLandActionKind.Water, 1, 0, GardenLandActionAttemptPhase.Rejected, (int)GardenLandActionRejectionCategory.ServerRejected) }, out _));
        Assert.False(GardenLandActionAttemptRules.TryMergeArchive(existing, null, out _));
        Assert.False(GardenLandActionAttemptRules.TryMergeArchive(null, new[] { Entry(1, "2026-12-27", GardenLandActionKind.Water, 1, 0, GardenLandActionAttemptPhase.Confirmed) }, out _));
    }

    [Fact]
    public void try_merge_archive_rejects_flower_id_rule_violations()
    {
        Assert.False(GardenLandActionAttemptRules.TryMergeArchive(GardenLandActionAttemptLedger.Empty, new[] { Entry(1, "2026-12-27", GardenLandActionKind.Plant, 1, 0, GardenLandActionAttemptPhase.Confirmed) }, out _));
        Assert.False(GardenLandActionAttemptRules.TryMergeArchive(GardenLandActionAttemptLedger.Empty, new[] { Entry(1, "2026-12-27", GardenLandActionKind.Water, 1, 42, GardenLandActionAttemptPhase.Confirmed) }, out _));
        Assert.True(GardenLandActionAttemptRules.TryMergeArchive(GardenLandActionAttemptLedger.Empty, new[] { Entry(1, "2026-12-27", GardenLandActionKind.Plant, 1, 42, GardenLandActionAttemptPhase.Confirmed) }, out _));
    }

    [Fact]
    public void try_merge_archive_enforces_max_entries()
    {
        var existing = Ledger(Entry(1, "2026-12-27", GardenLandActionKind.Water, 1, 0, GardenLandActionAttemptPhase.Confirmed));
        var incoming = new[] { Entry(2, "2026-12-27", GardenLandActionKind.Water, 2, 0, GardenLandActionAttemptPhase.Confirmed) };
        Assert.False(GardenLandActionAttemptRules.TryMergeArchive(existing, incoming, 1, out _));
        Assert.True(GardenLandActionAttemptRules.TryMergeArchive(existing, incoming, 2, out var merged));
        Assert.Equal(2, merged!.Entries.Length);
    }

    [Fact]
    public void try_merge_archive_enforces_month_capacity_boundary()
    {
        var builder = ImmutableArray.CreateBuilder<GardenLandActionAttemptEntry>();
        for (var i = 1; i <= GardenLandActionAttemptRules.MaxArchivedAttemptsPerMonth; i++)
            builder.Add(Entry(i, "2026-12-27", GardenLandActionKind.Water, i, 0, GardenLandActionAttemptPhase.Confirmed));
        var full = new GardenLandActionAttemptLedger(builder.ToImmutable());
        Assert.True(GardenLandActionAttemptRules.TryMergeArchive(full, Array.Empty<GardenLandActionAttemptEntry>(), out _));
        Assert.False(GardenLandActionAttemptRules.TryMergeArchive(full, new[] { Entry(GardenLandActionAttemptRules.MaxArchivedAttemptsPerMonth + 1L, "2026-12-27", GardenLandActionKind.Water, GardenLandActionAttemptRules.MaxArchivedAttemptsPerMonth + 1L, 0, GardenLandActionAttemptPhase.Confirmed) }, out _));
    }

    [Fact]
    public void is_valid_with_max_entries_allows_archived_capacity_above_live_cap()
    {
        var builder = ImmutableArray.CreateBuilder<GardenLandActionAttemptEntry>();
        for (var i = 1; i <= GardenLandActionAttemptRules.MaxKeptAttempts + 1; i++)
            builder.Add(Entry(i, "2026-12-27", GardenLandActionKind.Water, i, 0, GardenLandActionAttemptPhase.Confirmed));
        var ledger = new GardenLandActionAttemptLedger(builder.ToImmutable());
        Assert.False(GardenLandActionAttemptRules.IsValid(ledger));
        Assert.True(GardenLandActionAttemptRules.IsValid(ledger, GardenLandActionAttemptRules.MaxKeptAttempts + 1));
        Assert.False(GardenLandActionAttemptRules.IsValid(ledger, GardenLandActionAttemptRules.MaxKeptAttempts));
    }
}
