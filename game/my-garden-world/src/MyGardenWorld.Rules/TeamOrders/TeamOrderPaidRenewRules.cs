namespace MyGardenWorld.Rules.TeamOrders;

public sealed record TeamOrderRenewEligibility(bool CanAttempt, string Reason);

public enum TeamOrderRenewConfirmation
{
    Confirmed = 0,
    Indeterminate = 1,
    Failed = 2,
}

/// <summary>
/// Pure paid-renew gates (TO-09..TO-13). Protection on blocks; guard blocked, already
/// attempted, external stop, non-positive remaining paid count, non-positive cost or
/// insufficient balance all block. Confirmation needs server status 2 or 3 plus either
/// a remaining-count decrease or an exact cost balance decrease. All observed counts and
/// balances must be non-negative; negative observations are indeterminate. Balance evidence
/// uses overflow-safe exact subtraction. Unknown locks, never retries.
/// </summary>
public static class TeamOrderPaidRenewRules
{
    public const string ReasonProtectionEnabled = "team-order-paid-renew-protection-enabled";
    public const string ReasonGuardBlocked = "team-order-paid-renew-guard-blocked";
    public const string ReasonAlreadyAttempted = "team-order-paid-renew-already-attempted";
    public const string ReasonExternalStop = "team-order-paid-renew-external-stop";
    public const string ReasonNoRemaining = "team-order-paid-renew-no-remaining";
    public const string ReasonInvalidCost = "team-order-paid-renew-invalid-cost";
    public const string ReasonInsufficientBalance = "team-order-paid-renew-insufficient-balance";
    public const string ReasonOk = "team-order-paid-renew-ok";

    public static TeamOrderRenewEligibility EvaluateEligibility(
        bool paidRenewProtectionEnabled,
        bool guardBlocked,
        bool alreadyAttempted,
        bool externalStop,
        int? remainingPaidCount,
        long? costYuanbao,
        long? yuanbaoBalance)
    {
        if (paidRenewProtectionEnabled) return new(false, ReasonProtectionEnabled);
        if (guardBlocked) return new(false, ReasonGuardBlocked);
        if (alreadyAttempted) return new(false, ReasonAlreadyAttempted);
        if (externalStop) return new(false, ReasonExternalStop);
        if (remainingPaidCount is null || remainingPaidCount.Value <= 0) return new(false, ReasonNoRemaining);
        if (costYuanbao is null || costYuanbao.Value <= 0) return new(false, ReasonInvalidCost);
        if (yuanbaoBalance is null || yuanbaoBalance.Value < 0 || yuanbaoBalance.Value < costYuanbao.Value)
            return new(false, ReasonInsufficientBalance);
        return new(true, ReasonOk);
    }

    public static TeamOrderRenewConfirmation EvaluateConfirmation(
        bool serverRejected,
        int? statusAfter,
        int? remainingBefore,
        int? remainingAfter,
        long? balanceBefore,
        long? balanceAfter,
        long costYuanbao)
    {
        if (serverRejected) return TeamOrderRenewConfirmation.Failed;
        if (statusAfter is not (2 or 3) || costYuanbao <= 0) return TeamOrderRenewConfirmation.Indeterminate;
        if (remainingBefore is < 0 || remainingAfter is < 0 || balanceBefore is < 0 || balanceAfter is < 0)
            return TeamOrderRenewConfirmation.Indeterminate;
        var countDecreased = remainingBefore is not null && remainingAfter is not null && remainingAfter.Value < remainingBefore.Value;
        var balanceExact = balanceBefore is not null && balanceAfter is not null && balanceBefore.Value >= costYuanbao && balanceBefore.Value - costYuanbao == balanceAfter.Value;
        return countDecreased || balanceExact ? TeamOrderRenewConfirmation.Confirmed : TeamOrderRenewConfirmation.Indeterminate;
    }

    /// <summary>Unknown results lock the attempt; confirmed renewals reset for a new challenge.</summary>
    public static string AttemptState(bool attempted, bool confirmed, bool unknownResult)
    {
        if (unknownResult) return "locked-unconfirmed";
        if (confirmed) return "confirmed-reset";
        if (attempted) return "attempted-no-retry";
        return "not-attempted";
    }
}
