using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;

namespace Synvanta.Automation.Contracts.Actions;

public readonly record struct ActionType(string Value)
{
    public override string ToString() => Value;
}

public enum ActionStatus
{
    Proposed = 0,
    Validating = 1,
    Accepted = 2,
    Dispatched = 3,
    AwaitingObservation = 4,
    Verifying = 5,
    Confirmed = 6,
    Rejected = 7,
    Failed = 8,
    Cancelled = 9,
    Indeterminate = 10,
}

public sealed record Precondition(DomainContractRef Contract, DomainObject Arguments);

public sealed record ExpectedEffect(string Kind, DomainObject Arguments);

public sealed record ExpectedEffects(DomainContractRef Contract, IReadOnlyList<ExpectedEffect> Effects);

public sealed record ActionProposal(
    ActionType ActionType,
    DomainObject Parameters,
    ObservationId BasedOnObservationId,
    ProjectionRevision BasedOnProjectionRevision,
    IReadOnlyList<Precondition> Preconditions,
    ExpectedEffects ExpectedEffects);

public sealed record ActionBaseline(
    ProjectionRevision Revision,
    RemotePosition? RemotePosition,
    ObservationId? LastSnapshotId,
    ObservationId? LastObservationId,
    GameState GameState);

public sealed record DispatchIntent(
    ActionId ActionId,
    ActionType ActionType,
    DomainObject Parameters,
    string RequestSha256,
    UtcInstant CreatedAt);

public sealed record ActionRecord(
    ActionId Id,
    DecisionId DecisionId,
    ActionType ActionType,
    DomainObject Parameters,
    ObservationId BasedOnObservationId,
    ProjectionRevision BasedOnRevision,
    IReadOnlyList<Precondition> Preconditions,
    ExpectedEffects ExpectedEffects,
    ActionBaseline Baseline,
    ActionStatus Status,
    ActionStatus? FinalStatus,
    UtcInstant CreatedAt,
    UtcInstant UpdatedAt,
    UtcInstant? DispatchTime,
    UtcInstant? VerificationDeadline,
    int DispatchAttemptCount,
    VerificationId? LatestVerificationId,
    IReadOnlyList<ObservationId> VerificationObservationIds,
    DispatchIntent? DispatchIntent,
    long RowVersion);

public enum DispatchReceiptKind
{
    Accepted = 0,
    NotExecuted = 1,
    Ambiguous = 2,
}

public sealed record DispatchReceipt(
    DispatchReceiptKind Kind,
    string ReasonCode,
    IReadOnlyList<RawObservationEnvelope> ResponseObservations);

public sealed record ActionDispatchRequest(
    ActionId ActionId,
    ActionType ActionType,
    DomainObject Parameters,
    string RequestSha256);

public interface IActionExecutor
{
    ValueTask<DispatchReceipt> DispatchAsync(
        ActionDispatchRequest request,
        CancellationToken cancellationToken = default);
}

public sealed record DispatchReceiptRecord(
    DispatchReceiptId Id,
    ActionId ActionId,
    DispatchReceiptKind Kind,
    string ReasonCode,
    UtcInstant RecordedAt);

public sealed record ActionTransition(
    ActionId ActionId,
    long Sequence,
    ActionStatus From,
    ActionStatus To,
    UtcInstant OccurredAt,
    string ReasonCode,
    DomainObject Evidence);

public sealed record ActionTypeDefinition(
    ActionType ActionType,
    TimeSpan VerificationTimeout,
    bool AllowedInNormalMode = true);

public interface IActionCatalog
{
    bool TryGet(ActionType actionType, out ActionTypeDefinition definition);

    bool TryValidateParameters(ActionType actionType, DomainObject parameters, out string? reason);

    bool TryValidateExpectedEffects(ActionType actionType, ExpectedEffects expectedEffects, out string? reason);
}

public enum PreconditionStatus
{
    Satisfied = 0,
    Unsatisfied = 1,
    Unknown = 2,
}

public sealed record PreconditionEvaluation(PreconditionStatus Status, string Code, string? Detail = null);

public interface IPreconditionEvaluator
{
    DomainContractRef Contract { get; }

    PreconditionEvaluation Evaluate(DomainObject arguments, StateProjection projection);
}

public static class ActionReasonCodes
{
    public const string ProposalIncomplete = "ProposalIncomplete";
    public const string UnknownActionType = "UnknownActionType";
    public const string ActionNotAllowed = "ActionNotAllowed";
    public const string InvalidParameters = "InvalidParameters";
    public const string InvalidExpectedEffects = "InvalidExpectedEffects";
    public const string ProjectionNotInitialized = "ProjectionNotInitialized";
    public const string ProjectionNotConsistent = "ProjectionNotConsistent";
    public const string StaleBase = "StaleBase";
    public const string ActionSlotBusy = "ActionSlotBusy";
    public const string PreconditionUnsatisfied = "PreconditionUnsatisfied";
    public const string PreconditionEvaluatorMissing = "PreconditionEvaluatorMissing";
    public const string PreconditionAmbiguous = "PreconditionAmbiguous";
    public const string ProposalAdmitted = "ProposalAdmitted";
    public const string DispatchAccepted = "DispatchAccepted";
    public const string DispatchNotExecuted = "DispatchNotExecuted";
    public const string DispatchAmbiguous = "DispatchAmbiguous";
    public const string DispatchCanceled = "DispatchCanceled";
    public const string VerificationConfirmed = "VerificationConfirmed";
    public const string VerificationFailed = "VerificationFailed";
    public const string VerificationIndeterminate = "VerificationIndeterminate";
    public const string VerificationNeedsMoreEvidence = "VerificationNeedsMoreEvidence";
    public const string VerificationDeadlineReached = "VerificationDeadlineReached";
    public const string VerificationContractViolation = "VerificationContractViolation";
    public const string UnexpectedStateChange = "UnexpectedStateChange";
    public const string VerifierException = "VerifierException";
    public const string ExplainedDeviation = "ExplainedDeviation";
    public const string UnexplainedDeviation = "UnexplainedDeviation";
    public const string ExpectedStateNotYetObserved = "ExpectedStateNotYetObserved";
    public const string CausalityUnproven = "CausalityUnproven";
    public const string AuthoritativeRejection = "AuthoritativeRejection";
    public const string ExpectedStateObserved = "ExpectedStateObserved";
}