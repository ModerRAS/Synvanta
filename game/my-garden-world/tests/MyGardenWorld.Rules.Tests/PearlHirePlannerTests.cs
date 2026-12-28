using MyGardenWorld.Rules.Pearl;

namespace MyGardenWorld.Rules.Tests;

public sealed class PearlHirePlannerTests
{
    private static readonly long[] Recommendations = [11, 22, 33];

    private static PearlHirePlan Plan(
        bool enabled = true,
        int? hireItemCount = 10,
        int reserveCount = PearlHireBudgetRules.DefaultReserveCount,
        int maxHiresPerCycle = PearlHireBudgetRules.DefaultMaxHiresPerCycle,
        int hiresPlannedThisCycle = 0,
        IReadOnlyList<long>? recommendedUids = null,
        IReadOnlyList<PearlHireCandidateState>? hireStates = null,
        int restSeconds = 60,
        long? nowUnixSeconds = 1_700_000_000)
    {
        return PearlHirePlanner.Plan(
            enabled,
            hireItemCount,
            reserveCount,
            maxHiresPerCycle,
            hiresPlannedThisCycle,
            recommendedUids ?? Recommendations,
            hireStates ?? [
                new(11, false, null),
                new(22, true, null),
                new(33, false, null)],
            restSeconds,
            nowUnixSeconds);
    }

    [Fact]
    public void enabled_plans_first_available_candidate_once()
    {
        var plan = Plan();

        Assert.True(plan.Allowed);
        Assert.Equal(11L, plan.PlannedUid);
        Assert.Equal(PearlHirePlanner.ReasonAllowed, plan.Reason);
        Assert.True(plan.Budget!.Allowed);
        Assert.Equal(33L, plan.Candidate!.AvailableUids[^1]);
    }

    [Fact]
    public void disabled_blocks_without_evaluating_budget_or_candidate()
    {
        var plan = Plan(enabled: false);

        Assert.False(plan.Allowed);
        Assert.Null(plan.PlannedUid);
        Assert.Equal(PearlHirePlanner.ReasonDisabled, plan.Reason);
        Assert.Null(plan.Budget);
        Assert.Null(plan.Candidate);
    }

    [Fact]
    public void unknown_item_count_blocks_before_candidate_filter()
    {
        var plan = Plan(hireItemCount: null);

        Assert.False(plan.Allowed);
        Assert.Equal(PearlHireBudgetRules.ReasonItemCountUnknown, plan.Reason);
        Assert.NotNull(plan.Budget);
        Assert.Null(plan.Candidate);
    }

    [Fact]
    public void cycle_limit_blocks_before_candidate_filter()
    {
        var plan = Plan(hiresPlannedThisCycle: PearlHireBudgetRules.DefaultMaxHiresPerCycle);

        Assert.False(plan.Allowed);
        Assert.Equal(PearlHireBudgetRules.ReasonCycleLimitReached, plan.Reason);
        Assert.Null(plan.Candidate);
    }

    [Fact]
    public void all_candidates_hired_blocks_with_budget_present()
    {
        var plan = Plan(hireStates: [
            new(11, true, null),
            new(22, true, null),
            new(33, true, null)]);

        Assert.False(plan.Allowed);
        Assert.Null(plan.PlannedUid);
        Assert.Equal(PearlHireCandidateRules.ReasonNoAvailableCandidate, plan.Reason);
        Assert.True(plan.Budget!.Allowed);
        Assert.NotNull(plan.Candidate);
    }

    [Fact]
    public void missing_recommendations_blocks_after_budget()
    {
        var plan = Plan(recommendedUids: []);

        Assert.False(plan.Allowed);
        Assert.Equal(PearlHireCandidateRules.ReasonNoRecommendations, plan.Reason);
        Assert.True(plan.Budget!.Allowed);
    }

    [Fact]
    public void untrusted_time_blocks_after_budget()
    {
        var plan = Plan(nowUnixSeconds: null);

        Assert.False(plan.Allowed);
        Assert.Equal(PearlHireCandidateRules.ReasonTimeUntrusted, plan.Reason);
        Assert.True(plan.Budget!.Allowed);
    }

    [Fact]
    public void zero_recommendation_never_plans_an_invalid_uid()
    {
        var plan = Plan(recommendedUids: [0], hireStates: []);

        Assert.False(plan.Allowed);
        Assert.Null(plan.PlannedUid);
        Assert.Equal(PearlHireCandidateRules.ReasonInvalidInput, plan.Reason);
        Assert.True(plan.Budget!.Allowed);
        Assert.NotNull(plan.Candidate);
        Assert.Null(plan.Candidate!.SelectedUid);
    }

    [Fact]
    public void negative_recommendation_never_plans_an_invalid_uid()
    {
        var plan = Plan(recommendedUids: [-7], hireStates: []);

        Assert.False(plan.Allowed);
        Assert.Null(plan.PlannedUid);
        Assert.Equal(PearlHireCandidateRules.ReasonInvalidInput, plan.Reason);
        Assert.NotNull(plan.Candidate);
        Assert.Null(plan.Candidate!.SelectedUid);
    }

    [Fact]
    public void null_hire_state_never_plans()
    {
        var plan = Plan(recommendedUids: [11], hireStates: [null!]);

        Assert.False(plan.Allowed);
        Assert.Null(plan.PlannedUid);
        Assert.Equal(PearlHireCandidateRules.ReasonInvalidInput, plan.Reason);
        Assert.NotNull(plan.Candidate);
        Assert.Null(plan.Candidate!.SelectedUid);
    }

    [Fact]
    public void conflicting_duplicate_hire_states_never_plan_in_either_order()
    {
        var availableFirst = Plan(recommendedUids: [9], hireStates: [
            new(9, false, null), new(9, true, null)]);
        var hiredFirst = Plan(recommendedUids: [9], hireStates: [
            new(9, true, null), new(9, false, null)]);

        Assert.Equal(availableFirst.Reason, hiredFirst.Reason);
        Assert.False(availableFirst.Allowed);
        Assert.False(hiredFirst.Allowed);
        Assert.Null(availableFirst.PlannedUid);
        Assert.Null(hiredFirst.PlannedUid);
        Assert.Equal(PearlHireCandidateRules.ReasonInvalidInput, availableFirst.Reason);
    }
}
