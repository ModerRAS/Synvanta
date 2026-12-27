namespace MyGardenWorld.Rules.ExperienceGuard;

public enum FollowStateOutcome
{
    NoCeiling = 0,
    NotAboveCeiling = 1,
    Followed = 2,
    Breached = 3,
    AlreadyBreached = 4,
    InvalidObservation = 5,
}

/// <summary>
/// Immutable follow-mode slice of a guard state. This is not a full protect/follow state record and carries
/// no account identifier, persistence version, timeout, or settlement fields.
/// </summary>
public sealed record ExperienceGuardFollowState(
    long? CeilingLevel,
    bool Breached,
    string? BreachReason,
    long? LastAuthoritativeLevel,
    decimal? LastAuthoritativeExp)
{
    public static ExperienceGuardFollowState Initial(long? ceilingLevel = null) =>
        new(ceilingLevel, false, null, null, null);
}

public sealed record FollowStateTransition(
    ExperienceGuardFollowState State,
    FollowStateOutcome Outcome,
    string Reason,
    FollowSafetyValveDecision? Valve);

/// <summary>
/// Pure follow-mode state transitions: safe authoritative level-ups can move the ceiling, valve anomalies
/// latch a breach that a normal later observation never clears. Explicit human rearm is a separate function.
/// No observation source, persistence, clock, protect-mode ceiling breach, settlement, or action dispatch exists here.
/// </summary>
public static class ExperienceGuardFollowStateMachine
{
    public const string ReasonInvalidObservation = "experience-guard-follow-invalid-observation";
    public const string ReasonAlreadyBreached = "experience-guard-follow-already-breached";
    public const string ReasonNoCeiling = "experience-guard-follow-ceiling-missing";
    public const string ReasonNotAboveCeiling = "experience-guard-follow-not-above-ceiling";
    public const string ReasonFollowed = "experience-guard-follow-ceiling-advanced";
    public const string ReasonRearmConfirmed = "experience-guard-rearm-confirmed";
    public const string ReasonRearmNotConfirmed = "experience-guard-rearm-confirmation-required";
    public const string ReasonRearmInvalidCeiling = "experience-guard-rearm-invalid-ceiling";

    public static FollowStateTransition ApplyAuthoritativeObservation(
        ExperienceGuardFollowState state,
        long observedLevel,
        decimal? observedCurrentExp,
        decimal? observedRequiredExp,
        decimal? actualExpDelta,
        decimal? deduplicatedDelta,
        ExperienceGuardFollowPolicy? policy = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (observedLevel < 0 || observedCurrentExp < 0m || observedRequiredExp is not null and < 0m)
        {
            return new FollowStateTransition(state, FollowStateOutcome.InvalidObservation, ReasonInvalidObservation, null);
        }

        if (state.Breached)
        {
            return new FollowStateTransition(state, FollowStateOutcome.AlreadyBreached, ReasonAlreadyBreached, null);
        }

        if (state.CeilingLevel is not { } ceiling)
        {
            return new FollowStateTransition(state, FollowStateOutcome.NoCeiling, ReasonNoCeiling, null);
        }

        if (observedLevel <= ceiling)
        {
            var rest = state with
            {
                LastAuthoritativeLevel = observedLevel,
                LastAuthoritativeExp = observedCurrentExp,
            };
            return new FollowStateTransition(rest, FollowStateOutcome.NotAboveCeiling, ReasonNotAboveCeiling, null);
        }

        var valve = ExperienceGuardFollowSafety.Evaluate(
            state.LastAuthoritativeLevel,
            observedLevel,
            ceiling,
            observedCurrentExp,
            observedRequiredExp,
            actualExpDelta,
            deduplicatedDelta,
            policy);
        if (valve.Breached)
        {
            var breached = state with
            {
                Breached = true,
                BreachReason = valve.Reason,
                LastAuthoritativeLevel = observedLevel,
                LastAuthoritativeExp = observedCurrentExp,
            };
            return new FollowStateTransition(breached, FollowStateOutcome.Breached, valve.Reason, valve);
        }

        if (!valve.ShouldFollow)
        {
            return new FollowStateTransition(state, FollowStateOutcome.NotAboveCeiling, valve.Reason, valve);
        }

        var followed = state with
        {
            CeilingLevel = observedLevel,
            LastAuthoritativeLevel = observedLevel,
            LastAuthoritativeExp = observedCurrentExp,
            Breached = false,
            BreachReason = null,
        };
        return new FollowStateTransition(followed, FollowStateOutcome.Followed, ReasonFollowed, valve);
    }

    public static FollowStateTransition TryManualRearm(
        ExperienceGuardFollowState state,
        bool confirmed,
        long ceilingLevel)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!confirmed)
        {
            return new FollowStateTransition(state, FollowStateOutcome.InvalidObservation, ReasonRearmNotConfirmed, null);
        }

        if (ceilingLevel < 0)
        {
            return new FollowStateTransition(state, FollowStateOutcome.InvalidObservation, ReasonRearmInvalidCeiling, null);
        }

        return new FollowStateTransition(
            ExperienceGuardFollowState.Initial(ceilingLevel),
            FollowStateOutcome.NoCeiling,
            ReasonRearmConfirmed,
            null);
    }
}
