using System.Collections.Immutable;
using MyGardenWorld.Rules.FlowerRack;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class FlowerRackMakeAttemptRulesTests
{
    private static FlowerRackMakeAttemptLedger Ledger(params FlowerRackMakeAttemptEntry[] entries) => new(entries.ToImmutableArray());

    [Fact]
    public void reserve_then_full_lifecycle_confirms()
    {
        var reserved = FlowerRackMakeAttemptRules.Reserve(FlowerRackMakeAttemptLedger.Empty, 1, "2026-12-28", 42, 1000);
        Assert.True(reserved.Accepted);
        var pending = FlowerRackMakeAttemptRules.MarkPending(reserved.State, 1);
        Assert.True(pending.Accepted);
        var confirmed = FlowerRackMakeAttemptRules.MarkConfirmed(pending.State, 1);
        Assert.True(confirmed.Accepted);
        Assert.Equal(FlowerRackMakeAttemptPhase.Confirmed, confirmed.State!.Entries[0].Phase);
    }

    [Fact]
    public void duplicate_art_day_rejected()
    {
        var first = FlowerRackMakeAttemptRules.Reserve(FlowerRackMakeAttemptLedger.Empty, 1, "2026-12-28", 42, 1000);
        Assert.Equal("flower-rack-make-attempt-art-day-already-attempted", FlowerRackMakeAttemptRules.Reserve(first.State, 2, "2026-12-28", 42, 1001).Reason);
        Assert.True(FlowerRackMakeAttemptRules.Reserve(first.State, 2, "2026-12-28", 43, 1001).Accepted);
        Assert.True(FlowerRackMakeAttemptRules.Reserve(first.State, 3, "2026-12-29", 42, 1001).Accepted);
    }

    [Fact]
    public void transitions_require_phase_order_and_rejection_categories()
    {
        var reserved = FlowerRackMakeAttemptRules.Reserve(FlowerRackMakeAttemptLedger.Empty, 1, "2026-12-28", 42, 1000);
        Assert.Equal("flower-rack-make-attempt-not-pending", FlowerRackMakeAttemptRules.MarkConfirmed(reserved.State, 1).Reason);
        var pending = FlowerRackMakeAttemptRules.MarkPending(reserved.State, 1);
        var rejected = FlowerRackMakeAttemptRules.MarkRejected(pending.State!, 1, FlowerRackMakeRejectionCategory.NoMaterial);
        Assert.True(rejected.Accepted);
        Assert.Equal((int)FlowerRackMakeRejectionCategory.NoMaterial, rejected.State!.Entries[0].Rejection);
        Assert.False(FlowerRackMakeAttemptRules.IsValid(Ledger(new FlowerRackMakeAttemptEntry(1, "2026-12-28", 42, 1000, FlowerRackMakeAttemptPhase.Reserved, 0))));
        Assert.False(FlowerRackMakeAttemptRules.IsValid(Ledger(new FlowerRackMakeAttemptEntry(1, "2026-12-28", 0, 1000, FlowerRackMakeAttemptPhase.Reserved, -1))));
    }

    [Fact]
    public void attempted_art_ids_for_day_are_sorted_distinct()
    {
        var first = FlowerRackMakeAttemptRules.Reserve(FlowerRackMakeAttemptLedger.Empty, 1, "2026-12-28", 43, 1000);
        var second = FlowerRackMakeAttemptRules.Reserve(first.State, 2, "2026-12-28", 41, 1000);
        var attempted = FlowerRackMakeAttemptRules.AttemptedArtIdsForDay(second.State, "2026-12-28");
        Assert.Equal(2, attempted.Count); Assert.Equal(41L, attempted[0]); Assert.Equal(43L, attempted[1]);
        Assert.Empty(FlowerRackMakeAttemptRules.AttemptedArtIdsForDay(second.State, "2026-12-29"));
    }

    [Fact]
    public void reserve_rejects_smaller_unique_id_but_accepts_next_increasing()
    {
        var first = FlowerRackMakeAttemptRules.Reserve(FlowerRackMakeAttemptLedger.Empty, 5, "2026-12-28", 42, 1000);
        Assert.True(first.Accepted);
        var smaller = FlowerRackMakeAttemptRules.Reserve(first.State, 2, "2026-12-28", 43, 1001);
        Assert.False(smaller.Accepted); Assert.Equal("flower-rack-make-attempt-id-not-increasing", smaller.Reason); Assert.True(first.State!.Equals(smaller.State!));
        Assert.True(FlowerRackMakeAttemptRules.Reserve(first.State, 6, "2026-12-28", 43, 1001).Accepted);
    }

    [Fact]
    public void is_valid_rejects_over_capacity_and_duplicate_day_art_key()
    {
        var builder = System.Collections.Immutable.ImmutableArray.CreateBuilder<FlowerRackMakeAttemptEntry>();
        for (var i = 1; i <= FlowerRackMakeAttemptRules.MaxKeptAttempts + 1; i++)
            builder.Add(new FlowerRackMakeAttemptEntry(i, DateOnly.FromDateTime(new DateTime(2026, 1, 1)).AddDays(i - 1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), i, 1000, FlowerRackMakeAttemptPhase.Confirmed, FlowerRackMakeAttemptRules.NoRejection));
        Assert.False(FlowerRackMakeAttemptRules.IsValid(new FlowerRackMakeAttemptLedger(builder.ToImmutable())));
        var duplicate = new FlowerRackMakeAttemptLedger(System.Collections.Immutable.ImmutableArray.Create(
            new FlowerRackMakeAttemptEntry(1, "2026-12-28", 42, 1000, FlowerRackMakeAttemptPhase.Confirmed, FlowerRackMakeAttemptRules.NoRejection),
            new FlowerRackMakeAttemptEntry(2, "2026-12-28", 42, 1001, FlowerRackMakeAttemptPhase.Confirmed, FlowerRackMakeAttemptRules.NoRejection)));
        Assert.False(FlowerRackMakeAttemptRules.IsValid(duplicate));
    }

    private static FlowerRackMakeAttemptEntry Entry(long id, string dayKey, long artId, FlowerRackMakeAttemptPhase phase, int rejection = FlowerRackMakeAttemptRules.NoRejection)
        => new(id, dayKey, artId, 1000 + id, phase, rejection);

    private static string Day(int offset) => DateOnly.FromDateTime(new DateTime(2026, 1, 1)).AddDays(offset).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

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
        Assert.False(FlowerRackMakeAttemptRules.IsValidDayKey(dayKey));
        Assert.False(FlowerRackMakeAttemptRules.IsValid(Ledger(Entry(1, dayKey, 1, FlowerRackMakeAttemptPhase.Confirmed))));
        Assert.False(FlowerRackMakeAttemptRules.TryPartition(Ledger(Entry(1, "2026-12-27", 1, FlowerRackMakeAttemptPhase.Confirmed)), dayKey, out _, out _));
        Assert.False(FlowerRackMakeAttemptRules.Reserve(FlowerRackMakeAttemptLedger.Empty, 1, dayKey, 1, 1000).Accepted);
    }

    [Fact] public void is_valid_day_key_accepts_leap_day() => Assert.True(FlowerRackMakeAttemptRules.IsValidDayKey("2024-02-29"));
    [Theory] [InlineData("2026-12")] [InlineData("2024-02")] public void is_valid_month_key_accepts_canonical(string monthKey) => Assert.True(FlowerRackMakeAttemptRules.IsValidMonthKey(monthKey));
    [Theory] [InlineData("2026-13")] [InlineData("2026-1")] [InlineData("2026/12")] [InlineData(" 2026-12")] [InlineData("2026-12 ")] [InlineData(" ")] [InlineData("")]
    public void is_valid_month_key_rejects_non_canonical(string monthKey) => Assert.False(FlowerRackMakeAttemptRules.IsValidMonthKey(monthKey));

    [Fact]
    public void try_partition_archives_only_prior_day_terminal_entries()
    {
        var ledger = Ledger(
            Entry(1, "2026-12-27", 1, FlowerRackMakeAttemptPhase.Confirmed),
            Entry(2, "2026-12-27", 2, FlowerRackMakeAttemptPhase.Rejected, (int)FlowerRackMakeRejectionCategory.NoMaterial),
            Entry(3, "2026-12-27", 3, FlowerRackMakeAttemptPhase.Reserved),
            Entry(4, "2026-12-27", 4, FlowerRackMakeAttemptPhase.Pending),
            Entry(5, "2026-12-27", 5, FlowerRackMakeAttemptPhase.LockedUnknown),
            Entry(6, "2026-12-28", 6, FlowerRackMakeAttemptPhase.Confirmed),
            Entry(7, "2026-12-29", 7, FlowerRackMakeAttemptPhase.Rejected, (int)FlowerRackMakeRejectionCategory.ServerRejected));
        Assert.True(FlowerRackMakeAttemptRules.TryPartition(ledger, "2026-12-28", out var kept, out var archivable));
        Assert.Equal(new long[] { 1, 2 }, archivable!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 3, 4, 5, 6, 7 }, kept!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void try_partition_requires_at_least_one_calendar_day_before_current_day()
    {
        var ledger = Ledger(Entry(1, "2026-12-27", 1, FlowerRackMakeAttemptPhase.Confirmed));
        Assert.True(FlowerRackMakeAttemptRules.TryPartition(ledger, "2026-12-28", out _, out var archivable));
        Assert.Single(archivable!.Entries);
        Assert.True(FlowerRackMakeAttemptRules.TryPartition(ledger, "2026-12-27", out _, out var sameDay));
        Assert.Empty(sameDay!.Entries);
        Assert.False(FlowerRackMakeAttemptRules.TryPartition(Ledger(Entry(1, "2026-2-3", 1, FlowerRackMakeAttemptPhase.Confirmed)), "2026-12-28", out _, out _));
        Assert.False(FlowerRackMakeAttemptRules.TryPartition(null, "2026-12-28", out _, out _));
        Assert.False(FlowerRackMakeAttemptRules.TryPartition(ledger, null, out _, out _));
    }

    [Fact]
    public void try_merge_archive_accepts_terminal_entries_and_sorts_by_attempt_id()
    {
        var existing = Ledger(Entry(2, "2026-12-26", 2, FlowerRackMakeAttemptPhase.Rejected, (int)FlowerRackMakeRejectionCategory.ServerRejected));
        var incoming = new[] { Entry(3, "2026-12-27", 3, FlowerRackMakeAttemptPhase.Confirmed), Entry(1, "2026-12-25", 1, FlowerRackMakeAttemptPhase.Confirmed) };
        Assert.True(FlowerRackMakeAttemptRules.TryMergeArchive(existing, incoming, out var merged));
        Assert.Equal(new long[] { 1, 2, 3 }, merged!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void try_merge_archive_skips_identical_entry_already_in_archive()
    {
        var entry = Entry(1, "2026-12-27", 1, FlowerRackMakeAttemptPhase.Confirmed);
        Assert.True(FlowerRackMakeAttemptRules.TryMergeArchive(Ledger(entry), new[] { entry }, out var merged));
        Assert.Equal(new long[] { 1 }, merged!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Theory]
    [InlineData(FlowerRackMakeAttemptPhase.Reserved)]
    [InlineData(FlowerRackMakeAttemptPhase.Pending)]
    [InlineData(FlowerRackMakeAttemptPhase.LockedUnknown)]
    public void try_merge_archive_rejects_non_terminal_incoming(FlowerRackMakeAttemptPhase phase)
        => Assert.False(FlowerRackMakeAttemptRules.TryMergeArchive(FlowerRackMakeAttemptLedger.Empty, new[] { Entry(1, "2026-12-27", 1, phase) }, out _));

    [Fact]
    public void try_merge_archive_rejects_dirty_rejection_and_non_terminal_existing()
    {
        Assert.False(FlowerRackMakeAttemptRules.TryMergeArchive(FlowerRackMakeAttemptLedger.Empty, new[] { Entry(1, "2026-12-27", 1, FlowerRackMakeAttemptPhase.Rejected, 99) }, out _));
        Assert.False(FlowerRackMakeAttemptRules.TryMergeArchive(FlowerRackMakeAttemptLedger.Empty, new[] { Entry(1, "2026-12-27", 1, FlowerRackMakeAttemptPhase.Confirmed, 0) }, out _));
        Assert.False(FlowerRackMakeAttemptRules.TryMergeArchive(Ledger(Entry(1, "2026-12-27", 1, FlowerRackMakeAttemptPhase.Reserved)), new[] { Entry(2, "2026-12-28", 2, FlowerRackMakeAttemptPhase.Confirmed) }, out _));
        Assert.True(FlowerRackMakeAttemptRules.TryMergeArchive(FlowerRackMakeAttemptLedger.Empty, new[] { Entry(1, "2026-12-27", 1, FlowerRackMakeAttemptPhase.Confirmed) }, out _));
    }

    [Fact]
    public void try_merge_archive_rejects_conflicting_attempt_id_and_business_key()
    {
        var existing = Ledger(Entry(1, "2026-12-27", 1, FlowerRackMakeAttemptPhase.Confirmed));
        Assert.False(FlowerRackMakeAttemptRules.TryMergeArchive(existing, new[] { Entry(1, "2026-12-28", 2, FlowerRackMakeAttemptPhase.Confirmed) }, out _));
        Assert.False(FlowerRackMakeAttemptRules.TryMergeArchive(existing, new[] { Entry(2, "2026-12-27", 1, FlowerRackMakeAttemptPhase.Confirmed) }, out _));
        Assert.False(FlowerRackMakeAttemptRules.TryMergeArchive(existing, new[] { Entry(2, "2026-12-27", 1, FlowerRackMakeAttemptPhase.Rejected, (int)FlowerRackMakeRejectionCategory.NoMaterial) }, out _));
        Assert.False(FlowerRackMakeAttemptRules.TryMergeArchive(existing, null, out _));
        Assert.False(FlowerRackMakeAttemptRules.TryMergeArchive(null, new[] { Entry(1, "2026-12-27", 1, FlowerRackMakeAttemptPhase.Confirmed) }, out _));
    }

    [Fact]
    public void try_merge_archive_enforces_monthly_capacity_499_500_501()
    {
        var fill = Enumerable.Range(1, FlowerRackMakeAttemptRules.MaxArchivedAttemptsPerMonth - 1)
            .Select(i => Entry(i, Day(i - 1), i, FlowerRackMakeAttemptPhase.Confirmed)).ToArray();
        var archive = Ledger(fill);
        Assert.True(FlowerRackMakeAttemptRules.TryMergeArchive(archive, new[] { Entry(500, Day(499), 500, FlowerRackMakeAttemptPhase.Confirmed) }, out var merged));
        Assert.Equal(FlowerRackMakeAttemptRules.MaxArchivedAttemptsPerMonth, merged!.Entries.Length);
        Assert.False(FlowerRackMakeAttemptRules.TryMergeArchive(merged, new[] { Entry(501, Day(500), 501, FlowerRackMakeAttemptPhase.Confirmed) }, out _));
        var full = Ledger(Enumerable.Range(1, FlowerRackMakeAttemptRules.MaxArchivedAttemptsPerMonth).Select(i => Entry(i, Day(i - 1), i, FlowerRackMakeAttemptPhase.Confirmed)).ToArray());
        Assert.False(FlowerRackMakeAttemptRules.TryMergeArchive(full, new[] { Entry(501, Day(500), 501, FlowerRackMakeAttemptPhase.Confirmed) }, FlowerRackMakeAttemptRules.MaxArchivedAttemptsPerMonth, out _));
        Assert.True(FlowerRackMakeAttemptRules.TryMergeArchive(full, new[] { Entry(501, Day(500), 501, FlowerRackMakeAttemptPhase.Confirmed) }, FlowerRackMakeAttemptRules.MaxArchivedAttemptsPerMonth + 1, out _));
    }

    [Fact]
    public void max_archived_attempts_per_month_is_500() => Assert.Equal(500, FlowerRackMakeAttemptRules.MaxArchivedAttemptsPerMonth);
}
