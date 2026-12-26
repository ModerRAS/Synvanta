namespace Synvanta.Automation.Contracts.Audit;

public static class AuditEventTypes
{
    public const string ObservationReceived = "ObservationReceived";
    public const string ObservationApplied = "ObservationApplied";
    public const string ObservationAppliedNoChange = "ObservationAppliedNoChange";
    public const string ObservationQuarantined = "ObservationQuarantined";
    public const string ProjectionConsistencyChanged = "ProjectionConsistencyChanged";
    public const string RecalibrationRequested = "RecalibrationRequested";
    public const string DecisionRecorded = "DecisionRecorded";
    public const string ActionTransitioned = "ActionTransitioned";
    public const string DispatchReceiptRecorded = "DispatchReceiptRecorded";
    public const string VerificationRecorded = "VerificationRecorded";
    public const string InboundObservationConsumed = "InboundObservationConsumed";
}

public static class OutboxEventTypes
{
    public const string RecalibrationRequested = "RecalibrationRequested";
}

public sealed record AuditEventDraft(
    UtcInstant OccurredAt,
    string EventType,
    string Actor,
    string? CorrelationId,
    ObservationId? ObservationId,
    DecisionId? DecisionId,
    ActionId? ActionId,
    DomainObject Payload);

public sealed record AuditEvent(
    AuditSequence Sequence,
    UtcInstant OccurredAt,
    string EventType,
    string Actor,
    string? CorrelationId,
    ObservationId? ObservationId,
    DecisionId? DecisionId,
    ActionId? ActionId,
    DomainObject Payload);
