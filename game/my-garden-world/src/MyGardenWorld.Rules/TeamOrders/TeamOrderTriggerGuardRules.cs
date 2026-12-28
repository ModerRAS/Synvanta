namespace MyGardenWorld.Rules.TeamOrders;

public sealed record TeamOrderTriggerGuardEvaluation(bool Blocked, string Reason, decimal GuardExperience, decimal RequiredSpace);

/// <summary>
/// Pure team-order trigger guard (TO-02..TO-05). Protection on blocks unconditionally; history
/// must be valid (present, positive, not corrupt). Guard experience = historical max single
/// team experience x effective multiplier (default 2, valid 0..10, at most two decimals);
/// required space = minimum protection remainder + trigger max experience + guard experience;
/// remaining upgrade experience <= required space blocks (equality blocks too).
/// </summary>
public static class TeamOrderTriggerGuardRules
{
    public const string ReasonProtectionEnabled = "team-order-trigger-protection-enabled";
    public const string ReasonHistoryInvalid = "team-order-history-invalid";
    public const string ReasonInvalidInput = "team-order-trigger-input-invalid";
    public const string ReasonInsufficientSpace = "team-order-insufficient-space";
    public const string ReasonOk = "team-order-trigger-ok";
    public const decimal DefaultMultiplier = 2m;

    public static decimal NormalizeMultiplier(double? input)
    {
        if (input is null || double.IsNaN(input.Value) || double.IsInfinity(input.Value)) return DefaultMultiplier;
        // Valid multipliers are 0..10, well inside decimal's range; reject out-of-domain
        // values before conversion so huge doubles (1e30, double.MaxValue) fall back
        // instead of throwing OverflowException on the (decimal) cast.
        if (input.Value < 0d || input.Value > 10d) return DefaultMultiplier;
        decimal d;
        try
        {
            d = (decimal)input.Value;
        }
        catch (OverflowException)
        {
            return DefaultMultiplier;
        }
        if (d < 0m || d > 10m || d != Math.Round(d, 2)) return DefaultMultiplier;
        return d;
    }

    public static TeamOrderTriggerGuardEvaluation Evaluate(
        bool triggerProtectionEnabled,
        long? remainingUpgradeExperience,
        long minimumProtectionRemainder,
        long triggerResidentMaxExperience,
        long? historyMaxSingleExperience,
        bool historyCorrupt,
        double? multiplierInput)
    {
        var multiplier = NormalizeMultiplier(multiplierInput);
        if (triggerProtectionEnabled) return new(true, ReasonProtectionEnabled, 0m, 0m);
        if (historyCorrupt || historyMaxSingleExperience is null || historyMaxSingleExperience.Value <= 0)
            return new(true, ReasonHistoryInvalid, 0m, 0m);
        if (remainingUpgradeExperience is null || remainingUpgradeExperience.Value < 0
            || minimumProtectionRemainder < 0 || triggerResidentMaxExperience < 0)
            return new(true, ReasonInvalidInput, 0m, 0m);
        var guardExperience = historyMaxSingleExperience.Value * multiplier;
        var requiredSpace = minimumProtectionRemainder + triggerResidentMaxExperience + guardExperience;
        if (remainingUpgradeExperience.Value <= requiredSpace)
            return new(true, ReasonInsufficientSpace, guardExperience, requiredSpace);
        return new(false, ReasonOk, guardExperience, requiredSpace);
    }
}

/// <summary>
/// Cold-start bypass (TO-07): all eight conditions required — protection off, no history,
/// unblocked decision, explicit user authorization, non-empty reservation id, a resident
/// finish interface, and the resident count moving exactly 49->50 or 99->100.
/// </summary>
public static class TeamOrderColdStartRules
{
    public static bool IsAuthorizedColdStart(
        bool triggerProtectionEnabled,
        bool hasHistory,
        bool decisionBlocked,
        bool userAuthorized,
        string? reservationId,
        bool isResidentFinishInterface,
        int? residentCountBefore,
        int? residentCountAfter)
    {
        if (triggerProtectionEnabled || hasHistory || decisionBlocked || !userAuthorized) return false;
        if (string.IsNullOrWhiteSpace(reservationId) || !isResidentFinishInterface) return false;
        return (residentCountBefore, residentCountAfter) is (49, 50) or (99, 100);
    }
}