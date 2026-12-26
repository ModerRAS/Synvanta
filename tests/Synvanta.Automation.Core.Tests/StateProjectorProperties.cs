using Xunit;
using FsCheck;
using FsCheck.Xunit;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Simulation;

namespace Synvanta.Automation.Core.Tests;

using static StateTestKit;

public sealed class StateProjectorProperties
{
    [Property(MaxTest = 150, QuietOnSuccess = true)]
    public bool Absolute_value_always_dominates_a_delta_on_the_same_path(int oldBalance, int delta, int newBalance)
    {
        var initial = Bound(oldBalance);
        var increment = Bound(delta);
        var absolute = Bound(newBalance);
        var current = Initialize(balance: initial, items: 1, level: 1, positionToken: "P:0");
        var observation = Obs(
            Pos("P:1"),
            new AbsoluteSet(Path(FakeWorldNames.AccountBalance), new IntegerValue(absolute)),
            new RelativeDelta(Path(FakeWorldNames.AccountBalance), DeltaOperator.Add, new IntegerValue(increment), Pos("wrong-base")));

        var decision = Decide(current, observation);
        return decision is ApplyProjection applied
            && applied.Next.Revision.Value == current.Revision.Value + 1
            && Read(applied.Next.GameState!, FakeWorldNames.AccountBalance) == absolute
            && applied.Suppressed.Count == 1
            && applied.Suppressed[0].ReasonCode == ProjectionConflictCodes.AbsoluteDominates
            && applied.Next.RemotePosition == Pos("P:1");
    }

    [Property(MaxTest = 150, QuietOnSuccess = true)]
    public bool Matching_delta_applies_exact_integer_arithmetic_and_a_mismatched_base_never_does(int seedBalance, int seedDelta, int seedPosition)
    {
        var initial = Bound(seedBalance);
        var increment = Bound(seedDelta);
        var tokenNumber = (int)(Bound(seedPosition) % 1000);
        var projectionBase = $"P:{tokenNumber}";
        var resultBase = $"P:{tokenNumber + 1}";
        var current = Initialize(balance: initial, items: 1, level: 1, positionToken: projectionBase);
        var observation = Delta(FakeWorldNames.AccountBalance, DeltaOperator.Add, increment, projectionBase, resultBase);

        var applied = Decide(current, observation) as ApplyProjection;
        if (applied is null || Read(applied.Next.GameState!, FakeWorldNames.AccountBalance) != initial + increment)
        {
            return false;
        }

        var wrongBase = Delta(FakeWorldNames.AccountBalance, DeltaOperator.Add, increment, "P:unrelated", resultBase);
        var rejected = Decide(current, wrongBase);
        return rejected is QuarantineObservation quarantine
            && quarantine.Conflict.Code == ProjectionConflictCodes.DeltaBaseMismatch
            && quarantine.RequiresRecalibration
            && quarantine.NextProjection is not null
            && quarantine.NextProjection.Consistency == ConsistencyStatus.RecalibrationRequired
            && quarantine.NextProjection.GameState is not null
            && Read(quarantine.NextProjection.GameState, FakeWorldNames.AccountBalance) == initial;
    }

    [Property(MaxTest = 150, QuietOnSuccess = true)]
    public bool Reapplying_an_applied_delta_is_quarantined_and_never_changes_the_value_twice(int seedDelta)
    {
        var increment = Bound(seedDelta);
        var current = Initialize(balance: 100, items: 3, level: 1, positionToken: "P:0");
        var observation = Delta(FakeWorldNames.ItemCount, DeltaOperator.Add, increment, "P:0", "P:1");
        var first = Decide(current, observation) as ApplyProjection;
        if (first is null || Read(first.Next.GameState!, FakeWorldNames.ItemCount) != 3 + increment)
        {
            return false;
        }

        var second = Decide(first.Next, observation);
        return second is QuarantineObservation quarantine
            && quarantine.Conflict.Code == ProjectionConflictCodes.DeltaBaseMismatch
            && quarantine.NextProjection is not null
            && quarantine.NextProjection.GameState is not null
            && Read(quarantine.NextProjection.GameState, FakeWorldNames.ItemCount) == 3 + increment
            && quarantine.NextProjection.Revision.Value == first.Next.Revision.Value + 1;
    }

    [Property(MaxTest = 150, QuietOnSuccess = true)]
    public bool A_conflicting_absolute_batch_never_partially_applies(int seedLevel, int seedItemA, int seedItemB)
    {
        var level = Bound(seedLevel);
        var itemA = Bound(seedItemA);
        var itemB = itemA == Bound(seedItemB) ? itemA + 1 : Bound(seedItemB);
        var current = Initialize(balance: 100, items: 3, level: 1, positionToken: "P:0");
        var observation = Obs(
            Pos("P:1"),
            new AbsoluteSet(Path(FakeWorldNames.PlayerLevel), new IntegerValue(level)),
            new AbsoluteSet(Path(FakeWorldNames.ItemCount), new IntegerValue(itemA)),
            new AbsoluteSet(Path(FakeWorldNames.ItemCount), new IntegerValue(itemB)));

        var decision = Decide(current, observation);
        return decision is QuarantineObservation quarantine
            && quarantine.Conflict.Code == ProjectionConflictCodes.ConflictingAbsoluteValues
            && quarantine.RequiresRecalibration
            && quarantine.NextProjection is not null
            && quarantine.NextProjection.Consistency == ConsistencyStatus.RecalibrationRequired
            && quarantine.NextProjection.Revision.Value == current.Revision.Value + 1
            && quarantine.NextProjection.GameState is not null
            && Read(quarantine.NextProjection.GameState, FakeWorldNames.PlayerLevel) == 1
            && Read(quarantine.NextProjection.GameState, FakeWorldNames.ItemCount) == 3
            && quarantine.NextProjection.RemotePosition == current.RemotePosition;
    }

    private static long Bound(int value)
    {
        var widened = (long)value;
        if (widened < 0)
        {
            widened = -widened;
        }

        return widened % 1_000_000;
    }
}
