using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;

namespace Synvanta.Automation.Core.State;

/// <summary>Pure state-projection decider. Persistence and audit happen outside this type.</summary>
public sealed class StateProjector : IStateProjector
{
    private readonly IGameStateSchema _schema;
    private readonly IDerivedStateProjector? _derivedStateProjector;

    public StateProjector(IGameStateSchema schema, IDerivedStateProjector? derivedStateProjector = null)
    {
        ArgumentNullException.ThrowIfNull(schema);
        _schema = schema;
        _derivedStateProjector = derivedStateProjector;
    }

    public ProjectionDecision Decide(StateProjection? current, NormalizedObservation observation, ObservationId observationId)
    {
        ArgumentNullException.ThrowIfNull(observation);

        var activeSchema = current?.GameState?.Schema ?? _schema.Schema;
        if (observation.Schema != activeSchema)
        {
            return Conflict(
                current,
                ProjectionConflictCodes.SchemaMismatch,
                $"Observation schema '{observation.Schema.Id.Value}' v{observation.Schema.Version} does not match active schema '{activeSchema.Id.Value}' v{activeSchema.Version}.",
                null,
                []);
        }

        var stateUpdates = new List<NormalizedUpdate>();
        foreach (var update in observation.Updates)
        {
            if (update is not EventUpdate)
            {
                stateUpdates.Add(update);
            }
        }

        if (stateUpdates.Count == 0)
        {
            return new NoProjectionChange([], []);
        }

        var snapshots = stateUpdates.OfType<FullSnapshot>().ToArray();
        if (snapshots.Length > 1)
        {
            return Conflict(current, ProjectionConflictCodes.MultipleFullSnapshots,
                "A normalized observation may contain at most one FullSnapshot.", null, []);
        }

        if (snapshots.Length == 1)
        {
            if (stateUpdates.Count != 1)
            {
                return Conflict(current, ProjectionConflictCodes.FullSnapshotNotExclusive,
                    "A FullSnapshot cannot be combined with other state updates.", null, []);
            }

            return ApplySnapshot(current, observation, snapshots[0], observationId);
        }

        if (current is null || current.GameState is null || current.Consistency == ConsistencyStatus.Uninitialized)
        {
            return Conflict(current, ProjectionConflictCodes.SnapshotRequired,
                "An absolute, relative, or missing update cannot initialize a projection; a FullSnapshot is required.", null, []);
        }

        if (current.Consistency == ConsistencyStatus.RecalibrationRequired)
        {
            return Conflict(current, ProjectionConflictCodes.ProjectionRequiresRecalibration,
                "Incremental updates are blocked until a FullSnapshot restores consistency.", null, []);
        }

        return ApplyIncremental(current, observation, stateUpdates, observationId);
    }

    public QuarantineObservation QuarantineInvalidNormalization(StateProjection? current, ProjectionConflict conflict)
    {
        ArgumentNullException.ThrowIfNull(conflict);
        return Conflict(current, conflict.Code, conflict.Message, conflict.Paths, []);
    }

    private ProjectionDecision ApplySnapshot(StateProjection? current, NormalizedObservation observation, FullSnapshot snapshot, ObservationId observationId)
    {
        string? error = null;
        if (snapshot.State.Schema != observation.Schema || !_schema.TryValidateSnapshot(snapshot.State, out error))
        {
            return Conflict(current, ProjectionConflictCodes.InvalidSnapshot,
                error ?? "The FullSnapshot does not match the active state schema.", null, []);
        }

        var stateChanged = current?.GameState is null || !current.GameState.Root.ValueEquals(snapshot.State.Root);
        var positionChanged = !RemotePositionsEqual(current?.RemotePosition, observation.ResultPosition);
        if (current is not null
            && current.Consistency == ConsistencyStatus.Consistent
            && !stateChanged
            && !positionChanged)
        {
            return new NoProjectionChange([], []);
        }

        var nextRevision = new ProjectionRevision((current?.Revision.Value ?? 0) + 1);
        var derived = _derivedStateProjector?.Project(snapshot.State);
        var appliedPaths = snapshot.State.Root.Fields
            .Select(static field => StatePath.ForField(field.Name))
            .ToArray();
        var next = new StateProjection(
            nextRevision,
            observation.ResultPosition,
            observationId,
            observationId,
            ConsistencyStatus.Consistent,
            snapshot.State,
            derived);

        return new ApplyProjection(next, appliedPaths, [], stateChanged, positionChanged);
    }

