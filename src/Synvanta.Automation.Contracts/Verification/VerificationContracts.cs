using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.State;
using ObservationRecord = Synvanta.Automation.Contracts.Observation.Observation;

namespace Synvanta.Automation.Contracts.Verification;

public enum VerificationVerdict
{
    Confirmed = 0,
    Failed = 1,
    NeedMoreEvidence = 2,
    Indeterminate = 3,
}

public enum EffectObservation
{
    NotObserved = 0,
    PartiallyObserved = 1,
    ExpectedStateObserved = 2,
    Conflicting = 3,
    Unknown = 4,
}

public enum CausalityAssessment
{
    NotAssessed = 0,
    ProvenByAuthoritativeLink = 1,
    ProvenByExplicitExclusion = 2,
    Unproven = 3,
}

public enum VerificationProofKind
{
    AuthoritativeSuccess = 0,
    AuthoritativeRejection = 1,
    NonExecution = 2,
}

public sealed record VerificationProof(
    VerificationProofKind Kind,
    string Description,
    IReadOnlyList<ObservationId> ObservationIds);

/// <summary>An explained deviation from a nominal expected delta. Only valid with an authoritative causal link.</summary>
public sealed record ExplainedDeviation(
    string Source,
    string ReasonCode,
    string Description,
    DomainObject Details);

public sealed record VerificationResult(
    VerificationVerdict Verdict,
    EffectObservation ObservedEffects,
    CausalityAssessment Causality,
    IReadOnlyList<DecisionReason> Reasons,
    IReadOnlyList<StatePath> UnexpectedPaths,
    IReadOnlyList<ObservationId> SupportingObservationIds,
    IReadOnlyList<VerificationProof> Proofs)
{
    /// <summary>Explained bonuses/over-delivery attached by a verifier. Core only confirms these with authoritative causality and zero unexplained changes.</summary>
    public IReadOnlyList<ExplainedDeviation> ExplainedDeviations { get; init; } = [];
}

public sealed record VerificationContext(
    ActionRecord Action,
    ActionBaseline Baseline,
    StateProjection Current,
    IReadOnlyList<ObservationRecord> Observations,
    IReadOnlyList<StatePath> UnexpectedlyChangedPaths,
    UtcInstant EvaluatedAt,
    bool DeadlineReached);

public sealed record VerificationRecord(
    VerificationId Id,
    ActionId ActionId,
    PolicyRef Verifier,
    VerificationResult Result,
    UtcInstant EvaluatedAt);

public interface IActionVerifier
{
    PolicyRef Policy { get; }

    /// <summary>Paths this action is permitted to change. Used by Core to isolate unexpected changes.</summary>
    IReadOnlyList<StatePath> DeclareAffectedPaths(ActionRecord action);

    bool IsRelevant(ActionRecord action, ObservationRecord observation, StateProjection current);

    VerificationResult Evaluate(VerificationContext context);
}