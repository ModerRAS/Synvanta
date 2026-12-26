using Xunit;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Core.State;
using Synvanta.Automation.Simulation;

namespace Synvanta.Automation.Core.Tests;

internal static class StateTestKit
{
    public static readonly FakeWorldSchema Schema = new();
    public static readonly FakeWorldNormalizer Normalizer = new();
    public static readonly PortfolioScoreProjector Derived = new();

    public static StateProjector Projector() => new(Schema, Derived);

    public static ProjectionDecision Decide(StateProjection? current, NormalizedObservation observation)
    {
        return Projector().Decide(current, observation, ObservationId.New());
    }

    public static ProjectionDecision Decide(StateProjection? current, NormalizedObservation observation, ObservationId observationId)
    {
        return Projector().Decide(current, observation, observationId);
    }

    public static RemotePosition Pos(string token) => new(FakeWorldNames.RemoteNamespace, token);

    public static StatePath Path(string field) => StatePath.ForField(field);

    public static GameState State(long balance = 1000, long items = 3, long level = 1)
    {
        return new GameState(
            FakeWorldNames.Schema,
            new ObjectValue(
            [
                new DomainField(FakeWorldNames.AccountBalance, new IntegerValue(balance)),
                new DomainField(FakeWorldNames.ItemCount, new IntegerValue(items)),
                new DomainField(FakeWorldNames.PlayerLevel, new IntegerValue(level)),
            ]));
    }

    public static long Read(GameState state, string field)
    {
        foreach (var candidate in state.Root.Fields)
        {
            if (candidate.Name == field && candidate.Value is IntegerValue integer)
            {
                return integer.Value;
            }
        }

        throw new InvalidOperationException($"Missing field {field}.");
    }

    public static NormalizedObservation Obs(RemotePosition? resultPosition, params NormalizedUpdate[] updates)
    {
        return new NormalizedObservation(FakeWorldNames.Schema, resultPosition, updates, new NormalizerRef("test", 1));
    }

    public static NormalizedObservation Snapshot(
        long balance = 1000,
        long items = 3,
        long level = 1,
        string positionToken = "P:0")
    {
        return Obs(Pos(positionToken), new FullSnapshot(State(balance, items, level)));
    }

    public static StateProjection Initialize(long balance = 1000, long items = 3, long level = 1, string positionToken = "P:0")
    {
        var decision = Decide(null, Snapshot(balance, items, level, positionToken));
        return Assert.IsType<ApplyProjection>(decision).Next;
    }

    public static NormalizedObservation Set(string field, long value, string? expectedBase = null, string resultPosition = "P:1")
    {
        return Obs(
            Pos(resultPosition),
            new AbsoluteSet(Path(field), new IntegerValue(value), expectedBase is null ? null : Pos(expectedBase)));
    }

    public static NormalizedObservation Delta(string field, DeltaOperator op, long operand, string requiredBase, string resultPosition = "P:1")
    {
        return Obs(
            Pos(resultPosition),
            new RelativeDelta(Path(field), op, new IntegerValue(operand), Pos(requiredBase)));
    }

    public static QuarantineObservation AssertQuarantined(ProjectionDecision decision, string expectedCode)
    {
        var quarantine = Assert.IsType<QuarantineObservation>(decision);
        Assert.Equal(expectedCode, quarantine.Conflict.Code);
        return quarantine;
    }

    public static void AssertStateUnchanged(StateProjection previous, StateProjection? next)
    {
        Assert.NotNull(next);
        Assert.True(previous.GameState!.Root.ValueEquals(next!.GameState!.Root));
        Assert.Equal(previous.RemotePosition, next.RemotePosition);
        Assert.Equal(previous.LastSnapshotId, next.LastSnapshotId);
        Assert.Equal(previous.LastObservationId, next.LastObservationId);
    }
}
