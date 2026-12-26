using Xunit;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Simulation;

namespace Synvanta.Automation.Core.Tests;

using static StateTestKit;

public sealed class StateProjectorTests
{
    [Fact]
    public void Initial_snapshot_initializes_projection_and_derived_state()
    {
        var observation = Snapshot(900, 4, 2, "P:7");
        var observationId = ObservationId.New();
        var decision = Assert.IsType<ApplyProjection>(Decide(null, observation, observationId));

        Assert.Equal(1, decision.Next.Revision.Value);
        Assert.Equal(ConsistencyStatus.Consistent, decision.Next.Consistency);
        Assert.Equal(Pos("P:7"), decision.Next.RemotePosition);
        Assert.Equal(observationId, decision.Next.LastSnapshotId);
        Assert.Equal(observationId, decision.Next.LastObservationId);
        Assert.Equal(900, Read(decision.Next.GameState!, FakeWorldNames.AccountBalance));
        Assert.Equal(940, ((IntegerValue)decision.Next.DerivedState!.Root).Value);
        Assert.True(decision.ChangedState);
        Assert.Empty(decision.Suppressed);
    }

    [Fact]
    public void Event_only_observation_never_changes_projection()
    {
        var eventUpdate = new EventUpdate(
            "announcement",
            new DomainContractRef("fake.event", 1),
            new DomainObject(new DomainContractRef("fake.event.data", 1), new ObjectValue([])));
        var observation = Obs(Pos("P:9"), eventUpdate);

        Assert.IsType<NoProjectionChange>(Decide(null, observation));
        var current = Initialize();
        Assert.IsType<NoProjectionChange>(Decide(current, observation));
    }

    [Fact]
    public void Absolute_set_updates_projection_and_advances_remote_position()
    {
        var current = Initialize();
        var observation = Set(FakeWorldNames.AccountBalance, 850, resultPosition: "P:1");
        var decision = Assert.IsType<ApplyProjection>(Decide(current, observation));

        Assert.Equal(current.Revision.Value + 1, decision.Next.Revision.Value);
        Assert.Equal(850, Read(decision.Next.GameState!, FakeWorldNames.AccountBalance));
        Assert.Equal(Pos("P:1"), decision.Next.RemotePosition);
        Assert.NotNull(decision.Next.LastObservationId);
        Assert.Equal(current.LastSnapshotId, decision.Next.LastSnapshotId);
        Assert.Equal(850 + 30, ((IntegerValue)decision.Next.DerivedState!.Root).Value);
    }

    [Fact]
    public void Absolute_set_with_matching_base_applies_and_stale_base_is_quarantined()
    {
        var current = Initialize();
        var matching = Set(FakeWorldNames.AccountBalance, 800, expectedBase: "P:0");
        var applied = Assert.IsType<ApplyProjection>(Decide(current, matching));
        Assert.Equal(800, Read(applied.Next.GameState!, FakeWorldNames.AccountBalance));

        var stale = Set(FakeWorldNames.AccountBalance, 700, expectedBase: "P:old");
        var quarantined = AssertQuarantined(Decide(current, stale), ProjectionConflictCodes.AbsoluteBaseMismatch);
        Assert.True(quarantined.RequiresRecalibration);
        Assert.Equal(ConsistencyStatus.RecalibrationRequired, quarantined.NextProjection!.Consistency);
        AssertStateUnchanged(current, quarantined.NextProjection);
    }

    [Fact]
    public void Matching_delta_applies_and_advances_remote_position()
    {
        var current = Initialize();
        var observation = Delta(FakeWorldNames.ItemCount, DeltaOperator.Add, 2, "P:0", "P:1");
        var decision = Assert.IsType<ApplyProjection>(Decide(current, observation));

        Assert.Equal(5, Read(decision.Next.GameState!, FakeWorldNames.ItemCount));
        Assert.Equal(Pos("P:1"), decision.Next.RemotePosition);
        Assert.Equal(current.Revision.Value + 1, decision.Next.Revision.Value);
    }

    [Fact]
    public void Delta_without_known_base_is_quarantined_without_state_change()
    {
        var snapshotDecision = Assert.IsType<ApplyProjection>(Decide(null, Snapshot(positionToken: "P:0")));
        var noPosition = snapshotDecision.Next with { RemotePosition = null };
        var observation = Delta(FakeWorldNames.ItemCount, DeltaOperator.Add, 1, "P:0", "P:1");

        var quarantine = AssertQuarantined(Decide(noPosition, observation), ProjectionConflictCodes.DeltaBaseMissing);
        Assert.True(quarantine.RequiresRecalibration);
        AssertStateUnchanged(noPosition, quarantine.NextProjection);
    }