    private ProjectionDecision ApplyIncremental(
        StateProjection current,
        NormalizedObservation observation,
        IReadOnlyList<NormalizedUpdate> stateUpdates,
        ObservationId observationId)
    {
        var currentState = current.GameState!;
        var groups = new Dictionary<StatePath, List<NormalizedUpdate>>();
        foreach (var update in stateUpdates)
        {
            var path = update switch
            {
                AbsoluteSet absolute => absolute.Path,
                RelativeDelta delta => delta.Path,
                _ => throw new InvalidOperationException($"Unexpected state update '{update.GetType().Name}'."),
            };

            if (!groups.TryGetValue(path, out var group))
            {
                group = [];
                groups.Add(path, group);
            }

            group.Add(update);
        }

        var workingRoot = currentState.Root;
        var appliedPaths = new List<StatePath>();
        var suppressed = new List<SuppressedUpdate>();

        foreach (var (path, updates) in groups)
        {
            var absoluteUpdates = updates.OfType<AbsoluteSet>().ToList();
            var deltaUpdates = updates.OfType<RelativeDelta>().ToList();

            if (absoluteUpdates.Count > 0)
            {
                foreach (var absolute in absoluteUpdates)
                {
                    if (!_schema.TryValidateValue(path, absolute.Value, out var valueError))
                    {
                        return Conflict(current, ProjectionConflictCodes.SchemaPathRejected,
                            valueError ?? "The absolute value is not valid for the state schema.", [path], suppressed);
                    }

                    if (absolute.ExpectedBasePosition is not null
                        && !RemotePositionsEqual(absolute.ExpectedBasePosition, current.RemotePosition))
                    {
                        return Conflict(current, ProjectionConflictCodes.AbsoluteBaseMismatch,
                            $"Absolute update for '{path}' expected a different remote base position.", [path], suppressed);
                    }
                }

                var first = absoluteUpdates[0];
                for (var index = 1; index < absoluteUpdates.Count; index++)
                {
                    if (!first.Value.ValueEquals(absoluteUpdates[index].Value))
                    {
                        return Conflict(current, ProjectionConflictCodes.ConflictingAbsoluteValues,
                            $"Absolute updates for '{path}' contain conflicting values.", [path], suppressed);
                    }
                }

                foreach (var suppressedDelta in deltaUpdates)
                {
                    suppressed.Add(new SuppressedUpdate(suppressedDelta, ProjectionConflictCodes.AbsoluteDominates));
                }

                if (!TrySetPath(workingRoot, path, first.Value, 0, out var updated) || updated is not ObjectValue updatedRoot)
                {
                    return Conflict(current, ProjectionConflictCodes.PathNotFound,
                        $"State path '{path}' does not exist in the current projection.", [path], suppressed);
                }

                workingRoot = updatedRoot;
                appliedPaths.Add(path);
                continue;
            }

            if (deltaUpdates.Count != 1)
            {
                return Conflict(current, ProjectionConflictCodes.MultipleDeltasForPath,
                    $"More than one relative delta targets '{path}' without an absolute value.", [path], suppressed);
            }

            var delta = deltaUpdates[0];
            if (current.RemotePosition is null)
            {
                return Conflict(current, ProjectionConflictCodes.DeltaBaseMissing,
                    $"Relative delta for '{path}' has no known projection base position.", [path], suppressed);
            }

            if (!RemotePositionsEqual(delta.RequiredBase, current.RemotePosition))
            {
                return Conflict(current, ProjectionConflictCodes.DeltaBaseMismatch,
                    $"Relative delta for '{path}' requires base '{delta.RequiredBase.Token}' but the projection is at '{current.RemotePosition.Token}'.",
                    [path], suppressed);
            }

            if (!TryGetPath(currentState.Root, path, 0, out var currentValue))
            {
                return Conflict(current, ProjectionConflictCodes.PathNotFound,
                    $"State path '{path}' does not exist in the current projection.", [path], suppressed);
            }

            if (!_schema.TryApplyDelta(path, currentValue, delta.Operator, delta.Operand, out var nextValue, out var deltaError))
            {
                return Conflict(current, ProjectionConflictCodes.DeltaRejected,
                    deltaError ?? $"Relative delta for '{path}' was rejected by the state schema.", [path], suppressed);
            }

            if (!TrySetPath(workingRoot, path, nextValue, 0, out var updatedDelta) || updatedDelta is not ObjectValue updatedDeltaRoot)
            {
                return Conflict(current, ProjectionConflictCodes.PathNotFound,
                    $"State path '{path}' does not exist in the current projection.", [path], suppressed);
            }

            workingRoot = updatedDeltaRoot;
            appliedPaths.Add(path);
        }

        var nextState = new GameState(currentState.Schema, workingRoot);
        var changedState = !currentState.Root.ValueEquals(workingRoot);
        var changedPosition = !RemotePositionsEqual(current.RemotePosition, observation.ResultPosition);
        if (!changedState && !changedPosition)
        {
            return new NoProjectionChange(appliedPaths, suppressed);
        }

        var nextDerived = _derivedStateProjector?.Project(nextState);
        var next = new StateProjection(
            new ProjectionRevision(current.Revision.Value + 1),
            observation.ResultPosition,
            current.LastSnapshotId,
            observationId,
            ConsistencyStatus.Consistent,
            nextState,
            nextDerived);

        return new ApplyProjection(next, appliedPaths, suppressed, changedState, changedPosition);
    }

