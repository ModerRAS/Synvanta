namespace MyGardenWorld.Rules.WeeklyRewards;

public enum WeeklyRewardRoundPhase { Ready = 0, Pending = 1, InFlight = 2, Unknown = 3 }
public enum WeeklyRewardRoundOutcome { Confirmed = 0, BusinessRejected = 1, Unknown = 2 }

public sealed record WeeklyRewardRoundState(int AttemptsStarted, WeeklyRewardActionIdentity? ActiveAction, WeeklyRewardRoundPhase Phase);

public sealed record WeeklyRewardRoundTransition(bool Accepted, string Reason, WeeklyRewardRoundState State);

/// <summary>
/// Pure in-memory per-account round budget. Every started attempt consumes one of five slots even after business
/// rejection; pending/unknown blocks further starts. No durable intent, dispatch, evidence or automatic reset here.
/// </summary>
public static class WeeklyRewardRoundBudgetRules
{
    public static readonly WeeklyRewardRoundState Empty = new(0, null, WeeklyRewardRoundPhase.Ready);

    public static bool IsValid(WeeklyRewardRoundState? state)
    {
        if (state is null || state.AttemptsStarted is < 0 or > WeeklyRewardActionCooldownRules.MaxClaimsPerRound) return false;
        if (state.Phase is < WeeklyRewardRoundPhase.Ready or > WeeklyRewardRoundPhase.Unknown) return false;
        if (state.Phase == WeeklyRewardRoundPhase.Ready) return state.ActiveAction is null && state.AttemptsStarted == 0 || state.ActiveAction is null && state.AttemptsStarted > 0;
        return state.AttemptsStarted > 0 && WeeklyRewardActionIdentity.IsValid(state.ActiveAction);
    }

    public static WeeklyRewardRoundTransition Reserve(WeeklyRewardRoundState? state, WeeklyRewardActionIdentity? action)
    {
        if (!IsValid(state)) return Rejected(state, "weekly-round-state-invalid");
        if (!WeeklyRewardActionIdentity.IsValid(action)) return Rejected(state, "weekly-round-action-invalid");
        if (state!.Phase != WeeklyRewardRoundPhase.Ready) return Rejected(state, "weekly-round-pending-or-unknown-blocks");
        if (state.AttemptsStarted >= WeeklyRewardActionCooldownRules.MaxClaimsPerRound) return Rejected(state, "weekly-round-limit");
        return new(true, "weekly-round-reserved-in-memory", new WeeklyRewardRoundState(state.AttemptsStarted + 1, action, WeeklyRewardRoundPhase.Pending));
    }

    public static WeeklyRewardRoundTransition MarkInFlight(WeeklyRewardRoundState? state)
    {
        if (!IsValid(state)) return Rejected(state, "weekly-round-state-invalid");
        if (state!.Phase != WeeklyRewardRoundPhase.Pending) return Rejected(state, "weekly-round-not-pending");
        return new(true, "weekly-round-inflight", state with { Phase = WeeklyRewardRoundPhase.InFlight });
    }

    public static WeeklyRewardRoundTransition Settle(WeeklyRewardRoundState? state, WeeklyRewardRoundOutcome outcome)
    {
        if (!IsValid(state)) return Rejected(state, "weekly-round-state-invalid");
        if (state!.Phase != WeeklyRewardRoundPhase.InFlight) return Rejected(state, "weekly-round-not-inflight");
        if (outcome is WeeklyRewardRoundOutcome.Confirmed or WeeklyRewardRoundOutcome.BusinessRejected)
            return new(true, outcome == WeeklyRewardRoundOutcome.Confirmed ? "weekly-round-confirmed-local" : "weekly-round-business-rejected-local", new WeeklyRewardRoundState(state.AttemptsStarted, null, WeeklyRewardRoundPhase.Ready));
        if (outcome == WeeklyRewardRoundOutcome.Unknown) return new(true, "weekly-round-delivery-unknown", state with { Phase = WeeklyRewardRoundPhase.Unknown });
        return Rejected(state, "weekly-round-outcome-invalid");
    }

    public static WeeklyRewardRoundTransition RollToNextRound(WeeklyRewardRoundState? state)
    {
        if (!IsValid(state)) return Rejected(state, "weekly-round-state-invalid");
        if (state!.Phase != WeeklyRewardRoundPhase.Ready || state.ActiveAction is not null) return Rejected(state, "weekly-round-unresolved-prevents-roll");
        return new(true, "weekly-round-rolled", Empty);
    }

    private static WeeklyRewardRoundTransition Rejected(WeeklyRewardRoundState? state, string reason) => new(false, reason, IsValid(state) ? state! : Empty);
}
