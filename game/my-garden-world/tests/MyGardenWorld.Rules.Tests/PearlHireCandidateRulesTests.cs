using MyGardenWorld.Rules.Pearl;

namespace MyGardenWorld.Rules.Tests;

public sealed class PearlHireCandidateRulesTests
{
    private static PearlHireCandidateState State(long uid, bool hired = false, long? end = null) =>
        new(uid, hired, end);

    [Fact]
    public void Selects_first_available_in_recommendation_order()
    {
        var decision = PearlHireCandidateRules.Evaluate(
            [11, 22, 33],
            [State(11, hired: true), State(22), State(33)],
            restSeconds: 60,
            nowUnixSeconds: 1_000);
        Assert.Equal(22L, decision.SelectedUid);
        Assert.Equal(PearlHireCandidateRules.ReasonSelected, decision.Reason);
        Assert.Equal([22L, 33L], decision.AvailableUids);
        Assert.Equal([11L], decision.ExcludedUids);
    }

    [Fact]
    public void Resting_candidate_is_excluded_until_rest_elapses()
    {
        // Previous hire ended at 990; rest 60s means unavailable while now < 1050.
        var resting = PearlHireCandidateRules.Evaluate([7], [State(7, end: 990)], 60, 1_000);
        Assert.Null(resting.SelectedUid);
        Assert.Equal(PearlHireCandidateRules.ReasonNoAvailableCandidate, resting.Reason);
        Assert.Equal([7L], resting.ExcludedUids);

        var free = PearlHireCandidateRules.Evaluate([7], [State(7, end: 990)], 60, 1_050);
        Assert.Equal(7L, free.SelectedUid);
    }

    [Fact]
    public void Unknown_state_is_excluded_conservatively()
    {
        var decision = PearlHireCandidateRules.Evaluate([5, 6], [State(6)], 0, 100);
        Assert.Equal(6L, decision.SelectedUid);
        Assert.Equal([5L], decision.ExcludedUids);
    }

    [Fact]
    public void Untrusted_time_blocks_before_any_filtering()
    {
        var decision = PearlHireCandidateRules.Evaluate([5], [State(5)], 0, null);
        Assert.Null(decision.SelectedUid);
        Assert.Equal(PearlHireCandidateRules.ReasonTimeUntrusted, decision.Reason);
    }

    [Fact]
    public void Missing_recommendation_list_blocks_without_fabricating_uids()
    {
        Assert.Equal(PearlHireCandidateRules.ReasonNoRecommendations,
            PearlHireCandidateRules.Evaluate(null, [], 0, 100).Reason);
        Assert.Equal(PearlHireCandidateRules.ReasonNoRecommendations,
            PearlHireCandidateRules.Evaluate([], [], 0, 100).Reason);
    }

    [Fact]
    public void Negative_rest_or_time_is_invalid()
    {
        Assert.Equal(PearlHireCandidateRules.ReasonInvalidInput,
            PearlHireCandidateRules.Evaluate([5], [State(5)], -1, 100).Reason);
        Assert.Equal(PearlHireCandidateRules.ReasonInvalidInput,
            PearlHireCandidateRules.Evaluate([5], [State(5)], 0, -5).Reason);
    }

    [Fact]
    public void Duplicate_recommendations_are_counted_once()
    {
        var decision = PearlHireCandidateRules.Evaluate([9, 9], [State(9)], 0, 100);
        Assert.Equal(9L, decision.SelectedUid);
        Assert.Equal([9L], decision.AvailableUids);
        Assert.Empty(decision.ExcludedUids);
    }

    [Fact]
    public void Null_hire_state_element_is_invalid_without_throwing()
    {
        var decision = PearlHireCandidateRules.Evaluate([5], [null!, State(5)], 0, 100);
        Assert.Null(decision.SelectedUid);
        Assert.Equal(PearlHireCandidateRules.ReasonInvalidInput, decision.Reason);
        Assert.Empty(decision.AvailableUids);
        Assert.Empty(decision.ExcludedUids);
    }

    [Fact]
    public void Non_positive_hire_state_uid_is_invalid()
    {
        Assert.Equal(PearlHireCandidateRules.ReasonInvalidInput,
            PearlHireCandidateRules.Evaluate([5], [State(0)], 0, 100).Reason);
        Assert.Equal(PearlHireCandidateRules.ReasonInvalidInput,
            PearlHireCandidateRules.Evaluate([5], [State(-7)], 0, 100).Reason);
        // A non-positive state poisons the input even alongside a valid state.
        var decision = PearlHireCandidateRules.Evaluate([5], [State(5), State(0)], 0, 100);
        Assert.Null(decision.SelectedUid);
        Assert.Equal(PearlHireCandidateRules.ReasonInvalidInput, decision.Reason);
    }

    [Fact]
    public void Zero_and_negative_recommendations_are_invalid_and_never_selected()
    {
        var zero = PearlHireCandidateRules.Evaluate([0], [], 0, 100);
        Assert.Null(zero.SelectedUid);
        Assert.Equal(PearlHireCandidateRules.ReasonInvalidInput, zero.Reason);
        Assert.Empty(zero.AvailableUids);

        var negative = PearlHireCandidateRules.Evaluate([-7], [], 0, 100);
        Assert.Null(negative.SelectedUid);
        Assert.Equal(PearlHireCandidateRules.ReasonInvalidInput, negative.Reason);

        // A non-positive recommendation poisons the input even when a later
        // recommendation would otherwise be available.
        var mixed = PearlHireCandidateRules.Evaluate([0, 11], [State(11)], 0, 100);
        Assert.Null(mixed.SelectedUid);
        Assert.Equal(PearlHireCandidateRules.ReasonInvalidInput, mixed.Reason);
        Assert.Empty(mixed.AvailableUids);
    }

    [Fact]
    public void Conflicting_duplicate_hire_states_are_invalid_in_either_order()
    {
        var availableFirst = PearlHireCandidateRules.Evaluate(
            [9], [State(9, hired: false), State(9, hired: true)], 0, 100);
        var hiredFirst = PearlHireCandidateRules.Evaluate(
            [9], [State(9, hired: true), State(9, hired: false)], 0, 100);

        Assert.Equal(availableFirst.Reason, hiredFirst.Reason);
        Assert.Equal(PearlHireCandidateRules.ReasonInvalidInput, availableFirst.Reason);
        Assert.Equal(PearlHireCandidateRules.ReasonInvalidInput, hiredFirst.Reason);
        Assert.Null(availableFirst.SelectedUid);
        Assert.Null(hiredFirst.SelectedUid);
        Assert.Empty(availableFirst.AvailableUids);
        Assert.Empty(hiredFirst.AvailableUids);

        // Conflicting rest timestamps are likewise order-independent.
        Assert.Equal(PearlHireCandidateRules.ReasonInvalidInput,
            PearlHireCandidateRules.Evaluate([9], [State(9, end: 100), State(9, end: 200)], 0, 100).Reason);
        Assert.Equal(PearlHireCandidateRules.ReasonInvalidInput,
            PearlHireCandidateRules.Evaluate([9], [State(9, end: 200), State(9, end: 100)], 0, 100).Reason);
    }

    [Fact]
    public void Identical_duplicate_hire_states_still_select()
    {
        var decision = PearlHireCandidateRules.Evaluate([9], [State(9), State(9)], 0, 100);
        Assert.Equal(9L, decision.SelectedUid);
        Assert.Equal(PearlHireCandidateRules.ReasonSelected, decision.Reason);
        Assert.Equal([9L], decision.AvailableUids);
    }
}