    private static QuarantineObservation Conflict(
        StateProjection? current,
        string code,
        string message,
        IReadOnlyList<StatePath>? paths,
        IReadOnlyList<SuppressedUpdate> suppressed)
    {
        var wasConsistent = current is { Consistency: ConsistencyStatus.Consistent };
        var requiresRecalibration = current is null || wasConsistent;
        StateProjection? nextProjection = null;
        if (wasConsistent)
        {
            nextProjection = current! with
            {
                Revision = new ProjectionRevision(current.Revision.Value + 1),
                Consistency = ConsistencyStatus.RecalibrationRequired,
            };
        }

        var conflict = new ProjectionConflict(code, message, paths, true);
        return new QuarantineObservation(conflict, requiresRecalibration, nextProjection, suppressed);
    }

    private static bool RemotePositionsEqual(RemotePosition? left, RemotePosition? right)
    {
        return left is null ? right is null : left == right;
    }

    private static bool TryGetPath(ObjectValue root, StatePath path, int depth, out DomainValue value)
    {
        if (depth >= path.Segments.Count)
        {
            value = root;
            return true;
        }

        return TryGetValue(root, path, depth, out value);
    }

    private static bool TryGetValue(DomainValue current, StatePath path, int depth, out DomainValue value)
    {
        if (depth >= path.Segments.Count)
        {
            value = current;
            return true;
        }

        switch (path.Segments[depth])
        {
            case FieldSegment field when current is ObjectValue obj:
                foreach (var candidate in obj.Fields)
                {
                    if (string.Equals(candidate.Name, field.Name, StringComparison.Ordinal))
                    {
                        return TryGetValue(candidate.Value, path, depth + 1, out value);
                    }
                }

                break;

            case IndexSegment index when current is ListValue list && index.Position >= 0 && index.Position < list.Items.Count:
                return TryGetValue(list.Items[index.Position], path, depth + 1, out value);
        }

        value = null!;
        return false;
    }

    private static bool TrySetPath(ObjectValue root, StatePath path, DomainValue newValue, int depth, out DomainValue updated)
    {
        return TrySetValue(root, path, newValue, depth, out updated);
    }

    private static bool TrySetValue(DomainValue current, StatePath path, DomainValue newValue, int depth, out DomainValue updated)
    {
        if (depth == path.Segments.Count)
        {
            updated = newValue;
            return true;
        }

        switch (path.Segments[depth])
        {
            case FieldSegment field when current is ObjectValue obj:
            {
                var fields = new List<DomainField>(obj.Fields.Count);
                var found = false;
                foreach (var candidate in obj.Fields)
                {
                    if (string.Equals(candidate.Name, field.Name, StringComparison.Ordinal))
                    {
                        if (!TrySetValue(candidate.Value, path, newValue, depth + 1, out var child))
                        {
                            updated = null!;
                            return false;
                        }

                        fields.Add(candidate with { Value = child });
                        found = true;
                    }
                    else
                    {
                        fields.Add(candidate);
                    }
                }

                if (!found)
                {
                    updated = null!;
                    return false;
                }

                updated = new ObjectValue(fields);
                return true;
            }

            case IndexSegment index when current is ListValue list
                && index.Position >= 0
                && index.Position < list.Items.Count:
            {
                if (!TrySetValue(list.Items[index.Position], path, newValue, depth + 1, out var child))
                {
                    updated = null!;
                    return false;
                }

                var items = new List<DomainValue>(list.Items);
                items[index.Position] = child;
                updated = new ListValue(items);
                return true;
            }

            default:
                updated = null!;
                return false;
        }
    }
}
