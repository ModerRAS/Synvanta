using System.Collections.Immutable;
using MyGardenWorld.Rules.Pearl;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class PearlDailyFreeAttemptRulesTests
{
    [Fact]
    public void reserve_then_full_lifecycle_confirms()
    {
        var reserved = PearlDailyFreeAttemptRules.Reserve(PearlDailyFreeAttemptLedger.Empty, 1, "2026-12-28", 1000);
        Assert.True(reserved.Accepted);
        var pending = PearlDailyFreeAttemptRules.MarkPending(reserved.State, 1);
        Assert.True(pending.Accepted);
        var confirmed = PearlDailyFreeAttemptRules.MarkConfirmed(pending.State, 1);
        Assert.True(confirmed.Accepted);
        Assert.Equal(PearlDailyFreeAttemptPhase.Confirmed, confirmed.State!.Entries[0].Phase);
    }

    [Fact]
    public void duplicate_day_rejected_but_next_day_allowed()
    {
        var first = PearlDailyFreeAttemptRules.Reserve(PearlDailyFreeAttemptLedger.Empty, 1, "2026-12-28", 1000);
        Assert.Equal("pearl-daily-free-attempt-day-already-attempted", PearlDailyFreeAttemptRules.Reserve(first.State, 2, "2026-12-28", 1001).Reason);
        Assert.True(PearlDailyFreeAttemptRules.Reserve(first.State, 2, "2026-12-29", 1001).Accepted);
    }

    [Fact]
    public void phase_order_and_rejection_category_enforced()
    {
        var reserved = PearlDailyFreeAttemptRules.Reserve(PearlDailyFreeAttemptLedger.Empty, 1, "2026-12-28", 1000);
        Assert.Equal("pearl-daily-free-attempt-not-pending", PearlDailyFreeAttemptRules.MarkConfirmed(reserved.State, 1).Reason);
        var rejected = PearlDailyFreeAttemptRules.MarkRejected(PearlDailyFreeAttemptRules.MarkPending(reserved.State, 1).State, 1, PearlDailyFreeRejectionCategory.AlreadyReceived);
        Assert.True(rejected.Accepted);
        Assert.Equal((int)PearlDailyFreeRejectionCategory.AlreadyReceived, rejected.State!.Entries[0].Rejection);
    }

    [Fact]
    public void full_ledger_fails_closed()
    {
        var state = PearlDailyFreeAttemptLedger.Empty;
        var firstDay = new DateOnly(2026, 1, 1);
        for (var i = 1; i <= PearlDailyFreeAttemptRules.MaxKeptAttempts; i++)
        {
            var t = PearlDailyFreeAttemptRules.Reserve(state, i, firstDay.AddDays(i - 1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), 1000);
            Assert.True(t.Accepted); state = t.State!;
        }
        Assert.Equal("pearl-daily-free-attempt-ledger-full", PearlDailyFreeAttemptRules.Reserve(state, PearlDailyFreeAttemptRules.MaxKeptAttempts + 1, firstDay.AddDays(PearlDailyFreeAttemptRules.MaxKeptAttempts).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), 1000).Reason);
    }

    [Fact]
    public void reserve_rejects_smaller_unique_id_but_accepts_next_increasing()
    {
        var first = PearlDailyFreeAttemptRules.Reserve(PearlDailyFreeAttemptLedger.Empty, 5, "2026-12-28", 1000);
        Assert.True(first.Accepted);
        var smaller = PearlDailyFreeAttemptRules.Reserve(first.State, 2, "2026-12-29", 1001);
        Assert.False(smaller.Accepted); Assert.Equal("pearl-daily-free-attempt-id-not-increasing", smaller.Reason); Assert.Null(smaller.State);
        Assert.True(PearlDailyFreeAttemptRules.Reserve(first.State, 6, "2026-12-29", 1001).Accepted);
    }

    [Fact]
    public void is_valid_rejects_over_capacity_ledger()
    {
        var builder = System.Collections.Immutable.ImmutableArray.CreateBuilder<PearlDailyFreeAttemptEntry>();
        var firstDay = new DateOnly(2026, 1, 1);
        for (var i = 1; i <= PearlDailyFreeAttemptRules.MaxKeptAttempts + 1; i++)
            builder.Add(new PearlDailyFreeAttemptEntry(i, firstDay.AddDays(i - 1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), 1000, PearlDailyFreeAttemptPhase.Confirmed, -1));
        Assert.False(PearlDailyFreeAttemptRules.IsValid(new PearlDailyFreeAttemptLedger(builder.ToImmutable())));
    }

    [Fact]
    public void max_archived_attempts_per_month_is_500() => Assert.Equal(500, PearlDailyFreeAttemptRules.MaxArchivedAttemptsPerMonth);

    [Theory]
    [InlineData("2026-12-28")]
    [InlineData("2024-02-29")]
    public void is_valid_day_key_accepts_canonical_dates(string dayKey) => Assert.True(PearlDailyFreeAttemptRules.IsValidDayKey(dayKey));

    [Theory]
    [InlineData("2026-2-3")]
    [InlineData("2026-02-30")]
    [InlineData(" ")]
    [InlineData("")]
    [InlineData(" 2026-12-28")]
    [InlineData("2026-12-28 ")]
    [InlineData("2026/12/28")]
    [InlineData("2026-12-28x")]
    public void is_valid_day_key_rejects_non_canonical_dates(string dayKey) => Assert.False(PearlDailyFreeAttemptRules.IsValidDayKey(dayKey));

    [Fact]
    public void is_valid_day_key_rejects_null() => Assert.False(PearlDailyFreeAttemptRules.IsValidDayKey(null));

    [Theory]
    [InlineData("2026-12", true)]
    [InlineData("2026-13", false)]
    [InlineData("2026-2", false)]
    [InlineData("2026-02 ", false)]
    [InlineData(" 2026-02", false)]
    [InlineData("2026/02", false)]
    [InlineData("", false)]
    public void is_valid_month_key_checks_canonical_form(string monthKey, bool expected) => Assert.Equal(expected, PearlDailyFreeAttemptRules.IsValidMonthKey(monthKey));

    [Theory]
    [InlineData("2026-2-3")]
    [InlineData("2026-02-30")]
    [InlineData("2026-12-28 ")]
    [InlineData("")]
    public void reserve_rejects_non_canonical_day_key(string dayKey) =>
        Assert.Equal("pearl-daily-free-attempt-invalid-input",
            PearlDailyFreeAttemptRules.Reserve(PearlDailyFreeAttemptLedger.Empty, 1, dayKey, 1000).Reason);

    [Fact]
    public void try_partition_archives_only_prior_terminal_entries()
    {
        var state = new PearlDailyFreeAttemptLedger(System.Collections.Immutable.ImmutableArray.Create(
            new PearlDailyFreeAttemptEntry(1, "2026-12-01", 1000, PearlDailyFreeAttemptPhase.Confirmed, -1),
            new PearlDailyFreeAttemptEntry(2, "2026-12-02", 1000, PearlDailyFreeAttemptPhase.Rejected, 1),
            new PearlDailyFreeAttemptEntry(3, "2026-12-03", 1000, PearlDailyFreeAttemptPhase.Reserved, -1),
            new PearlDailyFreeAttemptEntry(4, "2026-12-04", 1000, PearlDailyFreeAttemptPhase.Pending, -1),
            new PearlDailyFreeAttemptEntry(5, "2026-12-05", 1000, PearlDailyFreeAttemptPhase.LockedUnknown, -1),
            new PearlDailyFreeAttemptEntry(6, "2026-12-28", 1000, PearlDailyFreeAttemptPhase.Confirmed, -1),
            new PearlDailyFreeAttemptEntry(7, "2026-12-29", 1000, PearlDailyFreeAttemptPhase.Rejected, 0)));
        Assert.True(PearlDailyFreeAttemptRules.TryPartition(state, "2026-12-28", out var kept, out var archivable));
        Assert.Equal(new long[] { 1, 2 }, archivable!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 3, 4, 5, 6, 7 }, kept!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Theory]
    [InlineData("2026-2-28")]
    [InlineData("2026-02-30")]
    [InlineData("")]
    [InlineData("2026-12-28 ")]
    public void try_partition_rejects_non_canonical_current_day_key(string currentDayKey)
    {
        Assert.False(PearlDailyFreeAttemptRules.TryPartition(PearlDailyFreeAttemptLedger.Empty, currentDayKey, out _, out _));
    }

    [Fact]
    public void try_partition_rejects_invalid_ledger()
    {
        var state = new PearlDailyFreeAttemptLedger(System.Collections.Immutable.ImmutableArray.Create(
            new PearlDailyFreeAttemptEntry(1, "2026-2-3", 1000, PearlDailyFreeAttemptPhase.Confirmed, -1)));
        Assert.False(PearlDailyFreeAttemptRules.TryPartition(state, "2026-12-28", out _, out _));
    }

    [Fact]
    public void try_merge_archive_skips_identical_and_sorts_by_attempt_id()
    {
        var first = new PearlDailyFreeAttemptEntry(1, "2026-11-01", 1000, PearlDailyFreeAttemptPhase.Confirmed, -1);
        var second = new PearlDailyFreeAttemptEntry(2, "2026-11-02", 1000, PearlDailyFreeAttemptPhase.Rejected, 0);
        var archive = new PearlDailyFreeAttemptLedger(System.Collections.Immutable.ImmutableArray.Create(first));
        Assert.True(PearlDailyFreeAttemptRules.TryMergeArchive(archive, new[] { second, first }, out var merged));
        Assert.Equal(new long[] { 1, 2 }, merged!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void try_merge_archive_rejects_day_key_conflict()
    {
        var archive = new PearlDailyFreeAttemptLedger(System.Collections.Immutable.ImmutableArray.Create(
            new PearlDailyFreeAttemptEntry(1, "2026-11-01", 1000, PearlDailyFreeAttemptPhase.Confirmed, -1)));
        Assert.False(PearlDailyFreeAttemptRules.TryMergeArchive(archive,
            new[] { new PearlDailyFreeAttemptEntry(2, "2026-11-01", 1000, PearlDailyFreeAttemptPhase.Confirmed, -1) }, out _));
    }

    [Fact]
    public void try_merge_archive_rejects_attempt_id_conflict()
    {
        var archive = new PearlDailyFreeAttemptLedger(System.Collections.Immutable.ImmutableArray.Create(
            new PearlDailyFreeAttemptEntry(1, "2026-11-01", 1000, PearlDailyFreeAttemptPhase.Confirmed, -1)));
        Assert.False(PearlDailyFreeAttemptRules.TryMergeArchive(archive,
            new[] { new PearlDailyFreeAttemptEntry(1, "2026-11-02", 1000, PearlDailyFreeAttemptPhase.Confirmed, -1) }, out _));
    }

    [Fact]
    public void try_merge_archive_rejects_non_terminal_incoming()
    {
        Assert.False(PearlDailyFreeAttemptRules.TryMergeArchive(PearlDailyFreeAttemptLedger.Empty,
            new[] { new PearlDailyFreeAttemptEntry(1, "2026-11-01", 1000, PearlDailyFreeAttemptPhase.Pending, -1) }, out _));
    }

    [Fact]
    public void try_merge_archive_respects_month_capacity()
    {
        var builder = System.Collections.Immutable.ImmutableArray.CreateBuilder<PearlDailyFreeAttemptEntry>();
        var firstDay = new DateOnly(2026, 1, 1);
        for (var i = 1; i <= PearlDailyFreeAttemptRules.MaxArchivedAttemptsPerMonth; i++)
            builder.Add(new PearlDailyFreeAttemptEntry(i, firstDay.AddDays(i - 1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), 1000, PearlDailyFreeAttemptPhase.Confirmed, -1));
        var full = new PearlDailyFreeAttemptLedger(builder.ToImmutable());
        var extra = new PearlDailyFreeAttemptEntry(PearlDailyFreeAttemptRules.MaxArchivedAttemptsPerMonth + 1,
            firstDay.AddDays(PearlDailyFreeAttemptRules.MaxArchivedAttemptsPerMonth).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), 1000, PearlDailyFreeAttemptPhase.Confirmed, -1);
        Assert.False(PearlDailyFreeAttemptRules.TryMergeArchive(full, new[] { extra }, PearlDailyFreeAttemptRules.MaxArchivedAttemptsPerMonth, out _));
        Assert.True(PearlDailyFreeAttemptRules.TryMergeArchive(full, new[] { extra }, PearlDailyFreeAttemptRules.MaxArchivedAttemptsPerMonth + 1, out _));
    }

    [Fact]
    public void is_valid_with_max_enforces_archived_month_capacity()
    {
        var builder = System.Collections.Immutable.ImmutableArray.CreateBuilder<PearlDailyFreeAttemptEntry>();
        var firstDay = new DateOnly(2026, 1, 1);
        for (var i = 1; i <= PearlDailyFreeAttemptRules.MaxArchivedAttemptsPerMonth + 1; i++)
            builder.Add(new PearlDailyFreeAttemptEntry(i, firstDay.AddDays(i - 1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), 1000, PearlDailyFreeAttemptPhase.Confirmed, -1));
        var ledger = new PearlDailyFreeAttemptLedger(builder.ToImmutable());
        Assert.False(PearlDailyFreeAttemptRules.IsValid(ledger, PearlDailyFreeAttemptRules.MaxArchivedAttemptsPerMonth));
        Assert.True(PearlDailyFreeAttemptRules.IsValid(ledger, PearlDailyFreeAttemptRules.MaxArchivedAttemptsPerMonth + 1));
    }
}
