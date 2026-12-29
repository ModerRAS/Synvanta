using System.Collections.Immutable;
using MyGardenWorld.Rules.BenefitBox;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class BenefitBoxDrawAttemptRulesTests
{
    private static BenefitBoxDrawAttemptLedger Ledger(params BenefitBoxDrawAttemptEntry[] entries) => new(entries.ToImmutableArray());

    [Fact]
    public void reserve_then_full_lifecycle_confirms()
    {
        var reserved = BenefitBoxDrawAttemptRules.Reserve(BenefitBoxDrawAttemptLedger.Empty, 1, "2026-12-28", 1, 1000);
        Assert.True(reserved.Accepted);
        var pending = BenefitBoxDrawAttemptRules.MarkPending(reserved.State, 1);
        Assert.True(pending.Accepted);
        var confirmed = BenefitBoxDrawAttemptRules.MarkConfirmed(pending.State, 1);
        Assert.True(confirmed.Accepted);
        Assert.Equal(BenefitBoxDrawAttemptPhase.Confirmed, confirmed.State!.Entries[0].Phase);
    }

    [Fact]
    public void duplicate_draw_day_rejected_but_other_draw_allowed()
    {
        var first = BenefitBoxDrawAttemptRules.Reserve(BenefitBoxDrawAttemptLedger.Empty, 1, "2026-12-28", 1, 1000);
        Assert.Equal("benefit-box-draw-attempt-draw-day-already-attempted", BenefitBoxDrawAttemptRules.Reserve(first.State, 2, "2026-12-28", 1, 1001).Reason);
        Assert.True(BenefitBoxDrawAttemptRules.Reserve(first.State, 2, "2026-12-28", 2, 1001).Accepted);
        Assert.True(BenefitBoxDrawAttemptRules.Reserve(first.State, 3, "2026-12-29", 1, 1001).Accepted);
    }

    [Fact]
    public void phase_order_and_rejection_category_enforced()
    {
        var reserved = BenefitBoxDrawAttemptRules.Reserve(BenefitBoxDrawAttemptLedger.Empty, 1, "2026-12-28", 1, 1000);
        Assert.Equal("benefit-box-draw-attempt-not-pending", BenefitBoxDrawAttemptRules.MarkConfirmed(reserved.State, 1).Reason);
        Assert.Equal("benefit-box-draw-attempt-not-pending", BenefitBoxDrawAttemptRules.MarkRejected(reserved.State, 1, BenefitBoxDrawRejectionCategory.ServerRejected).Reason);
        var pending = BenefitBoxDrawAttemptRules.MarkPending(reserved.State, 1);
        var rejected = BenefitBoxDrawAttemptRules.MarkRejected(pending.State, 1, BenefitBoxDrawRejectionCategory.ExperienceGuard);
        Assert.True(rejected.Accepted);
        Assert.Equal((int)BenefitBoxDrawRejectionCategory.ExperienceGuard, rejected.State!.Entries[0].Rejection);
        Assert.Equal("benefit-box-draw-attempt-not-pending", BenefitBoxDrawAttemptRules.MarkConfirmed(rejected.State, 1).Reason);
    }

    [Fact]
    public void attempted_draw_nos_for_day_sorted_and_deduped()
    {
        var first = BenefitBoxDrawAttemptRules.Reserve(BenefitBoxDrawAttemptLedger.Empty, 1, "2026-12-28", 3, 1000);
        var second = BenefitBoxDrawAttemptRules.Reserve(first.State, 2, "2026-12-28", 1, 1000);
        var attempted = BenefitBoxDrawAttemptRules.AttemptedDrawNosForDay(second.State, "2026-12-28");
        Assert.Equal(new long[] { 1, 3 }, attempted.ToArray());
        Assert.Empty(BenefitBoxDrawAttemptRules.AttemptedDrawNosForDay(second.State, "2026-12-29"));
    }

    private static BenefitBoxDrawAttemptEntry Entry(long attemptId, string dayKey, long drawNo, BenefitBoxDrawAttemptPhase phase, int rejection = -1) =>
        new(attemptId, dayKey, drawNo, 1000 + attemptId, phase, rejection);

    [Fact]
    public void try_partition_archives_only_prior_day_confirmed()
    {
        var ledger = Ledger(
            Entry(1, "2026-12-27", 1, BenefitBoxDrawAttemptPhase.Confirmed),
            Entry(2, "2026-12-28", 1, BenefitBoxDrawAttemptPhase.Confirmed),
            Entry(3, "2026-12-27", 2, BenefitBoxDrawAttemptPhase.Reserved),
            Entry(4, "2026-12-27", 3, BenefitBoxDrawAttemptPhase.Pending),
            Entry(5, "2026-12-27", 4, BenefitBoxDrawAttemptPhase.LockedUnknown),
            Entry(6, "2026-12-27", 5, BenefitBoxDrawAttemptPhase.Rejected, (int)BenefitBoxDrawRejectionCategory.ServerRejected));

        Assert.True(BenefitBoxDrawAttemptRules.TryPartition(ledger, "2026-12-28", out var kept, out var archivable));
        Assert.Equal(new long[] { 1 }, archivable!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 2, 3, 4, 5, 6 }, kept!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void try_partition_rejects_blank_day_key_and_null_ledger()
    {
        var ledger = Ledger(Entry(1, "2026-12-27", 1, BenefitBoxDrawAttemptPhase.Confirmed));
        Assert.False(BenefitBoxDrawAttemptRules.TryPartition(ledger, " ", out _, out _));
        Assert.False(BenefitBoxDrawAttemptRules.TryPartition(null, "2026-12-28", out _, out _));
        Assert.False(BenefitBoxDrawAttemptRules.TryPartition(BenefitBoxDrawAttemptLedger.Empty, null, out _, out _));
    }

    [Fact]
    public void try_merge_archive_merges_and_is_idempotent_for_identical_duplicate()
    {
        var existing = Entry(1, "2026-12-27", 1, BenefitBoxDrawAttemptPhase.Confirmed);
        var incoming = Entry(2, "2026-12-26", 1, BenefitBoxDrawAttemptPhase.Confirmed);

        Assert.True(BenefitBoxDrawAttemptRules.TryMergeArchive(Ledger(existing), new[] { incoming }, out var merged));
        Assert.Equal(new long[] { 1, 2 }, merged!.Entries.Select(e => e.AttemptId).ToArray());

        Assert.True(BenefitBoxDrawAttemptRules.TryMergeArchive(merged, new[] { incoming }, out var retry));
        Assert.Equal(2, retry!.Entries.Length);
    }

    [Fact]
    public void try_merge_archive_rejects_conflicting_key_and_invalid_inputs()
    {
        var existing = Entry(1, "2026-12-27", 1, BenefitBoxDrawAttemptPhase.Confirmed);
        var conflicting = Entry(2, "2026-12-27", 1, BenefitBoxDrawAttemptPhase.LockedUnknown);

        Assert.False(BenefitBoxDrawAttemptRules.TryMergeArchive(Ledger(existing), new[] { conflicting }, out _));
        Assert.False(BenefitBoxDrawAttemptRules.TryMergeArchive(Ledger(existing), null, out _));
        Assert.False(BenefitBoxDrawAttemptRules.TryMergeArchive(null, new[] { Entry(2, "2026-12-26", 1, BenefitBoxDrawAttemptPhase.Confirmed) }, out _));
        Assert.False(BenefitBoxDrawAttemptRules.TryMergeArchive(BenefitBoxDrawAttemptLedger.Empty, new[] { Entry(0, "2026-12-26", 1, BenefitBoxDrawAttemptPhase.Confirmed) }, out _));
    }

    [Fact]
    public void try_merge_archive_rejects_merge_over_entry_cap()
    {
        var entries = Enumerable.Range(1, BenefitBoxDrawAttemptRules.MaxKeptAttempts)
            .Select(i => Entry(i, "2026-12-27", i, BenefitBoxDrawAttemptPhase.Confirmed)).ToArray();
        Assert.False(BenefitBoxDrawAttemptRules.TryMergeArchive(
            Ledger(entries), new[] { Entry(BenefitBoxDrawAttemptRules.MaxKeptAttempts + 1L, "2026-12-26", 1, BenefitBoxDrawAttemptPhase.Confirmed) }, out _));
    }

    [Fact]
    public void reserve_rejects_smaller_unique_id_but_accepts_next_increasing()
    {
        var first = BenefitBoxDrawAttemptRules.Reserve(BenefitBoxDrawAttemptLedger.Empty, 5, "2026-12-28", 1, 1000);
        Assert.True(first.Accepted);
        var smaller = BenefitBoxDrawAttemptRules.Reserve(first.State, 2, "2026-12-28", 2, 1001);
        Assert.False(smaller.Accepted); Assert.Equal("benefit-box-draw-attempt-id-not-increasing", smaller.Reason); Assert.Null(smaller.State);
        Assert.True(BenefitBoxDrawAttemptRules.Reserve(first.State, 6, "2026-12-28", 2, 1001).Accepted);
    }

    [Theory]
    [InlineData(BenefitBoxDrawAttemptPhase.Reserved)]
    [InlineData(BenefitBoxDrawAttemptPhase.Pending)]
    [InlineData(BenefitBoxDrawAttemptPhase.LockedUnknown)]
    [InlineData(BenefitBoxDrawAttemptPhase.Rejected)]
    public void try_merge_archive_rejects_non_confirmed_incoming(BenefitBoxDrawAttemptPhase phase)
    {
        var rejection = phase == BenefitBoxDrawAttemptPhase.Rejected ? (int)BenefitBoxDrawRejectionCategory.ServerRejected : -1;
        var incoming = Entry(2, "2026-12-26", 1, phase, rejection);
        Assert.False(BenefitBoxDrawAttemptRules.TryMergeArchive(BenefitBoxDrawAttemptLedger.Empty, new[] { incoming }, out _));
    }

    [Fact]
    public void try_merge_archive_rejects_non_confirmed_existing_archive()
    {
        var existing = Ledger(Entry(1, "2026-12-27", 1, BenefitBoxDrawAttemptPhase.Pending));
        Assert.False(BenefitBoxDrawAttemptRules.TryMergeArchive(existing,
            new[] { Entry(2, "2026-12-26", 1, BenefitBoxDrawAttemptPhase.Confirmed) }, out _));
    }

    [Fact]
    public void try_merge_archive_rejects_duplicate_attempt_id_with_different_key()
    {
        var existing = Ledger(Entry(1, "2026-12-27", 1, BenefitBoxDrawAttemptPhase.Confirmed));
        Assert.False(BenefitBoxDrawAttemptRules.TryMergeArchive(existing,
            new[] { Entry(1, "2026-12-26", 2, BenefitBoxDrawAttemptPhase.Confirmed) }, out _));
    }

    [Fact]
    public void try_merge_archive_monthly_cap_is_independent_of_live_cap()
    {
        var entries = Enumerable.Range(1, BenefitBoxDrawAttemptRules.MaxArchivedAttemptsPerMonth)
            .Select(i => Entry(i, "2026-12-27", i, BenefitBoxDrawAttemptPhase.Confirmed)).ToArray();
        Assert.False(BenefitBoxDrawAttemptRules.TryMergeArchive(Ledger(entries),
            new[] { Entry(BenefitBoxDrawAttemptRules.MaxArchivedAttemptsPerMonth + 1L, "2026-12-26", 1, BenefitBoxDrawAttemptPhase.Confirmed) },
            BenefitBoxDrawAttemptRules.MaxArchivedAttemptsPerMonth, out _));
        // The same single-entry merge fits under a larger explicit cap.
        Assert.True(BenefitBoxDrawAttemptRules.TryMergeArchive(Ledger(entries),
            new[] { Entry(BenefitBoxDrawAttemptRules.MaxArchivedAttemptsPerMonth + 1L, "2026-12-26", 1, BenefitBoxDrawAttemptPhase.Confirmed) },
            BenefitBoxDrawAttemptRules.MaxArchivedAttemptsPerMonth + 1, out _));
    }

    [Theory]
    [InlineData("2026-13-01")]
    [InlineData("2026-02-30")]
    [InlineData("2026-1-1")]
    [InlineData("2026/12/28")]
    [InlineData("2026-12-28 ")]
    public void day_key_must_be_yyyy_mm_dd(string dayKey)
    {
        Assert.False(BenefitBoxDrawAttemptRules.IsValidDayKey(dayKey));
        Assert.False(BenefitBoxDrawAttemptRules.Reserve(BenefitBoxDrawAttemptLedger.Empty, 1, dayKey, 1, 1000).Accepted);
        Assert.False(BenefitBoxDrawAttemptRules.TryPartition(BenefitBoxDrawAttemptLedger.Empty, dayKey, out _, out _));
    }

    [Fact]
    public void day_key_valid_examples()
    {
        Assert.True(BenefitBoxDrawAttemptRules.IsValidDayKey("2026-12-28"));
        Assert.True(BenefitBoxDrawAttemptRules.IsValidDayKey("2024-02-29"));
        Assert.False(BenefitBoxDrawAttemptRules.IsValidDayKey("2026-02-29"));
    }
}
