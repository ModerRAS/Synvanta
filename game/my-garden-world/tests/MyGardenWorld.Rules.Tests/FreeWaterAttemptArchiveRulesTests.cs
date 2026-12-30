using System.Collections.Immutable;
using System.Globalization;
using MyGardenWorld.Rules.GardenWater;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class FreeWaterAttemptArchiveRulesTests
{
    private static FreeWaterAttemptEntry Entry(long id, string dayKey, long slot, FreeWaterAttemptPhase phase, int rejection = FreeWaterAttemptRules.NoRejection)
        => new(id, dayKey, slot, 1000 + id, phase, rejection);

    private static FreeWaterAttemptLedger Ledger(params FreeWaterAttemptEntry[] entries) => new(entries.ToImmutableArray());

    private static string Day(int offset) => new DateOnly(2026, 1, 1).AddDays(offset).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    [Fact]
    public void is_valid_day_key_requires_canonical_yyyy_mm_dd()
    {
        Assert.True(FreeWaterAttemptRules.IsValidDayKey("2026-02-03"));
        foreach (var bad in new string?[] { "2026-2-3", "2026-02-30", "2026-13-01", "", " ", " 2026-02-03", "2026-02-03 ", "2026/02/03", "2026-02-03T00:00:00", null })
            Assert.False(FreeWaterAttemptRules.IsValidDayKey(bad), bad ?? "<null>");
    }

    [Fact]
    public void is_valid_month_key_requires_canonical_yyyy_mm()
    {
        Assert.True(FreeWaterAttemptRules.IsValidMonthKey("2026-02"));
        Assert.True(FreeWaterAttemptRules.IsValidMonthKey("2026-12"));
        foreach (var bad in new string?[] { "2026-2", "2026-13", "2026-00", "", " ", " 2026-02", "2026-02 ", "2026-02-01", null })
            Assert.False(FreeWaterAttemptRules.IsValidMonthKey(bad), bad ?? "<null>");
    }

    [Fact]
    public void is_valid_rejects_non_canonical_day_key_entries()
    {
        foreach (var dayKey in new[] { "2026-2-3", "2026-02-30", " ", "2026/02/03" })
            Assert.False(FreeWaterAttemptRules.IsValid(Ledger(Entry(1, dayKey, 0, FreeWaterAttemptPhase.Reserved))));
    }

    [Fact]
    public void reserve_rejects_non_canonical_day_key()
    {
        foreach (var dayKey in new string?[] { "2026-2-3", "2026-02-30", " ", " 2026-12-28", "2026-12-28 ", "2026/12/28", null })
            Assert.Equal("free-water-attempt-invalid-input", FreeWaterAttemptRules.Reserve(FreeWaterAttemptLedger.Empty, 1, dayKey, 0, 1000).Reason);
    }

    [Fact]
    public void partition_moves_only_prior_day_terminal_entries()
    {
        var state = Ledger(
            Entry(1, "2026-12-27", 1, FreeWaterAttemptPhase.Confirmed),
            Entry(2, "2026-12-27", 2, FreeWaterAttemptPhase.Rejected, (int)FreeWaterRejectionCategory.ServerRejected),
            Entry(3, "2026-12-27", 3, FreeWaterAttemptPhase.Reserved),
            Entry(4, "2026-12-27", 4, FreeWaterAttemptPhase.Pending),
            Entry(5, "2026-12-27", 5, FreeWaterAttemptPhase.LockedUnknown),
            Entry(6, "2026-12-28", 6, FreeWaterAttemptPhase.Confirmed),
            Entry(7, "2026-12-29", 7, FreeWaterAttemptPhase.Rejected, (int)FreeWaterRejectionCategory.AlreadyReceived));
        Assert.True(FreeWaterAttemptRules.TryPartition(state, "2026-12-28", out var kept, out var archivable));
        Assert.Equal(new long[] { 3, 4, 5, 6, 7 }, kept!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 1, 2 }, archivable!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void partition_rejects_invalid_current_day_key_and_invalid_ledger()
    {
        var state = Ledger(Entry(1, "2026-12-27", 1, FreeWaterAttemptPhase.Confirmed));
        foreach (var bad in new string?[] { "2026-2-3", "2026-02-30", " ", " 2026-12-28", "2026-12-28 ", null })
            Assert.False(FreeWaterAttemptRules.TryPartition(state, bad, out _, out _));
        Assert.False(FreeWaterAttemptRules.TryPartition(Ledger(Entry(1, "2026-2-3", 1, FreeWaterAttemptPhase.Confirmed)), "2026-12-28", out _, out _));
        Assert.False(FreeWaterAttemptRules.TryPartition(null, "2026-12-28", out _, out _));
    }

    [Fact]
    public void merge_archive_accepts_sorted_unique_terminal_entries()
    {
        var archive = Ledger(Entry(1, "2026-12-27", 1, FreeWaterAttemptPhase.Confirmed));
        Assert.True(FreeWaterAttemptRules.TryMergeArchive(archive, new[] { Entry(2, "2026-12-27", 2, FreeWaterAttemptPhase.Rejected, (int)FreeWaterRejectionCategory.ServerRejected) }, out var merged));
        Assert.Equal(new long[] { 1, 2 }, merged!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.True(FreeWaterAttemptRules.TryMergeArchive(FreeWaterAttemptLedger.Empty, Array.Empty<FreeWaterAttemptEntry>(), out var empty));
        Assert.Empty(empty!.Entries);
    }

    [Fact]
    public void merge_archive_skips_identical_duplicate_and_rejects_conflicts()
    {
        var existing = Entry(1, "2026-12-27", 1, FreeWaterAttemptPhase.Confirmed);
        var archive = Ledger(existing);
        Assert.True(FreeWaterAttemptRules.TryMergeArchive(archive, new[] { existing }, out var merged));
        Assert.Equal(new long[] { 1 }, merged!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.False(FreeWaterAttemptRules.TryMergeArchive(archive, new[] { Entry(2, "2026-12-27", 1, FreeWaterAttemptPhase.Confirmed) }, out _)); // business-key conflict
        Assert.False(FreeWaterAttemptRules.TryMergeArchive(archive, new[] { Entry(1, "2026-12-28", 2, FreeWaterAttemptPhase.Confirmed) }, out _)); // attempt-id conflict
        Assert.False(FreeWaterAttemptRules.TryMergeArchive(archive, new[] { Entry(2, "2026-12-27", 1, FreeWaterAttemptPhase.Rejected, (int)FreeWaterRejectionCategory.ServerRejected) }, out _)); // same key different entry
        Assert.False(FreeWaterAttemptRules.TryMergeArchive(archive, null, out _));
        Assert.False(FreeWaterAttemptRules.TryMergeArchive(null, new[] { Entry(1, "2026-12-27", 1, FreeWaterAttemptPhase.Confirmed) }, out _));
    }

    [Fact]
    public void merge_archive_rejects_non_terminal_and_dirty_incoming_entries()
    {
        foreach (var phase in new[] { FreeWaterAttemptPhase.Reserved, FreeWaterAttemptPhase.Pending, FreeWaterAttemptPhase.LockedUnknown })
            Assert.False(FreeWaterAttemptRules.TryMergeArchive(FreeWaterAttemptLedger.Empty, new[] { Entry(1, "2026-12-27", 1, phase) }, out _));
        Assert.False(FreeWaterAttemptRules.TryMergeArchive(FreeWaterAttemptLedger.Empty, new[] { Entry(1, "2026-2-3", 1, FreeWaterAttemptPhase.Confirmed) }, out _));
        Assert.False(FreeWaterAttemptRules.TryMergeArchive(FreeWaterAttemptLedger.Empty, new[] { Entry(1, "2026-12-27", -1, FreeWaterAttemptPhase.Confirmed) }, out _));
        Assert.False(FreeWaterAttemptRules.TryMergeArchive(FreeWaterAttemptLedger.Empty, new[] { Entry(1, "2026-12-27", 1, FreeWaterAttemptPhase.Confirmed, 0) }, out _));
        Assert.False(FreeWaterAttemptRules.TryMergeArchive(FreeWaterAttemptLedger.Empty, new[] { Entry(1, "2026-12-27", 1, FreeWaterAttemptPhase.Rejected, 99) }, out _));
        Assert.False(FreeWaterAttemptRules.TryMergeArchive(Ledger(Entry(1, "2026-12-27", 1, FreeWaterAttemptPhase.Pending)), new[] { Entry(2, "2026-12-27", 2, FreeWaterAttemptPhase.Confirmed) }, out _));
    }

    [Fact]
    public void merge_archive_enforces_monthly_cap_500()
    {
        var fill = Enumerable.Range(1, FreeWaterAttemptRules.MaxArchivedAttemptsPerMonth - 1)
            .Select(i => Entry(i, Day(i - 1), i, FreeWaterAttemptPhase.Confirmed)).ToArray();
        var archive = Ledger(fill);
        Assert.True(FreeWaterAttemptRules.TryMergeArchive(archive, new[] { Entry(500, Day(499), 500, FreeWaterAttemptPhase.Confirmed) }, out var merged));
        Assert.Equal(FreeWaterAttemptRules.MaxArchivedAttemptsPerMonth, merged!.Entries.Length);
        Assert.False(FreeWaterAttemptRules.TryMergeArchive(merged, new[] { Entry(501, Day(500), 501, FreeWaterAttemptPhase.Confirmed) }, out _));
        var full = Ledger(Enumerable.Range(1, FreeWaterAttemptRules.MaxArchivedAttemptsPerMonth).Select(i => Entry(i, Day(i - 1), i, FreeWaterAttemptPhase.Confirmed)).ToArray());
        Assert.False(FreeWaterAttemptRules.TryMergeArchive(full, new[] { Entry(501, Day(500), 501, FreeWaterAttemptPhase.Confirmed) }, FreeWaterAttemptRules.MaxArchivedAttemptsPerMonth, out _));
        Assert.True(FreeWaterAttemptRules.TryMergeArchive(full, new[] { Entry(501, Day(500), 501, FreeWaterAttemptPhase.Confirmed) }, FreeWaterAttemptRules.MaxArchivedAttemptsPerMonth + 1, out _));
    }

    [Fact]
    public void is_valid_with_max_entries_enforces_archive_cap()
    {
        var entries = Enumerable.Range(1, FreeWaterAttemptRules.MaxArchivedAttemptsPerMonth + 1)
            .Select(i => Entry(i, Day(i - 1), i, FreeWaterAttemptPhase.Confirmed)).ToArray();
        var ledger = Ledger(entries);
        Assert.False(FreeWaterAttemptRules.IsValid(ledger, FreeWaterAttemptRules.MaxArchivedAttemptsPerMonth));
        Assert.True(FreeWaterAttemptRules.IsValid(ledger, FreeWaterAttemptRules.MaxArchivedAttemptsPerMonth + 1));
        Assert.False(FreeWaterAttemptRules.IsValid(ledger, -1));
    }

    [Fact]
    public void codec_rejects_non_canonical_day_key_files()
    {
        Assert.False(FreeWaterAttemptCodec.TryDeserialize("{\"version\":1,\"entries\":[{\"attemptId\":1,\"dayKey\":\"2026-2-3\",\"slotIndex\":0,\"sentUnixMs\":1000,\"phase\":2,\"rejection\":-1}]}", out _, out _));
        Assert.False(FreeWaterAttemptCodec.TryDeserialize("{\"version\":1,\"entries\":[{\"attemptId\":1,\"dayKey\":\"2026-02-30\",\"slotIndex\":0,\"sentUnixMs\":1000,\"phase\":2,\"rejection\":-1}]}", out _, out _));
        Assert.True(FreeWaterAttemptCodec.TryDeserialize("{\"version\":1,\"entries\":[{\"attemptId\":1,\"dayKey\":\"2026-02-03\",\"slotIndex\":0,\"sentUnixMs\":1000,\"phase\":2,\"rejection\":-1}]}", out var decoded, out _));
        Assert.Single(decoded!.Entries);
    }
}
