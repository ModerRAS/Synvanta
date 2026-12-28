namespace MyGardenWorld.Rules.Pearl;

/// <summary>
/// Pure hire-budget gate for the pearl hire line. It decides only whether one hire may be planned;
/// it never reads a snapshot, sends a request, or deducts hire items locally.
/// </summary>
public sealed record PearlHireBudgetDecision(
    bool Allowed,
    string Reason,
    int? RemainingHiresThisCycle,
    int? HireItemCountAboveReserve);

public static class PearlHireBudgetRules
{
    public const int DefaultReserveCount = 5;
    public const int DefaultMaxHiresPerCycle = 4;

    public const string ReasonInvalidInput = "pearl-hire-budget-invalid-input";
    public const string ReasonItemCountUnknown = "pearl-hire-item-count-unknown";
    public const string ReasonBelowReserve = "pearl-hire-item-count-below-reserve";
    public const string ReasonCycleLimitReached = "pearl-hire-cycle-limit-reached";
    public const string ReasonAllowed = "pearl-hire-budget-allowed";

    public static PearlHireBudgetDecision Evaluate(
        int? hireItemCount,
        int reserveCount,
        int maxHiresPerCycle,
        int hiresPlannedThisCycle)
    {
        if (reserveCount < 0 || maxHiresPerCycle < 0 || hiresPlannedThisCycle < 0
            || hiresPlannedThisCycle > maxHiresPerCycle)
        {
            return new(false, ReasonInvalidInput, null, null);
        }

        if (hireItemCount is null)
        {
            return new(false, ReasonItemCountUnknown, null, null);
        }

        if (hireItemCount.Value <= reserveCount)
        {
            return new(false, ReasonBelowReserve, null, null);
        }

        if (hiresPlannedThisCycle >= maxHiresPerCycle)
        {
            return new(false, ReasonCycleLimitReached, null, null);
        }

        return new(
            true,
            ReasonAllowed,
            maxHiresPerCycle - hiresPlannedThisCycle,
            hireItemCount.Value - reserveCount);
    }
}
