namespace MyGardenWorld.Rules.Pearl;

/// <summary>
/// Pure one-hire planner for the pearl hire line. It serializes the hire-budget gate and the
/// hire-candidate filter under an explicit enable switch and plans at most one hire; it never
/// fetches a recommendation list, sends a request, or deducts hire items locally.
/// </summary>
public sealed record PearlHirePlan(
    bool Allowed,
    long? PlannedUid,
    string Reason,
    PearlHireBudgetDecision? Budget,
    PearlHireCandidateDecision? Candidate);

public static class PearlHirePlanner
{
    public const string ReasonDisabled = "pearl-hire-disabled";
    public const string ReasonAllowed = "pearl-hire-plan-allowed";

    public static PearlHirePlan Plan(
        bool enabled,
        int? hireItemCount,
        int reserveCount,
        int maxHiresPerCycle,
        int hiresPlannedThisCycle,
        IReadOnlyList<long>? recommendedUids,
        IReadOnlyList<PearlHireCandidateState>? hireStates,
        int restSeconds,
        long? nowUnixSeconds)
    {
        if (!enabled)
        {
            return new(false, null, ReasonDisabled, null, null);
        }

        var budget = PearlHireBudgetRules.Evaluate(
            hireItemCount, reserveCount, maxHiresPerCycle, hiresPlannedThisCycle);
        if (!budget.Allowed)
        {
            return new(false, null, budget.Reason, budget, null);
        }

        var candidate = PearlHireCandidateRules.Evaluate(
            recommendedUids, hireStates, restSeconds, nowUnixSeconds);
        // Defense in depth: never plan a non-positive UID, matching
        // PearlHireAttemptRules, even if the candidate filter changes.
        if (candidate.SelectedUid is not > 0)
        {
            return new(false, null, candidate.Reason, budget, candidate);
        }

        return new(true, candidate.SelectedUid, ReasonAllowed, budget, candidate);
    }
}
