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
        for (var i = 1; i <= PearlDailyFreeAttemptRules.MaxKeptAttempts; i++)
        {
            var t = PearlDailyFreeAttemptRules.Reserve(state, i, "2026-12-28-" + i.ToString(System.Globalization.CultureInfo.InvariantCulture), 1000);
            Assert.True(t.Accepted); state = t.State!;
        }
        Assert.Equal("pearl-daily-free-attempt-ledger-full", PearlDailyFreeAttemptRules.Reserve(state, PearlDailyFreeAttemptRules.MaxKeptAttempts + 1, "2026-12-29", 1000).Reason);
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
        for (var i = 1; i <= PearlDailyFreeAttemptRules.MaxKeptAttempts + 1; i++)
            builder.Add(new PearlDailyFreeAttemptEntry(i, "day-" + i.ToString(System.Globalization.CultureInfo.InvariantCulture), 1000, PearlDailyFreeAttemptPhase.Confirmed, -1));
        Assert.False(PearlDailyFreeAttemptRules.IsValid(new PearlDailyFreeAttemptLedger(builder.ToImmutable())));
    }
}
