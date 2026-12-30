using System.Collections.Immutable;
using MyGardenWorld.Rules.VideoRewards;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class VideoRewardAttemptArchiveRulesTests
{
    private static VideoRewardAttemptEntry Entry(long id, string day, int shareId = 11, VideoRewardAttemptPhase phase = VideoRewardAttemptPhase.Confirmed, int rejection = VideoRewardAttemptRules.NoRejection)
        => new(id, day, shareId, 1000, phase, rejection);

    private static VideoRewardAttemptLedger Ledger(params VideoRewardAttemptEntry[] entries) => new(entries.ToImmutableArray());

    [Theory]
    [InlineData("2026-02-03", true)]
    [InlineData("2026-2-3", false)]
    [InlineData("2026-02-30", false)]
    [InlineData(" 2026-02-03", false)]
    [InlineData("2026-02-03 ", false)]
    [InlineData("", false)]
    [InlineData("2026/02/03", false)]
    public void is_valid_day_key_requires_canonical(string dayKey, bool expected) =>
        Assert.Equal(expected, VideoRewardAttemptRules.IsValidDayKey(dayKey));

    [Theory]
    [InlineData("2026-02", true)]
    [InlineData("2026-13", false)]
    [InlineData("2026-2", false)]
    [InlineData("2026-02 ", false)]
    [InlineData("", false)]
    public void is_valid_month_key_requires_canonical(string monthKey, bool expected) =>
        Assert.Equal(expected, VideoRewardAttemptRules.IsValidMonthKey(monthKey));

    [Fact]
    public void is_valid_with_max_entries_respects_capacity()
    {
        var entries = Enumerable.Range(1, 501).Select(i => Entry(i, new DateOnly(2026, 1, 1).AddDays(i).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))).ToArray();
        Assert.False(VideoRewardAttemptRules.IsValid(Ledger(entries)));
        Assert.True(VideoRewardAttemptRules.IsValid(Ledger(entries), 501));
        Assert.False(VideoRewardAttemptRules.IsValid(Ledger(entries), 500));
    }

    [Theory]
    [InlineData(VideoRewardAttemptPhase.Confirmed, "2026-11-30", true)]
    [InlineData(VideoRewardAttemptPhase.Rejected, "2026-11-30", true)]
    [InlineData(VideoRewardAttemptPhase.Reserved, "2026-11-30", false)]
    [InlineData(VideoRewardAttemptPhase.Pending, "2026-11-30", false)]
    [InlineData(VideoRewardAttemptPhase.Confirmed, "2026-12-28", false)]
    [InlineData(VideoRewardAttemptPhase.Confirmed, "2026-12-29", false)]
    [InlineData(VideoRewardAttemptPhase.Rejected, "2026-12-29", false)]
    public void try_partition_only_prior_terminal_entries(VideoRewardAttemptPhase phase, string day, bool archivable)
    {
        var state = Ledger(Entry(1, day, 11, phase, phase == VideoRewardAttemptPhase.Rejected ? 0 : VideoRewardAttemptRules.NoRejection));
        Assert.True(VideoRewardAttemptRules.TryPartition(state, "2026-12-28", out var arch, out var kept));
        Assert.Equal(archivable ? new long[] { 1 } : Array.Empty<long>(), arch.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(archivable ? Array.Empty<long>() : new long[] { 1 }, kept.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Theory]
    [InlineData("2026-2-28")]
    [InlineData("2026-02-30")]
    [InlineData("")]
    [InlineData("2026-12-28 ")]
    public void try_partition_rejects_non_canonical_current_day_key(string currentDayKey)
    {
        Assert.False(VideoRewardAttemptRules.TryPartition(Ledger(Entry(1, "2026-11-30")), currentDayKey, out _, out _));
    }

    [Fact]
    public void try_merge_archive_into_empty_and_idempotent_retry()
    {
        var incoming = new[] { Entry(1, "2026-11-01"), Entry(2, "2026-11-02") };
        Assert.True(VideoRewardAttemptRules.TryMergeArchive(VideoRewardAttemptLedger.Empty, incoming, out var merged));
        Assert.Equal(new long[] { 1, 2 }, merged.Entries.Select(e => e.AttemptId).ToArray());
        Assert.True(VideoRewardAttemptRules.TryMergeArchive(merged, incoming, out var again));
        Assert.Equal(merged.Entries, again.Entries);
        Assert.False(VideoRewardAttemptRules.TryMergeArchive(merged, new[] { Entry(1, "2026-11-09") }, out _));
    }

    [Fact]
    public void try_merge_archive_multiple_confirmed_same_key_up_to_daily_limit()
    {
        // ShareId 9 DailyLimit = 6.
        var six = Enumerable.Range(1, 6).Select(i => Entry(i, "2026-11-01", 9)).ToArray();
        Assert.True(VideoRewardAttemptRules.TryMergeArchive(VideoRewardAttemptLedger.Empty, six, out _));
        Assert.False(VideoRewardAttemptRules.TryMergeArchive(VideoRewardAttemptLedger.Empty, six.Concat(new[] { Entry(7, "2026-11-01", 9) }).ToArray(), out _));
    }

    [Fact]
    public void try_merge_archive_rejected_do_not_count_toward_daily_limit()
    {
        var entries = Enumerable.Range(1, 6).Select(i => Entry(i, "2026-11-01", 14, VideoRewardAttemptPhase.Rejected, 0)).ToArray();
        Assert.True(VideoRewardAttemptRules.TryMergeArchive(VideoRewardAttemptLedger.Empty, entries, out _));
        Assert.True(VideoRewardAttemptRules.TryMergeArchive(VideoRewardAttemptLedger.Empty, entries.Concat(new[] { Entry(7, "2026-11-01", 14) }).ToArray(), out _));
        Assert.False(VideoRewardAttemptRules.TryMergeArchive(VideoRewardAttemptLedger.Empty, entries.Concat(new[] { Entry(7, "2026-11-01", 14), Entry(8, "2026-11-01", 14) }).ToArray(), out _));
    }

    [Fact]
    public void try_merge_archive_combined_existing_and_incoming_over_limit_rejected()
    {
        var existing = Ledger(Entry(1, "2026-11-01", 14));
        Assert.False(VideoRewardAttemptRules.TryMergeArchive(existing, new[] { Entry(2, "2026-11-01", 14) }, out _));
        Assert.True(VideoRewardAttemptRules.TryMergeArchive(existing, new[] { Entry(2, "2026-11-02", 14) }, out _));
    }

    [Theory]
    [InlineData(VideoRewardAttemptPhase.Reserved, VideoRewardAttemptRules.NoRejection)]
    [InlineData(VideoRewardAttemptPhase.Pending, VideoRewardAttemptRules.NoRejection)]
    [InlineData(VideoRewardAttemptPhase.Confirmed, 0)]
    [InlineData(VideoRewardAttemptPhase.Rejected, VideoRewardAttemptRules.NoRejection)]
    [InlineData(VideoRewardAttemptPhase.Rejected, 99)]
    public void try_merge_archive_rejects_non_terminal_or_invalid_rejection(VideoRewardAttemptPhase phase, int rejection)
    {
        Assert.False(VideoRewardAttemptRules.TryMergeArchive(VideoRewardAttemptLedger.Empty, new[] { Entry(1, "2026-11-01", 11, phase, rejection) }, out _));
    }

    [Fact]
    public void try_merge_archive_rejects_unknown_share_id_and_duplicate_id()
    {
        Assert.False(VideoRewardAttemptRules.TryMergeArchive(VideoRewardAttemptLedger.Empty, new[] { Entry(1, "2026-11-01", 999) }, out _));
        var existing = Ledger(Entry(1, "2026-11-01"));
        Assert.False(VideoRewardAttemptRules.TryMergeArchive(existing, new[] { Entry(1, "2026-11-01", 11, VideoRewardAttemptPhase.Rejected, 0) }, out _));
    }

    [Fact]
    public void try_merge_archive_month_capacity_499_500_501()
    {
        var entries = Enumerable.Range(1, 501).Select(i => Entry(i, new DateOnly(2026, 1, 1).AddDays(i).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))).ToArray();
        Assert.True(VideoRewardAttemptRules.TryMergeArchive(VideoRewardAttemptLedger.Empty, entries.Take(499).ToArray(), out var merged499));
        Assert.True(VideoRewardAttemptRules.TryMergeArchive(merged499, entries.Skip(499).Take(1).ToArray(), out var merged500));
        Assert.Equal(500, merged500.Entries.Length);
        Assert.False(VideoRewardAttemptRules.TryMergeArchive(merged500, entries.Skip(500).ToArray(), out _));
        Assert.False(VideoRewardAttemptRules.TryMergeArchive(VideoRewardAttemptLedger.Empty, entries, out _));
    }

    [Fact]
    public void try_merge_archive_max_entries_overload()
    {
        var existing = Ledger(Entry(1, "2026-11-01"));
        Assert.False(VideoRewardAttemptRules.TryMergeArchive(existing, new[] { Entry(2, "2026-11-02") }, 1, out _));
        Assert.True(VideoRewardAttemptRules.TryMergeArchive(existing, new[] { Entry(2, "2026-11-02") }, 2, out _));
    }

    [Fact]
    public void try_merge_archive_rejects_non_terminal_existing_and_invalid_day_key()
    {
        Assert.False(VideoRewardAttemptRules.TryMergeArchive(Ledger(Entry(1, "2026-11-01", 11, VideoRewardAttemptPhase.Reserved)), Array.Empty<VideoRewardAttemptEntry>(), out _));
        Assert.False(VideoRewardAttemptRules.TryMergeArchive(VideoRewardAttemptLedger.Empty, new[] { Entry(1, "2026-2-3") }, out _));
    }
}
