using System.Collections.Immutable;
using MyGardenWorld.Rules.Pearl;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class PearlHireAttemptRulesTests
{
    private static PearlHireAttemptLedger Ledger(params PearlHireAttemptEntry[] entries) =>
        new(ImmutableArray.Create(entries));

    [Fact]
    public void Reserve_accepts_first_entry_for_a_cycle()
    {
        var transition = PearlHireAttemptRules.Reserve(PearlHireAttemptLedger.Empty, 1, 10, 77);
        Assert.True(transition.Accepted);
        Assert.Equal("pearl-hire-attempt-reserved", transition.Reason);
        Assert.Equal(PearlHireAttemptPhase.Reserved, transition.State.Entries[0].Phase);
    }

    [Fact]
    public void Reserve_rejects_second_entry_for_the_same_cycle()
    {
        var first = PearlHireAttemptRules.Reserve(PearlHireAttemptLedger.Empty, 1, 10, 77);
        var second = PearlHireAttemptRules.Reserve(first.State, 2, 10, 88);
        Assert.False(second.Accepted);
        Assert.Equal("pearl-hire-attempt-cycle-already-recorded", second.Reason);
    }

    [Fact]
    public void Reserve_rejects_invalid_ids_and_non_positive_candidate()
    {
        Assert.Equal("pearl-hire-attempt-id-invalid", PearlHireAttemptRules.Reserve(PearlHireAttemptLedger.Empty, 0, 10, 77).Reason);
        Assert.Equal("pearl-hire-attempt-cycle-invalid", PearlHireAttemptRules.Reserve(PearlHireAttemptLedger.Empty, 1, 0, 77).Reason);
        Assert.Equal("pearl-hire-attempt-candidate-invalid", PearlHireAttemptRules.Reserve(PearlHireAttemptLedger.Empty, 1, 10, 0).Reason);
    }

    [Fact]
    public void MarkAttempted_then_MarkConfirmed_advances_only_from_the_right_phase()
    {
        var reserved = PearlHireAttemptRules.Reserve(PearlHireAttemptLedger.Empty, 1, 10, 77).State;
        Assert.Equal("pearl-hire-attempt-not-attempted", PearlHireAttemptRules.MarkConfirmed(reserved, 1).Reason);
        var attempted = PearlHireAttemptRules.MarkAttempted(reserved, 1);
        Assert.True(attempted.Accepted);
        Assert.Equal(PearlHireAttemptPhase.Attempted, attempted.State.Entries[0].Phase);
        var confirmed = PearlHireAttemptRules.MarkConfirmed(attempted.State, 1);
        Assert.True(confirmed.Accepted);
        Assert.Equal(PearlHireAttemptPhase.Confirmed, confirmed.State.Entries[0].Phase);
        Assert.Equal("pearl-hire-attempt-not-reserved", PearlHireAttemptRules.MarkAttempted(confirmed.State, 1).Reason);
    }

    [Fact]
    public void Lookup_reports_phase_and_unknown_for_invalid_state()
    {
        var reserved = PearlHireAttemptRules.Reserve(PearlHireAttemptLedger.Empty, 1, 10, 77).State;
        Assert.Equal(PearlHireCycleAttemptState.Reserved, PearlHireAttemptRules.Lookup(reserved, 10));
        Assert.Equal(PearlHireCycleAttemptState.None, PearlHireAttemptRules.Lookup(reserved, 11));
        Assert.Equal(PearlHireCycleAttemptState.Unknown, PearlHireAttemptRules.Lookup(null, 10));
        Assert.Equal(PearlHireCycleAttemptState.Unknown, PearlHireAttemptRules.Lookup(reserved, 0));
    }

    [Fact]
    public void IsValid_rejects_duplicate_cycles_and_out_of_order_ids()
    {
        Assert.False(PearlHireAttemptRules.IsValid(Ledger(
            new PearlHireAttemptEntry(1, 10, 77, PearlHireAttemptPhase.Reserved), new PearlHireAttemptEntry(2, 10, 88, PearlHireAttemptPhase.Reserved))));
        Assert.False(PearlHireAttemptRules.IsValid(Ledger(
            new(2, 10, 77, PearlHireAttemptPhase.Reserved), new PearlHireAttemptEntry(1, 11, 88, PearlHireAttemptPhase.Reserved))));
        Assert.True(PearlHireAttemptRules.IsValid(Ledger(new PearlHireAttemptEntry(1, 10, 77, PearlHireAttemptPhase.Reserved))));
    }

    [Fact]
    public void Codec_round_trips_a_valid_ledger()
    {
        var ledger = Ledger(
            new PearlHireAttemptEntry(1, 10, 77, PearlHireAttemptPhase.Reserved), new PearlHireAttemptEntry(2, 11, 88, PearlHireAttemptPhase.Attempted));
        var json = PearlHireAttemptCodec.Serialize(ledger);
        Assert.True(PearlHireAttemptCodec.TryDeserialize(json, out var decoded, out var error));
        Assert.Null(error);
        Assert.True(ledger.Equals(decoded));
    }

    [Fact]
    public void Codec_rejects_unknown_fields_wrong_version_and_duplicate_cycles()
    {
        Assert.False(PearlHireAttemptCodec.TryDeserialize("{\"version\":2,\"entries\":[]}", out _, out var e1));
        Assert.Equal("pearl-hire-attempt-version-unsupported", e1);
        Assert.False(PearlHireAttemptCodec.TryDeserialize("{\"version\":1,\"entries\":[],\"extra\":1}", out _, out _));
        Assert.False(PearlHireAttemptCodec.TryDeserialize(
            "{\"version\":1,\"entries\":[{\"attemptId\":1,\"cycleId\":10,\"candidateUid\":77,\"phase\":0},{\"attemptId\":2,\"cycleId\":10,\"candidateUid\":88,\"phase\":0}]}",
            out _, out var e2));
        Assert.Equal("pearl-hire-attempt-state-invalid", e2);
    }

    [Fact]
    public void reserve_rejects_smaller_unique_id_but_accepts_next_increasing()
    {
        var first = PearlHireAttemptRules.Reserve(PearlHireAttemptLedger.Empty, 5, 10, 77);
        Assert.True(first.Accepted);
        var smaller = PearlHireAttemptRules.Reserve(first.State, 2, 11, 78);
        Assert.False(smaller.Accepted); Assert.Equal("pearl-hire-attempt-id-not-increasing", smaller.Reason); Assert.True(first.State.Equals(smaller.State));
        Assert.True(PearlHireAttemptRules.Reserve(first.State, 6, 11, 78).Accepted);
    }
}
