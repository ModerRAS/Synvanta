using System.Text.Json.Serialization;

namespace Synvanta.Automation.Contracts.State;

using Synvanta.Automation.Contracts.Observation;

public enum ConsistencyStatus
{
    Uninitialized = 0,
    Consistent = 1,
    RecalibrationRequired = 2,
}

public sealed record StateProjection(
    ProjectionRevision Revision,
    RemotePosition? RemotePosition,
    ObservationId? LastSnapshotId,
    ObservationId? LastObservationId,
    ConsistencyStatus Consistency,
    GameState? GameState,
    DerivedState? DerivedState);

public sealed record SuppressedUpdate(NormalizedUpdate Update, string ReasonCode);

public sealed record ProjectionConflict(
    string Code,
    string Message,
    IReadOnlyList<StatePath>? Paths,
    bool QuarantinedForRecalibration);

public abstract record ProjectionDecision;

public sealed record ApplyProjection(
    StateProjection Next,
    IReadOnlyList<StatePath> AppliedPaths,
    IReadOnlyList<SuppressedUpdate> Suppressed,
    bool ChangedState,
    bool ChangedPosition) : ProjectionDecision;

public sealed record NoProjectionChange(
    IReadOnlyList<StatePath> AppliedPaths,
    IReadOnlyList<SuppressedUpdate> Suppressed) : ProjectionDecision;

public sealed record QuarantineObservation(
    ProjectionConflict Conflict,
    bool RequiresRecalibration,
    StateProjection? NextProjection,
    IReadOnlyList<SuppressedUpdate> Suppressed) : ProjectionDecision;

public interface IStateProjector
{
    ProjectionDecision Decide(StateProjection? current, NormalizedObservation observation, ObservationId observationId);

    QuarantineObservation QuarantineInvalidNormalization(StateProjection? current, ProjectionConflict conflict);
}

public interface IGameStateSchema
{
    StateSchemaRef Schema { get; }

    bool TryValidateSnapshot(GameState state, out string? validationMessage);

    bool TryValidateValue(StatePath path, DomainValue value, out string? validationMessage);

    bool TryApplyDelta(
        StatePath path,
        DomainValue current,
        DeltaOperator operation,
        DomainValue operand,
        out DomainValue updatedValue,
        out string? validationMessage);
}

public interface IDerivedStateProjector
{
    string ProjectorId { get; }

    int ProjectorVersion { get; }

    DerivedState Project(GameState state);
}

public static class ProjectionConflictCodes
{
    public const string SchemaMismatch = "SchemaMismatch";
    public const string FullSnapshotNotExclusive = "FullSnapshotNotExclusive";
    public const string MultipleFullSnapshots = "MultipleFullSnapshots";
    public const string SnapshotRequired = "SnapshotRequired";
    public const string ProjectionRequiresRecalibration = "ProjectionRequiresRecalibration";
    public const string InvalidSnapshot = "InvalidSnapshot";
    public const string SchemaPathRejected = "SchemaPathRejected";
    public const string ConflictingAbsoluteValues = "ConflictingAbsoluteValues";
    public const string AbsoluteBaseMismatch = "AbsoluteBaseMismatch";
    public const string MultipleDeltasForPath = "MultipleDeltasForPath";
    public const string DeltaBaseMissing = "DeltaBaseMissing";
    public const string DeltaBaseMismatch = "DeltaBaseMismatch";
    public const string DeltaRejected = "DeltaRejected";
    public const string NormalizationFailed = "NormalizationFailed";
    public const string PathNotFound = "PathNotFound";
    public const string AbsoluteDominates = "AbsoluteDominates";
}
