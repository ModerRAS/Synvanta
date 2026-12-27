namespace MyGardenWorld.Rules.Cultivation;

public enum CultivationAttemptPhase { Idle = 0, Pending = 1, InFlight = 2, Confirmed = 3, BusinessRejected = 4, Unknown = 5 }

public enum CultivationAttemptOutcome { Confirmed = 0, BusinessRejected = 1, Unknown = 2 }

public sealed record CultivationAttemptState(CultivationChainKind Kind, int AttemptsToday, int AttemptsThisRound, long? PendingFlowerId, CultivationAttemptPhase Phase);

public sealed record CultivationAttemptTransition(bool Accepted, string Reason, CultivationAttemptState State);

/// <summary>
/// Pure one-account, one-chain attempt state. Callers keep Start and Recv states separately. Explicit round/day
/// rollovers and settlements are caller claims, not clock or authoritative receipt verification.
/// </summary>
public static class CultivationAttemptRules
{
    public static CultivationAttemptState Empty(CultivationChainKind kind) => new(kind, 0, 0, null, CultivationAttemptPhase.Idle);

    public static bool IsValid(CultivationAttemptState? state)
    {
        if (state is null || state.Kind is not (CultivationChainKind.Start or CultivationChainKind.Recv)) return false;
        if (state.AttemptsToday < 0 || state.AttemptsThisRound is < 0 or > 1 || state.AttemptsThisRound > state.AttemptsToday) return false;
        if (state.Kind == CultivationChainKind.Start && state.AttemptsToday > CultivationStartEligibilityRules.MaxPerDay) return false;
        if (state.Phase is < CultivationAttemptPhase.Idle or > CultivationAttemptPhase.Unknown) return false;
        if (state.Phase == CultivationAttemptPhase.Idle) return state.AttemptsThisRound == 0 && state.PendingFlowerId is null;
        if (state.AttemptsThisRound != 1) return false;
        return state.Phase is CultivationAttemptPhase.Pending or CultivationAttemptPhase.InFlight or CultivationAttemptPhase.Unknown
            ? state.PendingFlowerId is > 0
            : state.PendingFlowerId is null;
    }

    public static CultivationAttemptTransition Reserve(CultivationAttemptState? state, long flowerId)
    {
        if (!IsValid(state)) return Rejected(state, "cultivation-attempt-state-invalid");
        if (flowerId <= 0) return Rejected(state, "cultivation-attempt-flower-invalid");
        if (state!.Phase != CultivationAttemptPhase.Idle) return Rejected(state, "cultivation-attempt-not-idle-or-unresolved");
        if (state.Kind == CultivationChainKind.Start && state.AttemptsToday >= CultivationStartEligibilityRules.MaxPerDay) return Rejected(state, "cultivation-attempt-daily-limit");
        if (state.AttemptsToday == int.MaxValue) return Rejected(state, "cultivation-attempt-count-overflow");
        return new(true, "cultivation-attempt-reserved-in-memory", state with { AttemptsToday = state.AttemptsToday + 1, AttemptsThisRound = 1, PendingFlowerId = flowerId, Phase = CultivationAttemptPhase.Pending });
    }

    public static CultivationAttemptTransition MarkInFlight(CultivationAttemptState? state)
    {
        if (!IsValid(state)) return Rejected(state, "cultivation-attempt-state-invalid");
        if (state!.Phase != CultivationAttemptPhase.Pending) return Rejected(state, "cultivation-attempt-not-pending");
        return new(true, "cultivation-attempt-inflight", state with { Phase = CultivationAttemptPhase.InFlight });
    }

    public static CultivationAttemptTransition Settle(CultivationAttemptState? state, CultivationAttemptOutcome outcome)
    {
        if (!IsValid(state)) return Rejected(state, "cultivation-attempt-state-invalid");
        if (state!.Phase != CultivationAttemptPhase.InFlight) return Rejected(state, "cultivation-attempt-not-inflight");
        if (outcome == CultivationAttemptOutcome.Confirmed) return new(true, "cultivation-attempt-confirmed", state with { PendingFlowerId = null, Phase = CultivationAttemptPhase.Confirmed });
        if (outcome == CultivationAttemptOutcome.BusinessRejected) return new(true, "cultivation-attempt-business-rejected", state with { PendingFlowerId = null, Phase = CultivationAttemptPhase.BusinessRejected });
        if (outcome == CultivationAttemptOutcome.Unknown) return new(true, "cultivation-attempt-delivery-unknown", state with { Phase = CultivationAttemptPhase.Unknown });
        return Rejected(state, "cultivation-attempt-outcome-invalid");
    }

    public static CultivationAttemptTransition RollRound(CultivationAttemptState? state)
    {
        if (!IsValid(state)) return Rejected(state, "cultivation-attempt-state-invalid");
        if (state!.Phase is not (CultivationAttemptPhase.Idle or CultivationAttemptPhase.Confirmed or CultivationAttemptPhase.BusinessRejected) || state.PendingFlowerId is not null)
            return Rejected(state, "cultivation-attempt-unresolved-prevents-roll");
        return new(true, "cultivation-attempt-round-rolled", state with { AttemptsThisRound = 0, PendingFlowerId = null, Phase = CultivationAttemptPhase.Idle });
    }

    public static CultivationAttemptTransition RollDay(CultivationAttemptState? state)
    {
        if (!IsValid(state)) return Rejected(state, "cultivation-attempt-state-invalid");
        if (state!.Phase != CultivationAttemptPhase.Idle || state.PendingFlowerId is not null) return Rejected(state, "cultivation-attempt-not-idle-prevents-day-roll");
        return new(true, "cultivation-attempt-day-rolled", state with { AttemptsToday = 0, AttemptsThisRound = 0, PendingFlowerId = null, Phase = CultivationAttemptPhase.Idle });
    }

    private static CultivationAttemptTransition Rejected(CultivationAttemptState? state, string reason) => new(false, reason, state ?? Empty(CultivationChainKind.Start));
}