    [Fact]
    public void Mismatched_delta_base_is_quarantined_without_state_change()
    {
        var current = Initialize(positionToken: "P:2");
        var observation = Delta(FakeWorldNames.ItemCount, DeltaOperator.Add, 1, "P:1", "P:3");

        var quarantine = AssertQuarantined(Decide(current, observation), ProjectionConflictCodes.DeltaBaseMismatch);
        Assert.True(quarantine.RequiresRecalibration);
        Assert.Equal(current.Revision.Value + 1, quarantine.NextProjection!.Revision.Value);
        AssertStateUnchanged(current, quarantine.NextProjection);
    }

    [Fact]
    public void Duplicate_delta_is_not_applied_twice()
    {
        var current = Initialize();
        var observation = Delta(FakeWorldNames.ItemCount, DeltaOperator.Add, 2, "P:0", "P:1");
        var first = Assert.IsType<ApplyProjection>(Decide(current, observation));
        Assert.Equal(5, Read(first.Next.GameState!, FakeWorldNames.ItemCount));

        var second = AssertQuarantined(Decide(first.Next, observation), ProjectionConflictCodes.DeltaBaseMismatch);
        Assert.Equal(5, Read(second.NextProjection!.GameState!, FakeWorldNames.ItemCount));
        Assert.Equal(ConsistencyStatus.RecalibrationRequired, second.NextProjection.Consistency);
        Assert.Equal(first.Next.Revision.Value + 1, second.NextProjection.Revision.Value);
    }

    [Fact]
    public void Absolute_dominates_delta_on_the_same_path()
    {
        var current = Initialize();
        var absolute = new AbsoluteSet(Path(FakeWorldNames.AccountBalance), new IntegerValue(500));
        var delta = new RelativeDelta(Path(FakeWorldNames.AccountBalance), DeltaOperator.Add, new IntegerValue(25), Pos("wrong-base"));
        var observation = Obs(Pos("P:1"), absolute, delta);

        var decision = Assert.IsType<ApplyProjection>(Decide(current, observation));
        Assert.Equal(500, Read(decision.Next.GameState!, FakeWorldNames.AccountBalance));
        var suppressed = Assert.Single(decision.Suppressed);
        Assert.Equal(ProjectionConflictCodes.AbsoluteDominates, suppressed.ReasonCode);
        Assert.Equal(current.Revision.Value + 1, decision.Next.Revision.Value);
    }

    [Fact]
    public void Conflicting_absolute_values_quarantine_the_whole_batch()
    {
        var current = Initialize();
        var observation = Obs(
            Pos("P:1"),
            new AbsoluteSet(Path(FakeWorldNames.ItemCount), new IntegerValue(10)),
            new AbsoluteSet(Path(FakeWorldNames.PlayerLevel), new IntegerValue(7)),
            new AbsoluteSet(Path(FakeWorldNames.ItemCount), new IntegerValue(11)));

        var quarantine = AssertQuarantined(Decide(current, observation), ProjectionConflictCodes.ConflictingAbsoluteValues);
        AssertStateUnchanged(current, quarantine.NextProjection);
        Assert.Equal(3, Read(quarantine.NextProjection!.GameState!, FakeWorldNames.ItemCount));
        Assert.Equal(1, Read(quarantine.NextProjection.GameState!, FakeWorldNames.PlayerLevel));
        Assert.Equal(1, quarantine.NextProjection!.GameState!.Schema.Version);
    }

    [Fact]
    public void Full_snapshot_combined_with_incremental_update_is_quarantined()
    {
        var current = Initialize();
        var observation = Obs(
            Pos("P:1"),
            new FullSnapshot(State(500, 1, 1)),
            new AbsoluteSet(Path(FakeWorldNames.ItemCount), new IntegerValue(9)));

        var quarantine = AssertQuarantined(Decide(current, observation), ProjectionConflictCodes.FullSnapshotNotExclusive);
        AssertStateUnchanged(current, quarantine.NextProjection);
    }

    [Fact]
    public void Schema_version_mismatch_is_quarantined()
    {
        var current = Initialize();
        var wrongSchema = FakeWorldNames.Schema with { Version = 2 };
        var observation = Obs(Pos("P:1"), new AbsoluteSet(Path(FakeWorldNames.ItemCount), new IntegerValue(9))) with
        {
            Schema = wrongSchema,
        };

        var quarantine = AssertQuarantined(Decide(current, observation), ProjectionConflictCodes.SchemaMismatch);
        AssertStateUnchanged(current, quarantine.NextProjection);
    }

