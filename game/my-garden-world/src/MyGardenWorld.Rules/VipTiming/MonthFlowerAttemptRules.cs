namespace MyGardenWorld.Rules.VipTiming;

public enum MonthFlowerPendingPhase { None = 0, Pending = 1, InFlight = 2, Unknown = 3 }

public enum MonthFlowerAttemptOutcome { Confirmed = 0, BusinessRejected = 1, Unknown = 2 }

public sealed record MonthFlowerAttemptState(int AttemptsThisCycle, long? ConfirmedFlowerId, long? PendingFlowerId, MonthFlowerPendingPhase PendingPhase);

public sealed record MonthFlowerAttemptTransition(bool Accepted, string Reason, MonthFlowerAttemptState State);

/// <summary>
/// Pure single-cycle attempt state. A reservation is not permission to send and no evidence is classified here.
/// Persistence, fresh authoritative confirmation and sending remain absent.
/// </summary>
public static class MonthFlowerAttemptRules
{
    public static readonly MonthFlowerAttemptState Empty = new(0, null, null, MonthFlowerPendingPhase.None);

    public static bool IsValid(MonthFlowerAttemptState? state)
    {
        if (state is null || state.AttemptsThisCycle is < 0 or > 1 || state.ConfirmedFlowerId is <= 0) return false;
        if (state.ConfirmedFlowerId is not null && state.AttemptsThisCycle != 1) return false;
        if (state.PendingFlowerId is null) return state.PendingPhase == MonthFlowerPendingPhase.None;
        return state.PendingFlowerId > 0 && state.AttemptsThisCycle == 1
            && state.PendingPhase is MonthFlowerPendingPhase.Pending or MonthFlowerPendingPhase.InFlight or MonthFlowerPendingPhase.Unknown;
    }

    public static MonthFlowerAttemptTransition Reserve(MonthFlowerAttemptState? state, long flowerId)
    {
        if (state is null || !IsValid(state)) return Rejected(state, "month-flower-attempt-state-invalid");
        if (flowerId <= 0) return Rejected(state, "month-flower-attempt-flower-invalid");
        if (state.PendingPhase != MonthFlowerPendingPhase.None) return Rejected(state, "month-flower-attempt-pending-blocks");
        if (state.ConfirmedFlowerId == flowerId) return Rejected(state, "month-flower-attempt-already-confirmed-current");
        if (state.AttemptsThisCycle != 0) return Rejected(state, "month-flower-attempt-cycle-limit");
        return new(true, "month-flower-attempt-reserved-in-memory", state with { AttemptsThisCycle = 1, PendingFlowerId = flowerId, PendingPhase = MonthFlowerPendingPhase.Pending });
    }

    public static MonthFlowerAttemptTransition MarkInFlight(MonthFlowerAttemptState? state)
    {
        if (state is null || !IsValid(state)) return Rejected(state, "month-flower-attempt-state-invalid");
        if (state.PendingPhase != MonthFlowerPendingPhase.Pending || state.PendingFlowerId is null) return Rejected(state, "month-flower-attempt-not-pending");
        return new(true, "month-flower-attempt-inflight", state with { PendingPhase = MonthFlowerPendingPhase.InFlight });
    }

    public static MonthFlowerAttemptTransition Settle(MonthFlowerAttemptState? state, MonthFlowerAttemptOutcome outcome)
    {
        if (state is null || !IsValid(state)) return Rejected(state, "month-flower-attempt-state-invalid");
        if (state.PendingPhase != MonthFlowerPendingPhase.InFlight || state.PendingFlowerId is null) return Rejected(state, "month-flower-attempt-not-inflight");
        if (outcome == MonthFlowerAttemptOutcome.Confirmed)
            return new(true, "month-flower-attempt-confirmed", state with { ConfirmedFlowerId = state.PendingFlowerId, PendingFlowerId = null, PendingPhase = MonthFlowerPendingPhase.None });
        if (outcome == MonthFlowerAttemptOutcome.BusinessRejected)
            return new(true, "month-flower-attempt-business-rejected", state with { PendingFlowerId = null, PendingPhase = MonthFlowerPendingPhase.None });
        if (outcome == MonthFlowerAttemptOutcome.Unknown)
            return new(true, "month-flower-attempt-delivery-unknown", state with { PendingPhase = MonthFlowerPendingPhase.Unknown });
        return Rejected(state, "month-flower-attempt-outcome-invalid");
    }

    public static MonthFlowerAttemptTransition RollToNextCycle(MonthFlowerAttemptState? state)
    {
        if (state is null || !IsValid(state)) return Rejected(state, "month-flower-attempt-state-invalid");
        if (state.PendingPhase != MonthFlowerPendingPhase.None || state.PendingFlowerId is not null) return Rejected(state, "month-flower-attempt-pending-prevents-roll");
        return new(true, "month-flower-attempt-cycle-rolled", Empty);
    }

    private static MonthFlowerAttemptTransition Rejected(MonthFlowerAttemptState? state, string reason) => new(false, reason, state ?? Empty);
}
