using System.Collections.Immutable;
using MyGardenWorld.Rules.MaterialShop;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class MaterialShopPurchaseAttemptRulesTests
{
    private static MaterialShopPurchaseAttemptLedger Ledger(params MaterialShopPurchaseAttemptEntry[] entries) =>
        new(ImmutableArray.Create(entries));

    [Fact]
    public void reserve_pending_confirm_flow()
    {
        var reserved = MaterialShopPurchaseAttemptRules.Reserve(MaterialShopPurchaseAttemptLedger.Empty, 1, "2026-12-28", 7, 100, 100);
        Assert.True(reserved.Accepted);
        Assert.Equal(MaterialShopPurchaseAttemptPhase.Reserved, reserved.State.Entries[0].Phase);
        var pending = MaterialShopPurchaseAttemptRules.MarkPending(reserved.State, 1);
        Assert.True(pending.Accepted);
        var confirmed = MaterialShopPurchaseAttemptRules.MarkConfirmed(pending.State, 1);
        Assert.True(confirmed.Accepted);
        Assert.Equal(MaterialShopPurchaseAttemptPhase.Confirmed, confirmed.State.Entries[0].Phase);
        Assert.Equal(new long[] { 7 }, MaterialShopPurchaseAttemptRules.AttemptedShopIdsForDay(confirmed.State, "2026-12-28"));
    }

    [Fact]
    public void same_shop_same_day_blocked_next_day_allowed()
    {
        var first = MaterialShopPurchaseAttemptRules.Reserve(MaterialShopPurchaseAttemptLedger.Empty, 1, "2026-12-28", 7, 100, 100);
        Assert.True(first.Accepted);
        var dup = MaterialShopPurchaseAttemptRules.Reserve(first.State, 2, "2026-12-28", 7, 100, 200);
        Assert.False(dup.Accepted);
        Assert.Equal("material-shop-purchase-attempt-shop-day-already-attempted", dup.Reason);
        var nextDay = MaterialShopPurchaseAttemptRules.Reserve(first.State, 2, "2026-12-29", 7, 100, 200);
        Assert.True(nextDay.Accepted);
        var otherShop = MaterialShopPurchaseAttemptRules.Reserve(nextDay.State, 3, "2026-12-28", 8, 50, 300);
        Assert.True(otherShop.Accepted);
    }

    [Fact]
    public void reserve_rejects_smaller_unique_id_but_accepts_next_increasing()
    {
        var first = MaterialShopPurchaseAttemptRules.Reserve(MaterialShopPurchaseAttemptLedger.Empty, 5, "2026-12-28", 7, 100, 100);
        Assert.True(first.Accepted);
        var smaller = MaterialShopPurchaseAttemptRules.Reserve(first.State, 2, "2026-12-28", 8, 50, 200);
        Assert.False(smaller.Accepted);
        Assert.Equal("material-shop-purchase-attempt-id-not-increasing", smaller.Reason);
        Assert.True(MaterialShopPurchaseAttemptRules.IsValid(smaller.State));
        Assert.True(first.State.Equals(smaller.State));
        var next = MaterialShopPurchaseAttemptRules.Reserve(first.State, 6, "2026-12-28", 8, 50, 200);
        Assert.True(next.Accepted);
        Assert.True(MaterialShopPurchaseAttemptRules.IsValid(next.State));
        Assert.Equal(new long[] { 5, 6 }, next.State.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void lock_unknown_and_reject_block_same_day_and_validate()
    {
        var r1 = MaterialShopPurchaseAttemptRules.Reserve(MaterialShopPurchaseAttemptLedger.Empty, 1, "2026-12-28", 7, 100, 100);
        var p1 = MaterialShopPurchaseAttemptRules.MarkPending(r1.State, 1);
        var locked = MaterialShopPurchaseAttemptRules.MarkLockedUnknown(p1.State, 1);
        Assert.True(locked.Accepted);
        Assert.Equal(new long[] { 7 }, MaterialShopPurchaseAttemptRules.LockedShopIdsForDay(locked.State, "2026-12-28"));
        Assert.False(MaterialShopPurchaseAttemptRules.Reserve(locked.State, 2, "2026-12-28", 7, 100, 200).Accepted);
        var r2 = MaterialShopPurchaseAttemptRules.Reserve(locked.State, 2, "2026-12-28", 9, 50, 100);
        var p2 = MaterialShopPurchaseAttemptRules.MarkPending(r2.State, 2);
        var rejected = MaterialShopPurchaseAttemptRules.MarkRejected(p2.State, 2, MaterialShopPurchaseRejectionCategory.InsufficientGold);
        Assert.True(rejected.Accepted);
        Assert.Equal((int)MaterialShopPurchaseRejectionCategory.InsufficientGold, rejected.State.Entries[1].Rejection);
        Assert.False(MaterialShopPurchaseAttemptRules.Reserve(rejected.State, 3, "2026-12-28", 9, 50, 200).Accepted);
    }

    [Fact]
    public void invalid_inputs_and_transitions_rejected()
    {
        Assert.False(MaterialShopPurchaseAttemptRules.Reserve(MaterialShopPurchaseAttemptLedger.Empty, 0, "2026-12-28", 7, 100, 100).Accepted);
        Assert.False(MaterialShopPurchaseAttemptRules.Reserve(MaterialShopPurchaseAttemptLedger.Empty, 1, "", 7, 100, 100).Accepted);
        Assert.False(MaterialShopPurchaseAttemptRules.Reserve(MaterialShopPurchaseAttemptLedger.Empty, 1, "2026-12-28", 0, 100, 100).Accepted);
        Assert.False(MaterialShopPurchaseAttemptRules.Reserve(MaterialShopPurchaseAttemptLedger.Empty, 1, "2026-12-28", 7, 0, 100).Accepted);
        Assert.False(MaterialShopPurchaseAttemptRules.Reserve(MaterialShopPurchaseAttemptLedger.Empty, 1, "2026-12-28", 7, 100, -1).Accepted);
        var r = MaterialShopPurchaseAttemptRules.Reserve(MaterialShopPurchaseAttemptLedger.Empty, 1, "2026-12-28", 7, 100, 100);
        Assert.False(MaterialShopPurchaseAttemptRules.MarkConfirmed(r.State, 1).Accepted);
        Assert.False(MaterialShopPurchaseAttemptRules.MarkPending(r.State, 99).Accepted);
        var p = MaterialShopPurchaseAttemptRules.MarkPending(r.State, 1);
        Assert.False(MaterialShopPurchaseAttemptRules.MarkPending(p.State, 1).Accepted);
        Assert.False(MaterialShopPurchaseAttemptRules.IsValid(Ledger(new(2, "2026-12-28", 7, 100, 100, MaterialShopPurchaseAttemptPhase.Reserved, -1), new(1, "2026-12-28", 8, 100, 100, MaterialShopPurchaseAttemptPhase.Reserved, -1))));
        Assert.False(MaterialShopPurchaseAttemptRules.IsValid(Ledger(new MaterialShopPurchaseAttemptEntry(1, "2026-12-28", 7, 100, 100, MaterialShopPurchaseAttemptPhase.Reserved, 0))));
    }

    private static MaterialShopPurchaseAttemptEntry Entry(long id, string dayKey, long shopId, MaterialShopPurchaseAttemptPhase phase, int rejection = -1, long goldCost = 100) =>
        new(id, dayKey, shopId, goldCost, 100, phase, rejection);

    private static string Day(int offset) => DateOnly.FromDateTime(DateTime.ParseExact("2026-01-01", "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)).AddDays(offset).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    [Theory]
    [InlineData("2026-02-03")]
    [InlineData("2024-02-29")]
    public void is_valid_day_key_accepts_canonical(string dayKey) => Assert.True(MaterialShopPurchaseAttemptRules.IsValidDayKey(dayKey));

    [Theory]
    [InlineData("2026-2-3")]
    [InlineData("2026-02-30")]
    [InlineData("")]
    [InlineData(" 2026-02-03")]
    [InlineData("2026-02-03 ")]
    [InlineData("2026/02/03")]
    [InlineData("2026-13-01")]
    [InlineData("2026-02-03T00:00:00")]
    public void is_valid_day_key_rejects_non_canonical(string dayKey) => Assert.False(MaterialShopPurchaseAttemptRules.IsValidDayKey(dayKey));

    [Fact]
    public void is_valid_day_key_rejects_null_and_whitespace() => Assert.False(MaterialShopPurchaseAttemptRules.IsValidDayKey(null));

    [Theory]
    [InlineData("2026-12")]
    [InlineData("2024-02")]
    public void is_valid_month_key_accepts_canonical(string monthKey) => Assert.True(MaterialShopPurchaseAttemptRules.IsValidMonthKey(monthKey));

    [Theory]
    [InlineData("2026-2")]
    [InlineData("2026-13")]
    [InlineData("2026-00")]
    [InlineData(" 2026-12")]
    [InlineData("2026-12 ")]
    [InlineData("")]
    public void is_valid_month_key_rejects_non_canonical(string monthKey) => Assert.False(MaterialShopPurchaseAttemptRules.IsValidMonthKey(monthKey));

    [Fact]
    public void reserve_rejects_non_canonical_day_key() =>
        Assert.False(MaterialShopPurchaseAttemptRules.Reserve(MaterialShopPurchaseAttemptLedger.Empty, 1, "2026-2-3", 7, 100, 100).Accepted);

    [Fact]
    public void is_valid_rejects_non_canonical_day_key() =>
        Assert.False(MaterialShopPurchaseAttemptRules.IsValid(Ledger(Entry(1, "2026-2-3", 7, MaterialShopPurchaseAttemptPhase.Reserved))));

    [Fact]
    public void try_partition_archives_only_terminal_strictly_before_current_day()
    {
        var ledger = Ledger(
            Entry(1, "2026-12-27", 1, MaterialShopPurchaseAttemptPhase.Confirmed),
            Entry(2, "2026-12-27", 2, MaterialShopPurchaseAttemptPhase.Rejected, (int)MaterialShopPurchaseRejectionCategory.ServerRejected),
            Entry(3, "2026-12-28", 3, MaterialShopPurchaseAttemptPhase.Confirmed),
            Entry(4, "2026-12-26", 4, MaterialShopPurchaseAttemptPhase.Reserved),
            Entry(5, "2026-12-26", 5, MaterialShopPurchaseAttemptPhase.Pending),
            Entry(6, "2026-12-26", 6, MaterialShopPurchaseAttemptPhase.LockedUnknown),
            Entry(7, "2026-12-29", 7, MaterialShopPurchaseAttemptPhase.Confirmed));
        Assert.True(MaterialShopPurchaseAttemptRules.TryPartition(ledger, "2026-12-28", out var kept, out var archivable));
        Assert.Equal(new long[] { 1, 2 }, archivable!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 3, 4, 5, 6, 7 }, kept!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void try_partition_same_day_terminal_stays_live()
    {
        Assert.True(MaterialShopPurchaseAttemptRules.TryPartition(
            Ledger(Entry(1, "2026-12-27", 1, MaterialShopPurchaseAttemptPhase.Confirmed)), "2026-12-27", out var kept, out var archivable));
        Assert.Equal(new long[] { 1 }, kept!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Empty(archivable!.Entries);
    }

    [Fact]
    public void try_partition_rejects_invalid_inputs()
    {
        var ledger = Ledger(Entry(1, "2026-12-27", 1, MaterialShopPurchaseAttemptPhase.Confirmed));
        Assert.False(MaterialShopPurchaseAttemptRules.TryPartition(ledger, "2026-2-3", out _, out _));
        Assert.False(MaterialShopPurchaseAttemptRules.TryPartition(ledger, null, out _, out _));
        Assert.False(MaterialShopPurchaseAttemptRules.TryPartition(null, "2026-12-28", out _, out _));
        Assert.False(MaterialShopPurchaseAttemptRules.TryPartition(
            Ledger(Entry(1, "2026-2-3", 1, MaterialShopPurchaseAttemptPhase.Confirmed)), "2026-12-28", out _, out _));
    }

    [Fact]
    public void try_merge_archive_merges_sorts_and_keeps_identical_duplicates()
    {
        var existing = Ledger(Entry(2, "2026-12-27", 2, MaterialShopPurchaseAttemptPhase.Confirmed));
        var incoming = new[] { Entry(1, "2026-12-26", 1, MaterialShopPurchaseAttemptPhase.Confirmed), existing.Entries[0] };
        Assert.True(MaterialShopPurchaseAttemptRules.TryMergeArchive(existing, incoming, out var merged));
        Assert.Equal(new long[] { 1, 2 }, merged!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Theory]
    [InlineData(MaterialShopPurchaseAttemptPhase.Reserved)]
    [InlineData(MaterialShopPurchaseAttemptPhase.Pending)]
    [InlineData(MaterialShopPurchaseAttemptPhase.LockedUnknown)]
    public void try_merge_archive_rejects_non_terminal_incoming(MaterialShopPurchaseAttemptPhase phase) =>
        Assert.False(MaterialShopPurchaseAttemptRules.TryMergeArchive(MaterialShopPurchaseAttemptLedger.Empty,
            new[] { Entry(1, "2026-12-27", 1, phase) }, out _));

    [Fact]
    public void try_merge_archive_rejects_conflicts_and_dirty_existing()
    {
        var existing = Ledger(Entry(1, "2026-12-27", 1, MaterialShopPurchaseAttemptPhase.Confirmed));
        Assert.False(MaterialShopPurchaseAttemptRules.TryMergeArchive(existing,
            new[] { Entry(1, "2026-12-28", 2, MaterialShopPurchaseAttemptPhase.Confirmed) }, out _));
        Assert.False(MaterialShopPurchaseAttemptRules.TryMergeArchive(existing,
            new[] { Entry(2, "2026-12-27", 1, MaterialShopPurchaseAttemptPhase.Confirmed) }, out _));
        Assert.False(MaterialShopPurchaseAttemptRules.TryMergeArchive(existing,
            new[] { Entry(2, "2026-12-27", 1, MaterialShopPurchaseAttemptPhase.Rejected, (int)MaterialShopPurchaseRejectionCategory.ServerRejected) }, out _));
        Assert.False(MaterialShopPurchaseAttemptRules.TryMergeArchive(
            Ledger(Entry(1, "2026-12-27", 1, MaterialShopPurchaseAttemptPhase.Reserved)),
            new[] { Entry(2, "2026-12-28", 2, MaterialShopPurchaseAttemptPhase.Confirmed) }, out _));
        Assert.False(MaterialShopPurchaseAttemptRules.TryMergeArchive(MaterialShopPurchaseAttemptLedger.Empty,
            new[] { Entry(1, "2026-12-27", 1, MaterialShopPurchaseAttemptPhase.Rejected, 99) }, out _));
        Assert.False(MaterialShopPurchaseAttemptRules.TryMergeArchive(MaterialShopPurchaseAttemptLedger.Empty,
            new[] { Entry(1, "2026-12-27", 1, MaterialShopPurchaseAttemptPhase.Confirmed, 0) }, out _));
        Assert.False(MaterialShopPurchaseAttemptRules.TryMergeArchive(MaterialShopPurchaseAttemptLedger.Empty, null, out _));
        Assert.False(MaterialShopPurchaseAttemptRules.TryMergeArchive(null,
            new[] { Entry(1, "2026-12-27", 1, MaterialShopPurchaseAttemptPhase.Confirmed) }, out _));
    }

    [Fact]
    public void try_merge_archive_month_capacity_499_500_501()
    {
        var fill = Enumerable.Range(1, MaterialShopPurchaseAttemptRules.MaxArchivedAttemptsPerMonth - 1)
            .Select(i => Entry(i, Day(i - 1), i, MaterialShopPurchaseAttemptPhase.Confirmed)).ToArray();
        Assert.True(MaterialShopPurchaseAttemptRules.TryMergeArchive(
            new MaterialShopPurchaseAttemptLedger(System.Collections.Immutable.ImmutableArray.Create(fill)),
            new[] { Entry(500, Day(499), 500, MaterialShopPurchaseAttemptPhase.Confirmed) }, out var merged));
        Assert.Equal(MaterialShopPurchaseAttemptRules.MaxArchivedAttemptsPerMonth, merged!.Entries.Length);
        Assert.False(MaterialShopPurchaseAttemptRules.TryMergeArchive(merged,
            new[] { Entry(501, Day(500), 501, MaterialShopPurchaseAttemptPhase.Confirmed) }, out _));
        var full = Ledger(Enumerable.Range(1, MaterialShopPurchaseAttemptRules.MaxArchivedAttemptsPerMonth)
            .Select(i => Entry(i, Day(i - 1), i, MaterialShopPurchaseAttemptPhase.Confirmed)).ToArray());
        Assert.False(MaterialShopPurchaseAttemptRules.TryMergeArchive(full,
            new[] { Entry(501, Day(500), 501, MaterialShopPurchaseAttemptPhase.Confirmed) },
            MaterialShopPurchaseAttemptRules.MaxArchivedAttemptsPerMonth, out _));
        Assert.True(MaterialShopPurchaseAttemptRules.TryMergeArchive(full,
            new[] { Entry(501, Day(500), 501, MaterialShopPurchaseAttemptPhase.Confirmed) },
            MaterialShopPurchaseAttemptRules.MaxArchivedAttemptsPerMonth + 1, out _));
    }

    [Fact]
    public void max_archived_attempts_per_month_is_500() =>
        Assert.Equal(500, MaterialShopPurchaseAttemptRules.MaxArchivedAttemptsPerMonth);
}