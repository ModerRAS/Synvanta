using System.Collections.Immutable;
using MyGardenWorld.Rules.ResidentOrders;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class ResidentMilestoneAttemptArchiveRulesTests
{
    private static ResidentMilestoneAttemptEntry Entry(long id, string day, int target = 1, ResidentMilestoneAttemptPhase phase = ResidentMilestoneAttemptPhase.Confirmed, int rejection = ResidentMilestoneAttemptRules.NoRejection)
        => new(id, day, target, 1000, phase, rejection);

    private static ResidentMilestoneAttemptLedger Ledger(params ResidentMilestoneAttemptEntry[] entries) => new(entries.ToImmutableArray());
    private static ResidentMilestoneAttemptLedger LedgerOf(ImmutableArray<ResidentMilestoneAttemptEntry> entries) => new(entries);

    [Fact]
    public void max_archived_attempts_per_month_is_500() => Assert.Equal(500, ResidentMilestoneAttemptRules.MaxArchivedAttemptsPerMonth);

    [Theory]
    [InlineData("2026-12-28")]
    [InlineData("2024-02-29")]
    public void is_valid_day_key_accepts_canonical_dates(string dayKey) => Assert.True(ResidentMilestoneAttemptRules.IsValidDayKey(dayKey));

    [Theory]
    [InlineData("2026-2-3")]
    [InlineData("2026-02-30")]
    [InlineData(" ")]
    [InlineData("")]
    [InlineData(" 2026-12-28")]
    [InlineData("2026-12-28 ")]
    [InlineData("2026/12/28")]
    [InlineData("2026-12-28x")]
    public void is_valid_day_key_rejects_non_canonical_dates(string dayKey) => Assert.False(ResidentMilestoneAttemptRules.IsValidDayKey(dayKey));

    [Fact]
    public void is_valid_day_key_rejects_null() => Assert.False(ResidentMilestoneAttemptRules.IsValidDayKey(null));

    [Theory]
    [InlineData("2026-12", true)]
    [InlineData("2026-13", false)]
    [InlineData("2026-2", false)]
    [InlineData("2026-02 ", false)]
    [InlineData(" 2026-02", false)]
    [InlineData("2026/02", false)]
    [InlineData("", false)]
    public void is_valid_month_key_checks_canonical_form(string monthKey, bool expected) => Assert.Equal(expected, ResidentMilestoneAttemptRules.IsValidMonthKey(monthKey));

    [Theory]
    [InlineData("2026-2-3")]
    [InlineData("2026-02-30")]
    [InlineData("2026-12-28 ")]
    [InlineData("")]
    public void reserve_rejects_non_canonical_day_key(string dayKey) =>
        Assert.Equal("resident-milestone-attempt-input-invalid",
            ResidentMilestoneAttemptRules.Reserve(ResidentMilestoneAttemptLedger.Empty, 1, dayKey, 1, 1000).Reason);

    [Fact]
    public void try_partition_archives_only_prior_terminal_entries()
    {
        var state = Ledger(
            Entry(1, "2026-12-01", 1, ResidentMilestoneAttemptPhase.Confirmed),
            Entry(2, "2026-12-02", 2, ResidentMilestoneAttemptPhase.Rejected, (int)ResidentMilestoneRejectionCategory.PanelNotEntered),
            Entry(3, "2026-12-03", 1, ResidentMilestoneAttemptPhase.Reserved),
            Entry(4, "2026-12-04", 1, ResidentMilestoneAttemptPhase.Pending),
            Entry(5, "2026-12-05", 1, ResidentMilestoneAttemptPhase.Confirmed),
            Entry(6, "2026-12-28", 1, ResidentMilestoneAttemptPhase.Confirmed),
            Entry(7, "2026-12-29", 1, ResidentMilestoneAttemptPhase.Rejected, (int)ResidentMilestoneRejectionCategory.Unknown));
        Assert.True(ResidentMilestoneAttemptRules.TryPartition(state, "2026-12-28", out var kept, out var archivable));
        Assert.Equal(new long[] { 1, 2, 5 }, archivable!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 3, 4, 6, 7 }, kept!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Theory]
    [InlineData("2026-2-28")]
    [InlineData("2026-02-30")]
    [InlineData("")]
    [InlineData("2026-12-28 ")]
    public void try_partition_rejects_non_canonical_current_day_key(string currentDayKey)
    {
        Assert.False(ResidentMilestoneAttemptRules.TryPartition(ResidentMilestoneAttemptLedger.Empty, currentDayKey, out _, out _));
    }

    [Fact]
    public void try_partition_rejects_invalid_ledger()
    {
        var state = Ledger(Entry(1, "2026-2-3", 1, ResidentMilestoneAttemptPhase.Confirmed));
        Assert.False(ResidentMilestoneAttemptRules.TryPartition(state, "2026-12-28", out _, out _));
    }

    [Fact]
    public void try_merge_archive_skips_identical_and_sorts_by_attempt_id()
    {
        var first = Entry(1, "2026-11-01", 1, ResidentMilestoneAttemptPhase.Confirmed);
        var second = Entry(2, "2026-11-02", 1, ResidentMilestoneAttemptPhase.Rejected, (int)ResidentMilestoneRejectionCategory.Unknown);
        var archive = Ledger(first);
        Assert.True(ResidentMilestoneAttemptRules.TryMergeArchive(archive, new[] { second, first }, out var merged));
        Assert.Equal(new long[] { 1, 2 }, merged!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void try_merge_archive_rejects_confirmed_key_conflict()
    {
        var archive = Ledger(Entry(1, "2026-11-01", 1, ResidentMilestoneAttemptPhase.Confirmed));
        Assert.False(ResidentMilestoneAttemptRules.TryMergeArchive(archive,
            new[] { Entry(2, "2026-11-01", 1, ResidentMilestoneAttemptPhase.Confirmed) }, out _));
    }

    [Fact]
    public void try_merge_archive_allows_rejected_same_key_with_different_attempt_id()
    {
        var archive = Ledger(Entry(1, "2026-11-01", 1, ResidentMilestoneAttemptPhase.Rejected, (int)ResidentMilestoneRejectionCategory.Unknown));
        Assert.True(ResidentMilestoneAttemptRules.TryMergeArchive(archive,
            new[] { Entry(2, "2026-11-01", 1, ResidentMilestoneAttemptPhase.Rejected, (int)ResidentMilestoneRejectionCategory.AlreadyReceived) }, out var merged));
        Assert.Equal(2, merged!.Entries.Length);
    }

    [Fact]
    public void try_merge_archive_rejects_attempt_id_conflict()
    {
        var archive = Ledger(Entry(1, "2026-11-01", 1, ResidentMilestoneAttemptPhase.Confirmed));
        Assert.False(ResidentMilestoneAttemptRules.TryMergeArchive(archive,
            new[] { Entry(1, "2026-11-02", 1, ResidentMilestoneAttemptPhase.Confirmed) }, out _));
    }

    [Fact]
    public void try_merge_archive_rejects_non_terminal_incoming()
    {
        Assert.False(ResidentMilestoneAttemptRules.TryMergeArchive(ResidentMilestoneAttemptLedger.Empty,
            new[] { Entry(1, "2026-11-01", 1, ResidentMilestoneAttemptPhase.Pending) }, out _));
        Assert.False(ResidentMilestoneAttemptRules.TryMergeArchive(ResidentMilestoneAttemptLedger.Empty,
            new[] { Entry(1, "2026-11-01", 1, ResidentMilestoneAttemptPhase.Reserved) }, out _));
    }

    [Fact]
    public void try_merge_archive_rejects_invalid_rejection_enum()
    {
        Assert.False(ResidentMilestoneAttemptRules.TryMergeArchive(ResidentMilestoneAttemptLedger.Empty,
            new[] { Entry(1, "2026-11-01", 1, ResidentMilestoneAttemptPhase.Rejected, 9) }, out _));
        Assert.False(ResidentMilestoneAttemptRules.TryMergeArchive(ResidentMilestoneAttemptLedger.Empty,
            new[] { Entry(1, "2026-11-01", 1, ResidentMilestoneAttemptPhase.Confirmed, 0) }, out _));
    }

    [Fact]
    public void try_merge_archive_respects_month_capacity()
    {
        var builder = ImmutableArray.CreateBuilder<ResidentMilestoneAttemptEntry>();
        var firstDay = new DateOnly(2026, 1, 1);
        for (var i = 1; i <= ResidentMilestoneAttemptRules.MaxArchivedAttemptsPerMonth; i++)
            builder.Add(Entry(i, firstDay.AddDays(i - 1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), 1, ResidentMilestoneAttemptPhase.Confirmed));
        var full = LedgerOf(builder.ToImmutable());
        var extra = Entry(ResidentMilestoneAttemptRules.MaxArchivedAttemptsPerMonth + 1,
            firstDay.AddDays(ResidentMilestoneAttemptRules.MaxArchivedAttemptsPerMonth).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), 1, ResidentMilestoneAttemptPhase.Confirmed);
        Assert.False(ResidentMilestoneAttemptRules.TryMergeArchive(full, new[] { extra }, out _));
        Assert.True(ResidentMilestoneAttemptRules.TryMergeArchive(full, new[] { extra }, ResidentMilestoneAttemptRules.MaxArchivedAttemptsPerMonth + 1, out _));
    }

    [Fact]
    public void try_merge_archive_accepts_499_plus_one()
    {
        var builder = ImmutableArray.CreateBuilder<ResidentMilestoneAttemptEntry>();
        var firstDay = new DateOnly(2026, 1, 1);
        for (var i = 1; i <= 499; i++)
            builder.Add(Entry(i, firstDay.AddDays(i - 1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), 1, ResidentMilestoneAttemptPhase.Confirmed));
        var archive = LedgerOf(builder.ToImmutable());
        var extra = Entry(500, firstDay.AddDays(499).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), 1, ResidentMilestoneAttemptPhase.Confirmed);
        Assert.True(ResidentMilestoneAttemptRules.TryMergeArchive(archive, new[] { extra }, out var merged));
        Assert.Equal(500, merged!.Entries.Length);
    }

    [Fact]
    public void is_valid_with_max_enforces_archived_month_capacity()
    {
        var builder = ImmutableArray.CreateBuilder<ResidentMilestoneAttemptEntry>();
        var firstDay = new DateOnly(2026, 1, 1);
        for (var i = 1; i <= ResidentMilestoneAttemptRules.MaxArchivedAttemptsPerMonth + 1; i++)
            builder.Add(Entry(i, firstDay.AddDays(i - 1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), 1, ResidentMilestoneAttemptPhase.Confirmed));
        var ledger = LedgerOf(builder.ToImmutable());
        Assert.False(ResidentMilestoneAttemptRules.IsValid(ledger, ResidentMilestoneAttemptRules.MaxArchivedAttemptsPerMonth));
        Assert.True(ResidentMilestoneAttemptRules.IsValid(ledger, ResidentMilestoneAttemptRules.MaxArchivedAttemptsPerMonth + 1));
    }
}