using System.Collections.Immutable;
using MyGardenWorld.Rules.ActivityRewards;

namespace MyGardenWorld.Rules.Tests;

public sealed class YzCallAttemptArchiveRulesTests
{
    private static YzCallAttemptEntry Entry(long id, long batchId, int year, int month, int day, YzCallAttemptPhase phase = YzCallAttemptPhase.Attempted)
        => new(id, new YzCallAttemptKey(batchId, new DateOnly(year, month, day)), phase);

    private static YzCallAttemptLedger Ledger(params YzCallAttemptEntry[] entries)
        => new(entries.ToImmutableArray());

    [Fact]
    public void IsValidMonthKey_accepts_only_canonical_yyyy_MM()
    {
        Assert.True(YzCallAttemptRules.IsValidMonthKey("2026-11"));
        Assert.True(YzCallAttemptRules.IsValidMonthKey("2025-01"));
        Assert.False(YzCallAttemptRules.IsValidMonthKey("2026-13"));
        Assert.False(YzCallAttemptRules.IsValidMonthKey("2026-00"));
        Assert.False(YzCallAttemptRules.IsValidMonthKey("2026-1"));
        Assert.False(YzCallAttemptRules.IsValidMonthKey("2026-11-01"));
        Assert.False(YzCallAttemptRules.IsValidMonthKey(null));
        Assert.False(YzCallAttemptRules.IsValidMonthKey(" "));
    }

    [Fact]
    public void IsValid_with_maxEntries_uses_the_given_cap()
    {
        var ledger = Ledger(Entry(1, 1, 2026, 11, 1), Entry(2, 2, 2026, 11, 2));
        Assert.True(YzCallAttemptRules.IsValid(ledger));
        Assert.True(YzCallAttemptRules.IsValid(ledger, 2));
        Assert.False(YzCallAttemptRules.IsValid(ledger, 1));
        Assert.False(YzCallAttemptRules.IsValid(ledger, -1));
    }

    [Fact]
    public void TryPartition_archives_only_attempted_strictly_before_current_day()
    {
        var state = Ledger(
            Entry(1, 1, 2026, 11, 30),
            Entry(2, 2, 2026, 11, 15, YzCallAttemptPhase.Reserved),
            Entry(3, 3, 2026, 12, 1),
            Entry(4, 4, 2026, 12, 2),
            Entry(5, 5, 2026, 10, 31));
        Assert.True(YzCallAttemptRules.TryPartition(state, new DateOnly(2026, 12, 1), out var kept, out var archivable));
        Assert.NotNull(kept); Assert.NotNull(archivable);
        Assert.Equal(new long[] { 1, 5 }, archivable!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 2, 3, 4 }, kept!.Entries.Select(e => e.AttemptId).ToArray());
        // Reserved never archives even when its period is strictly before currentDay.
        Assert.All(archivable.Entries, e => Assert.Equal(YzCallAttemptPhase.Attempted, e.Phase));
    }

    [Fact]
    public void TryPartition_rejects_invalid_state()
    {
        Assert.False(YzCallAttemptRules.TryPartition(null, new DateOnly(2026, 12, 1), out _, out _));
        var dup = Ledger(Entry(1, 1, 2026, 11, 1), Entry(2, 1, 2026, 11, 1));
        Assert.False(YzCallAttemptRules.TryPartition(dup, new DateOnly(2026, 12, 1), out _, out _));
    }

    [Fact]
    public void TryMergeArchive_merges_and_sorts_by_attempt_id()
    {
        var archive = Ledger(Entry(3, 3, 2026, 11, 3));
        var incoming = new[] { Entry(1, 1, 2026, 11, 1), Entry(2, 2, 2026, 11, 2) };
        Assert.True(YzCallAttemptRules.TryMergeArchive(archive, incoming, out var merged));
        Assert.Equal(new long[] { 1, 2, 3 }, merged!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void TryMergeArchive_identical_retry_is_idempotent()
    {
        var archive = Ledger(Entry(1, 1, 2026, 11, 1));
        var incoming = new[] { Entry(1, 1, 2026, 11, 1), Entry(2, 2, 2026, 11, 2) };
        Assert.True(YzCallAttemptRules.TryMergeArchive(archive, incoming, out var merged));
        Assert.Equal(2, merged!.Entries.Length);
    }

    [Fact]
    public void TryMergeArchive_rejects_conflicting_id_and_duplicate_key()
    {
        var archive = Ledger(Entry(1, 1, 2026, 11, 1));
        Assert.False(YzCallAttemptRules.TryMergeArchive(archive, new[] { Entry(1, 9, 2026, 11, 9) }, out var m1)); Assert.Null(m1);
        Assert.False(YzCallAttemptRules.TryMergeArchive(archive, new[] { Entry(2, 1, 2026, 11, 1) }, out var m2)); Assert.Null(m2);
        Assert.False(YzCallAttemptRules.TryMergeArchive(archive, new[] { Entry(2, 2, 2026, 11, 2), Entry(2, 3, 2026, 11, 3) }, out _));
    }

    [Fact]
    public void TryMergeArchive_rejects_reserved_and_non_attempted()
    {
        Assert.False(YzCallAttemptRules.TryMergeArchive(YzCallAttemptLedger.Empty,
            new[] { Entry(1, 1, 2026, 11, 1, YzCallAttemptPhase.Reserved) }, out _));
        var reservedArchive = Ledger(Entry(1, 1, 2026, 11, 1, YzCallAttemptPhase.Reserved));
        Assert.False(YzCallAttemptRules.TryMergeArchive(reservedArchive, Array.Empty<YzCallAttemptEntry>(), out _));
    }

    [Fact]
    public void TryMergeArchive_enforces_max_entries()
    {
        var archive = Ledger(Entry(1, 1, 2026, 11, 1), Entry(2, 2, 2026, 11, 2));
        Assert.False(YzCallAttemptRules.TryMergeArchive(archive, new[] { Entry(3, 3, 2026, 11, 3) }, 2, out _));
        Assert.True(YzCallAttemptRules.TryMergeArchive(archive, new[] { Entry(3, 3, 2026, 11, 3) }, 3, out var merged));
        Assert.Equal(3, merged!.Entries.Length);
    }

    [Fact]
    public void TryMergeArchive_rejects_null_and_invalid_archive()
    {
        Assert.False(YzCallAttemptRules.TryMergeArchive(null, Array.Empty<YzCallAttemptEntry>(), out _));
        Assert.False(YzCallAttemptRules.TryMergeArchive(YzCallAttemptLedger.Empty, null, out _));
    }
}