    [Fact]
    public void Recalibration_blocks_incremental_updates_until_a_full_snapshot_recovers()
    {
        var current = Initialize();
        var firstConflict = AssertQuarantined(
            Decide(current, Delta(FakeWorldNames.ItemCount, DeltaOperator.Add, 1, "P:wrong", "P:1")),
            ProjectionConflictCodes.DeltaBaseMismatch);
        var recalibrating = firstConflict.NextProjection!;

        var blocked = AssertQuarantined(
            Decide(recalibrating, Set(FakeWorldNames.AccountBalance, 1, resultPosition: "P:2")),
            ProjectionConflictCodes.ProjectionRequiresRecalibration);
        Assert.False(blocked.RequiresRecalibration);
        Assert.Null(blocked.NextProjection);

        var recovered = Assert.IsType<ApplyProjection>(Decide(recalibrating, Snapshot(1000, 5, 1, "P:2")));
        Assert.Equal(ConsistencyStatus.Consistent, recovered.Next.Consistency);
        Assert.Equal(recalibrating.Revision.Value + 1, recovered.Next.Revision.Value);
        Assert.Equal(5, Read(recovered.Next.GameState!, FakeWorldNames.ItemCount));
        Assert.Equal(Pos("P:2"), recovered.Next.RemotePosition);
    }

    [Theory]
    [InlineData(DeltaOperator.Add, long.MaxValue)]
    [InlineData(DeltaOperator.Subtract, 4)]
    public void Invalid_delta_quarantines_whole_batch_without_partial_update(DeltaOperator operation, long operand)
    {
        var current = Initialize();
        var observation = Obs(
            Pos("P:1"),
            new AbsoluteSet(Path(FakeWorldNames.PlayerLevel), new IntegerValue(99)),
            new RelativeDelta(Path(FakeWorldNames.ItemCount), operation, new IntegerValue(operand), Pos("P:0")));

        var quarantine = AssertQuarantined(Decide(current, observation), ProjectionConflictCodes.DeltaRejected);
        AssertStateUnchanged(current, quarantine.NextProjection);
        Assert.Equal(1, Read(quarantine.NextProjection!.GameState!, FakeWorldNames.PlayerLevel));
    }

    [Fact]
    public void Zero_delta_with_same_position_is_no_change_but_new_position_advances_projection()
    {
        var current = Initialize();
        var noChange = Obs(Pos("P:0"), new RelativeDelta(Path(FakeWorldNames.ItemCount), DeltaOperator.Add, new IntegerValue(0), Pos("P:0")));
        Assert.IsType<NoProjectionChange>(Decide(current, noChange));

        var positionOnly = Obs(Pos("P:1"), new RelativeDelta(Path(FakeWorldNames.ItemCount), DeltaOperator.Add, new IntegerValue(0), Pos("P:0")));
        var applied = Assert.IsType<ApplyProjection>(Decide(current, positionOnly));
        Assert.False(applied.ChangedState);
        Assert.True(applied.ChangedPosition);
        Assert.Equal(current.Revision.Value + 1, applied.Next.Revision.Value);
        Assert.Equal(Pos("P:1"), applied.Next.RemotePosition);
    }

    [Fact]
    public void Multiple_deltas_on_each_path_are_rejected()
    {
        var current = Initialize();
        var observation = Obs(
            Pos("P:2"),
            new RelativeDelta(Path(FakeWorldNames.ItemCount), DeltaOperator.Add, new IntegerValue(1), Pos("P:0")),
            new AbsoluteSet(Path(FakeWorldNames.PlayerLevel), new IntegerValue(2)),
            new RelativeDelta(Path(FakeWorldNames.ItemCount), DeltaOperator.Add, new IntegerValue(2), Pos("P:0")));

        var quarantine = AssertQuarantined(Decide(current, observation), ProjectionConflictCodes.MultipleDeltasForPath);
        AssertStateUnchanged(current, quarantine.NextProjection);
    }

    [Fact]
    public void Invalid_normalization_marks_consistent_projection_for_recalibration_and_does_not_requarantine()
    {
        var current = Initialize();
        var conflict = new ProjectionConflict(ProjectionConflictCodes.NormalizationFailed, "bad payload", null, true);
        var first = Projector().QuarantineInvalidNormalization(current, conflict);
        Assert.True(first.RequiresRecalibration);
        Assert.Equal(ConsistencyStatus.RecalibrationRequired, first.NextProjection!.Consistency);
        AssertStateUnchanged(current, first.NextProjection);

        var second = Projector().QuarantineInvalidNormalization(first.NextProjection, conflict);
        Assert.False(second.RequiresRecalibration);
        Assert.Null(second.NextProjection);
    }
}
