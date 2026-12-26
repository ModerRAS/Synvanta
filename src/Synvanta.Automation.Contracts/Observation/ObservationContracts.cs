using System.Text.Json.Serialization;
using Synvanta.Automation.Contracts.State;

namespace Synvanta.Automation.Contracts.Observation;

public sealed record RemotePosition(string Namespace, string Token);

public sealed record RawPayload(string ContentType, byte[] Bytes);

public sealed record RawObservationEnvelope(
    SourceId Source,
    string? ProtocolVersion,
    string? RequestId,
    ActionId? ActionId,
    RemotePosition? RemotePosition,
    RawPayload Payload);

public enum ObservationProcessingStatus
{
    Applied = 0,
    AppliedNoChange = 1,
    Quarantined = 2,
    InvalidNormalization = 3,
}

public sealed record NormalizerRef(string Id, int Version);

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(FullSnapshot), "snapshot")]
[JsonDerivedType(typeof(AbsoluteSet), "set")]
[JsonDerivedType(typeof(RelativeDelta), "delta")]
[JsonDerivedType(typeof(EventUpdate), "event")]
public abstract record NormalizedUpdate;

public sealed record FullSnapshot(GameState State) : NormalizedUpdate;

public sealed record AbsoluteSet(
    StatePath Path,
    DomainValue Value,
    RemotePosition? ExpectedBasePosition = null) : NormalizedUpdate;

public enum DeltaOperator
{
    Add = 0,
    Subtract = 1,
}

public sealed record RelativeDelta(
    StatePath Path,
    DeltaOperator Operator,
    DomainValue Operand,
    RemotePosition RequiredBase) : NormalizedUpdate;

public sealed record EventUpdate(
    string EventType,
    DomainContractRef Contract,
    DomainObject Payload) : NormalizedUpdate;

public sealed record NormalizedObservation(
    StateSchemaRef Schema,
    RemotePosition? ResultPosition,
    IReadOnlyList<NormalizedUpdate> Updates,
    NormalizerRef Normalizer);

public sealed record Observation(
    ObservationId Id,
    long IngestSequence,
    SourceId Source,
    string? RequestId,
    ActionId? ActionId,
    UtcInstant ReceivedAt,
    string? ProtocolVersion,
    RemotePosition? RemotePosition,
    RawPayload RawPayload,
    NormalizerRef? Normalizer,
    StateSchemaRef? Schema,
    IReadOnlyList<NormalizedUpdate> NormalizedUpdates,
    ObservationProcessingStatus Status,
    ProjectionConflict? Conflict);

public sealed record IngestResult(Observation Observation, StateProjection? Projection);

public interface IObservationNormalizer
{
    SourceId Source { get; }

    NormalizerRef Normalizer { get; }

    NormalizedObservation Normalize(RawObservationEnvelope envelope);
}

public sealed record InboundObservation(
    InboundObservationId Id,
    RawObservationEnvelope Envelope,
    UtcInstant StoredAt);

public interface IObservationCommittedHandler
{
    ValueTask OnObservationCommittedAsync(IngestResult result, CancellationToken cancellationToken = default);
}

public interface IObservationPipeline
{
    ValueTask<IngestResult> IngestAsync(RawObservationEnvelope envelope, CancellationToken cancellationToken = default);

    /// <summary>Durably consumes an inbound observation exactly once; a consumed id returns the original observation idempotently.</summary>
    ValueTask<IngestResult> IngestInboundAsync(InboundObservationId inboundId, CancellationToken cancellationToken = default);
}

public class NormalizationException : Exception
{
    public NormalizationException()
    {
    }

    public NormalizationException(string message) : base(message)
    {
    }

    public NormalizationException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
