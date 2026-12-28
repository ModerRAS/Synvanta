using System.Collections.Immutable;
using MyGardenWorld.Rules.TeamOrders;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class TeamOrderPaidRenewAttemptRulesTests
{
    private static TeamOrderPaidRenewAttemptLedger Ledger(params TeamOrderPaidRenewAttemptEntry[] entries) =>
        new(ImmutableArray.Create(entries));

    private static TeamOrderPaidRenewAttemptEntry Entry(long id, string key = "c1", long cost = 100, long sent = 100, TeamOrderPaidRenewAttemptPhase phase = TeamOrderPaidRenewAttemptPhase.Reserved, int rejection = TeamOrderPaidRenewAttemptRules.NoRejection) =>
        new(id, key, cost, sent, phase, rejection);

    [Fact]
    public void reserve_pending_confirm_lifecycle()
    {
        var reserved = TeamOrderPaidRenewAttemptRules.Reserve(TeamOrderPaidRenewAttemptLedger.Empty, 1, "c1", 100, 100);
        Assert.True(reserved.Accepted);
        var pending = TeamOrderPaidRenewAttemptRules.MarkPending(reserved.State, 1);
        Assert.True(pending.Accepted);
        var confirmed = TeamOrderPaidRenewAttemptRules.MarkConfirmed(pending.State, 1);
        Assert.True(confirmed.Accepted);
        Assert.Equal(TeamOrderPaidRenewAttemptPhase.Confirmed, confirmed.State.Entries[0].Phase);
    }

    [Fact]
    public void one_attempt_per_challenge()
    {
        var first = TeamOrderPaidRenewAttemptRules.Reserve(TeamOrderPaidRenewAttemptLedger.Empty, 1, "c1", 100, 100);
        Assert.True(first.Accepted);
        var duplicate = TeamOrderPaidRenewAttemptRules.Reserve(first.State, 2, "c1", 100, 200);
        Assert.False(duplicate.Accepted);
        Assert.Equal("team-order-paid-renew-attempt-challenge-already-attempted", duplicate.Reason);
        var otherChallenge = TeamOrderPaidRenewAttemptRules.Reserve(first.State, 2, "c2", 100, 200);
        Assert.True(otherChallenge.Accepted);
    }

    [Fact]
    public void rejected_challenge_still_blocks_retry()
    {
        var reserved = TeamOrderPaidRenewAttemptRules.Reserve(TeamOrderPaidRenewAttemptLedger.Empty, 1, "c1", 100, 100);
        var pending = TeamOrderPaidRenewAttemptRules.MarkPending(reserved.State, 1);
        var rejected = TeamOrderPaidRenewAttemptRules.MarkRejected(pending.State, 1, TeamOrderPaidRenewRejectionCategory.ServerRejected);
        Assert.True(rejected.Accepted);
        Assert.False(TeamOrderPaidRenewAttemptRules.Reserve(rejected.State, 2, "c1", 100, 200).Accepted);
    }

    [Fact]
    public void unknown_result_locks_challenge()
    {
        var reserved = TeamOrderPaidRenewAttemptRules.Reserve(TeamOrderPaidRenewAttemptLedger.Empty, 1, "c1", 100, 100);
        var pending = TeamOrderPaidRenewAttemptRules.MarkPending(reserved.State, 1);
        var locked = TeamOrderPaidRenewAttemptRules.MarkLockedUnknown(pending.State, 1);
        Assert.True(locked.Accepted);
        Assert.Equal(TeamOrderPaidRenewAttemptPhase.LockedUnknown, locked.State.Entries[0].Phase);
        Assert.Single(TeamOrderPaidRenewAttemptRules.LockedChallengeKeys(locked.State), k => k == "c1");
        Assert.False(TeamOrderPaidRenewAttemptRules.Reserve(locked.State, 2, "c1", 100, 200).Accepted);
    }

    [Fact]
    public void invalid_inputs_rejected()
    {
        Assert.False(TeamOrderPaidRenewAttemptRules.Reserve(TeamOrderPaidRenewAttemptLedger.Empty, 0, "c1", 100, 100).Accepted);
        Assert.False(TeamOrderPaidRenewAttemptRules.Reserve(TeamOrderPaidRenewAttemptLedger.Empty, 1, " ", 100, 100).Accepted);
        Assert.False(TeamOrderPaidRenewAttemptRules.Reserve(TeamOrderPaidRenewAttemptLedger.Empty, 1, "c1", 0, 100).Accepted);
        Assert.False(TeamOrderPaidRenewAttemptRules.Reserve(TeamOrderPaidRenewAttemptLedger.Empty, 1, "c1", 100, -1).Accepted);
        Assert.False(TeamOrderPaidRenewAttemptRules.IsValid(Ledger(Entry(1, cost: 0))));
        Assert.False(TeamOrderPaidRenewAttemptRules.IsValid(Ledger(Entry(1, phase: TeamOrderPaidRenewAttemptPhase.Rejected, rejection: -1))));
        Assert.False(TeamOrderPaidRenewAttemptRules.IsValid(Ledger(Entry(2), Entry(1))));
    }

    [Fact]
    public void phase_transitions_require_pending()
    {
        var reserved = TeamOrderPaidRenewAttemptRules.Reserve(TeamOrderPaidRenewAttemptLedger.Empty, 1, "c1", 100, 100);
        Assert.False(TeamOrderPaidRenewAttemptRules.MarkConfirmed(reserved.State, 1).Accepted);
        Assert.False(TeamOrderPaidRenewAttemptRules.MarkLockedUnknown(reserved.State, 1).Accepted);
        Assert.False(TeamOrderPaidRenewAttemptRules.MarkRejected(reserved.State, 1, TeamOrderPaidRenewRejectionCategory.ServerRejected).Accepted);
        Assert.False(TeamOrderPaidRenewAttemptRules.MarkPending(reserved.State, 99).Accepted);
    }

    [Fact]
    public void attempted_keys_sorted_distinct()
    {
        var state = Ledger(Entry(1, "c2"), Entry(2, "c1"));
        var attempted = TeamOrderPaidRenewAttemptRules.AttemptedChallengeKeys(state);
        Assert.Equal(2, attempted.Count); Assert.Equal("c1", attempted[0]); Assert.Equal("c2", attempted[1]);
        Assert.Empty(TeamOrderPaidRenewAttemptRules.LockedChallengeKeys(state));
    }

    [Fact]
    public void reserve_rejects_smaller_unique_id_but_accepts_next_increasing()
    {
        var first = TeamOrderPaidRenewAttemptRules.Reserve(TeamOrderPaidRenewAttemptLedger.Empty, 5, "c1", 100, 100);
        Assert.True(first.Accepted);
        var smaller = TeamOrderPaidRenewAttemptRules.Reserve(first.State, 2, "c2", 100, 101);
        Assert.False(smaller.Accepted); Assert.Equal("team-order-paid-renew-attempt-id-not-increasing", smaller.Reason); Assert.True(first.State.Equals(smaller.State));
        Assert.True(TeamOrderPaidRenewAttemptRules.Reserve(first.State, 6, "c2", 100, 101).Accepted);
    }
}
