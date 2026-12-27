namespace MyGardenWorld.Rules.PalaceOrders;

public enum MainTaskRewardRoundPhase { Ready = 0, Pending = 1, InFlight = 2, Unknown = 3 }

public enum MainTaskRewardRoundOutcome { Confirmed = 0, BusinessRejected = 1, Unknown = 2 }

public sealed record MainTaskRewardRoundState(int AttemptsStarted, long? ActiveTaskId, MainTaskRewardRoundPhase Phase);

public sealed record MainTaskRewardRoundTransition(bool Accepted, string Reason, MainTaskRewardRoundState State);

/// <summary>
/// Pure in-memory main-task reward round budget with a default limit of ten attempted claims. Already-claimed or
/// task-specific pending idempotence beyond the active task relies on the eligibility ledger and future persistence.
/// </summary>
public static class MainTaskRewardRoundRules
{
    public const int DefaultMaxClaimsPerRound = 10;
    public static readonly MainTaskRewardRoundState Empty = new(0, null, MainTaskRewardRoundPhase.Ready);

    public static bool IsValid(MainTaskRewardRoundState? state)
    {
        if (state is null || state.AttemptsStarted is < 0 or > DefaultMaxClaimsPerRound || state.Phase is < MainTaskRewardRoundPhase.Ready or > MainTaskRewardRoundPhase.Unknown) return false;
        return state.Phase == MainTaskRewardRoundPhase.Ready ? state.ActiveTaskId is null : state.AttemptsStarted > 0 && state.ActiveTaskId is > 0;
    }

    public static MainTaskRewardRoundTransition Reserve(MainTaskRewardRoundState? state, long taskId)
    {
        if (!IsValid(state)) return Rejected(state, "main-task-round-state-invalid");
        if (taskId <= 0) return Rejected(state, "main-task-round-task-invalid");
        if (state!.Phase != MainTaskRewardRoundPhase.Ready) return Rejected(state, "main-task-round-pending-or-unknown-blocks");
        if (state.AttemptsStarted >= DefaultMaxClaimsPerRound) return Rejected(state, "main-task-round-limit");
        return new(true, "main-task-round-reserved-in-memory", new(state.AttemptsStarted + 1, taskId, MainTaskRewardRoundPhase.Pending));
    }

    public static MainTaskRewardRoundTransition MarkInFlight(MainTaskRewardRoundState? state)
    {
        if (!IsValid(state)) return Rejected(state, "main-task-round-state-invalid");
        if (state!.Phase != MainTaskRewardRoundPhase.Pending) return Rejected(state, "main-task-round-not-pending");
        return new(true, "main-task-round-inflight", state with { Phase = MainTaskRewardRoundPhase.InFlight });
    }

    public static MainTaskRewardRoundTransition Settle(MainTaskRewardRoundState? state, MainTaskRewardRoundOutcome outcome)
    {
        if (!IsValid(state)) return Rejected(state, "main-task-round-state-invalid");
        if (state!.Phase != MainTaskRewardRoundPhase.InFlight) return Rejected(state, "main-task-round-not-inflight");
        if (outcome is MainTaskRewardRoundOutcome.Confirmed or MainTaskRewardRoundOutcome.BusinessRejected)
            return new(true, outcome == MainTaskRewardRoundOutcome.Confirmed ? "main-task-round-confirmed-local" : "main-task-round-business-rejected-local", new(state.AttemptsStarted, null, MainTaskRewardRoundPhase.Ready));
        if (outcome == MainTaskRewardRoundOutcome.Unknown) return new(true, "main-task-round-delivery-unknown", state with { Phase = MainTaskRewardRoundPhase.Unknown });
        return Rejected(state, "main-task-round-outcome-invalid");
    }

    public static MainTaskRewardRoundTransition RollToNextRound(MainTaskRewardRoundState? state)
    {
        if (!IsValid(state)) return Rejected(state, "main-task-round-state-invalid");
        if (state!.Phase != MainTaskRewardRoundPhase.Ready || state.ActiveTaskId is not null) return Rejected(state, "main-task-round-unresolved-prevents-roll");
        return new(true, "main-task-round-rolled", Empty);
    }

    private static MainTaskRewardRoundTransition Rejected(MainTaskRewardRoundState? state, string reason) => new(false, reason, IsValid(state) ? state! : Empty);
}
