using System.Collections.Immutable;
using MyGardenWorld.Rules.ResidentOrders;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class ResidentOrderSubmitAttemptArchiveRulesTests
{
    private static ResidentOrderSubmitAttemptEntry Entry(long id, string dayKey, long boxId, string orderId, ResidentOrderSubmitAttemptPhase phase, int rejection = ResidentOrderSubmitAttemptRules.NoRejection)
        => new(id, dayKey, boxId, orderId, 1000 + id, phase, rejection);

    private static ResidentOrderSubmitAttemptLedger Ledger(params ResidentOrderSubmitAttemptEntry[] entries) => new(entries.ToImmutableArray());

    private static string Day(int offset) => DateOnly.FromDateTime(new DateTime(2026, 1, 1)).AddDays(offset).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public void is_valid_day_key_accepts_canonical_and_leap_day()
    {
        Assert.True(ResidentOrderSubmitAttemptRules.IsValidDayKey("2026-12-28"));
        Assert.True(ResidentOrderSubmitAttemptRules.IsValidDayKey("2024-02-29"));
    }

    [Theory]
    [InlineData("2026-2-3")]
    [InlineData("2026-02-30")]
    [InlineData("2026-02-29")]
    [InlineData("2026-13-01")]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(" 2026-12-28")]
    [InlineData("2026-12-28 ")]
    [InlineData("2026/12/28")]
    [InlineData("2026-12-2x")]
    public void is_valid_day_key_rejects_non_canonical(string dayKey) => Assert.False(ResidentOrderSubmitAttemptRules.IsValidDayKey(dayKey));

    [Fact]
    public void is_valid_day_key_rejects_null() => Assert.False(ResidentOrderSubmitAttemptRules.IsValidDayKey(null));

    [Theory]
    [InlineData("2026-12")]
    [InlineData("2024-02")]
    public void is_valid_month_key_accepts_canonical(string monthKey) => Assert.True(ResidentOrderSubmitAttemptRules.IsValidMonthKey(monthKey));

    [Theory]
    [InlineData("2026-13")]
    [InlineData("2026-2")]
    [InlineData("2026-02 ")]
    [InlineData(" 2026-02")]
    [InlineData("2026-02-01")]
    [InlineData("")]
    [InlineData(" ")]
    public void is_valid_month_key_rejects_non_canonical(string monthKey) => Assert.False(ResidentOrderSubmitAttemptRules.IsValidMonthKey(monthKey));

    [Fact]
    public void is_valid_max_entries_overload_enforces_cap()
    {
        var entries = Enumerable.Range(1, ResidentOrderSubmitAttemptRules.MaxKeptAttempts + 1)
            .Select(i => Entry(i, Day(i - 1), i, "ord-" + i, ResidentOrderSubmitAttemptPhase.Confirmed)).ToArray();
        Assert.False(ResidentOrderSubmitAttemptRules.IsValid(Ledger(entries)));
        Assert.True(ResidentOrderSubmitAttemptRules.IsValid(Ledger(entries), ResidentOrderSubmitAttemptRules.MaxKeptAttempts + 1));
        Assert.False(ResidentOrderSubmitAttemptRules.IsValid(Ledger(entries), -1));
    }

    [Fact]
    public void partition_prior_day_terminal_entries_only()
    {
        var ledger = Ledger(
            Entry(1, "2026-12-27", 1, "ord-1", ResidentOrderSubmitAttemptPhase.Confirmed),
            Entry(2, "2026-12-27", 2, "ord-2", ResidentOrderSubmitAttemptPhase.Rejected, (int)ResidentOrderSubmitRejectionCategory.ServerRejected),
            Entry(3, "2026-12-27", 3, "ord-3", ResidentOrderSubmitAttemptPhase.Reserved),
            Entry(4, "2026-12-27", 4, "ord-4", ResidentOrderSubmitAttemptPhase.Pending),
            Entry(5, "2026-12-27", 5, "ord-5", ResidentOrderSubmitAttemptPhase.LockedUnknown),
            Entry(6, "2026-12-28", 6, "ord-6", ResidentOrderSubmitAttemptPhase.Confirmed),
            Entry(7, "2026-12-28", 7, "ord-7", ResidentOrderSubmitAttemptPhase.Rejected, (int)ResidentOrderSubmitRejectionCategory.UnknownOrder),
            Entry(8, "2026-12-29", 8, "ord-8", ResidentOrderSubmitAttemptPhase.Confirmed),
            Entry(9, "2026-11-30", 9, "ord-9", ResidentOrderSubmitAttemptPhase.Rejected, (int)ResidentOrderSubmitRejectionCategory.BoxUnavailable));
        Assert.True(ResidentOrderSubmitAttemptRules.TryPartition(ledger, "2026-12-28", out var kept, out var archivable));
        Assert.Equal(new long[] { 1, 2, 9 }, archivable!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 3, 4, 5, 6, 7, 8 }, kept!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void partition_same_day_and_future_terminal_entries_are_kept()
    {
        var ledger = Ledger(Entry(1, "2026-12-28", 1, "ord-1", ResidentOrderSubmitAttemptPhase.Confirmed));
        Assert.True(ResidentOrderSubmitAttemptRules.TryPartition(ledger, "2026-12-28", out _, out var sameDay));
        Assert.Empty(sameDay!.Entries);
        Assert.True(ResidentOrderSubmitAttemptRules.TryPartition(ledger, "2026-12-27", out _, out var future));
        Assert.Empty(future!.Entries);
    }

    [Fact]
    public void partition_rejects_invalid_state_or_day_key()
    {
        Assert.False(ResidentOrderSubmitAttemptRules.TryPartition(null, "2026-12-28", out _, out _));
        Assert.False(ResidentOrderSubmitAttemptRules.TryPartition(Ledger(Entry(1, "2026-12-27", 1, "ord-1", ResidentOrderSubmitAttemptPhase.Confirmed)), null, out _, out _));
        Assert.False(ResidentOrderSubmitAttemptRules.TryPartition(Ledger(Entry(1, "2026-12-27", 1, "ord-1", ResidentOrderSubmitAttemptPhase.Confirmed)), "2026-2-3", out _, out _));
        Assert.False(ResidentOrderSubmitAttemptRules.TryPartition(Ledger(Entry(1, "2026-2-3", 1, "ord-1", ResidentOrderSubmitAttemptPhase.Confirmed)), "2026-12-28", out _, out _));
    }

    [Fact]
    public void merge_identical_entry_is_idempotent_skip()
    {
        var entry = Entry(1, "2026-12-27", 1, "ord-1", ResidentOrderSubmitAttemptPhase.Confirmed);
        Assert.True(ResidentOrderSubmitAttemptRules.TryMergeArchive(Ledger(entry), new[] { entry }, out var merged));
        Assert.Equal(new long[] { 1 }, merged!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void merge_conflicts_are_rejected()
    {
        var existing = Ledger(Entry(1, "2026-12-27", 1, "ord-1", ResidentOrderSubmitAttemptPhase.Confirmed));
        // same business key, different AttemptId
        Assert.False(ResidentOrderSubmitAttemptRules.TryMergeArchive(existing, new[] { Entry(2, "2026-12-27", 1, "ord-1", ResidentOrderSubmitAttemptPhase.Confirmed) }, out _));
        // same AttemptId, different business key
        Assert.False(ResidentOrderSubmitAttemptRules.TryMergeArchive(existing, new[] { Entry(1, "2026-12-28", 2, "ord-2", ResidentOrderSubmitAttemptPhase.Confirmed) }, out _));
        // same business key and AttemptId but different phase payload
        Assert.False(ResidentOrderSubmitAttemptRules.TryMergeArchive(existing, new[] { Entry(1, "2026-12-27", 1, "ord-1", ResidentOrderSubmitAttemptPhase.Rejected, (int)ResidentOrderSubmitRejectionCategory.ServerRejected) }, out _));
    }

    [Fact]
    public void merge_rejects_non_terminal_or_bad_rejection_codes()
    {
        foreach (var phase in new[] { ResidentOrderSubmitAttemptPhase.Reserved, ResidentOrderSubmitAttemptPhase.Pending, ResidentOrderSubmitAttemptPhase.LockedUnknown })
            Assert.False(ResidentOrderSubmitAttemptRules.TryMergeArchive(ResidentOrderSubmitAttemptLedger.Empty, new[] { Entry(1, "2026-12-27", 1, "ord-1", phase) }, out _));
        Assert.False(ResidentOrderSubmitAttemptRules.TryMergeArchive(ResidentOrderSubmitAttemptLedger.Empty, new[] { Entry(1, "2026-12-27", 1, "ord-1", ResidentOrderSubmitAttemptPhase.Rejected, 99) }, out _));
        Assert.False(ResidentOrderSubmitAttemptRules.TryMergeArchive(ResidentOrderSubmitAttemptLedger.Empty, new[] { Entry(1, "2026-12-27", 1, "ord-1", ResidentOrderSubmitAttemptPhase.Confirmed, 0) }, out _));
        Assert.False(ResidentOrderSubmitAttemptRules.TryMergeArchive(Ledger(Entry(1, "2026-12-27", 1, "ord-1", ResidentOrderSubmitAttemptPhase.Reserved)), new[] { Entry(2, "2026-12-28", 2, "ord-2", ResidentOrderSubmitAttemptPhase.Confirmed) }, out _));
        Assert.False(ResidentOrderSubmitAttemptRules.TryMergeArchive(null, new[] { Entry(1, "2026-12-27", 1, "ord-1", ResidentOrderSubmitAttemptPhase.Confirmed) }, out _));
        Assert.False(ResidentOrderSubmitAttemptRules.TryMergeArchive(ResidentOrderSubmitAttemptLedger.Empty, null, out _));
    }

    [Fact]
    public void merge_capacity_499_plus_one_reaches_500_and_501_rejected()
    {
        var archive499 = Ledger(Enumerable.Range(1, ResidentOrderSubmitAttemptRules.MaxArchivedAttemptsPerMonth - 1)
            .Select(i => Entry(i, Day(i - 1), i, "ord-" + i, ResidentOrderSubmitAttemptPhase.Confirmed)).ToArray());
        Assert.True(ResidentOrderSubmitAttemptRules.TryMergeArchive(archive499, new[] { Entry(500, Day(499), 500, "ord-500", ResidentOrderSubmitAttemptPhase.Confirmed) }, out var merged));
        Assert.Equal(ResidentOrderSubmitAttemptRules.MaxArchivedAttemptsPerMonth, merged!.Entries.Length);
        Assert.False(ResidentOrderSubmitAttemptRules.TryMergeArchive(merged, new[] { Entry(501, Day(500), 501, "ord-501", ResidentOrderSubmitAttemptPhase.Confirmed) }, out _));
        Assert.True(ResidentOrderSubmitAttemptRules.TryMergeArchive(merged, new[] { Entry(501, Day(500), 501, "ord-501", ResidentOrderSubmitAttemptPhase.Confirmed) }, ResidentOrderSubmitAttemptRules.MaxArchivedAttemptsPerMonth + 1, out _));
    }

    [Fact]
    public void merge_result_sorted_unique_by_attempt_id()
    {
        Assert.True(ResidentOrderSubmitAttemptRules.TryMergeArchive(ResidentOrderSubmitAttemptLedger.Empty, new[]
        {
            Entry(3, "2026-12-27", 3, "ord-3", ResidentOrderSubmitAttemptPhase.Confirmed),
            Entry(1, "2026-12-26", 1, "ord-1", ResidentOrderSubmitAttemptPhase.Confirmed),
            Entry(2, "2026-12-27", 2, "ord-2", ResidentOrderSubmitAttemptPhase.Rejected, (int)ResidentOrderSubmitRejectionCategory.InsufficientStock),
        }, out var merged));
        Assert.Equal(new long[] { 1, 2, 3 }, merged!.Entries.Select(e => e.AttemptId).ToArray());
    }
}
