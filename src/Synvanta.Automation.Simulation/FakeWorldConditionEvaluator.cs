using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Scheduling;
using Synvanta.Automation.Contracts.State;

namespace Synvanta.Automation.Simulation;

public static class FakeConditionContracts
{
    public const string PlayerLevelBelowId = "fake.player-level-below";
    public static readonly DomainContractRef PlayerLevelBelow = new(PlayerLevelBelowId, 1);
}

/// <summary>Pure fictional condition: true while the projected PlayerLevel is below the argument threshold.</summary>
public sealed class FakeWorldConditionEvaluator : ITriggerConditionEvaluator
{
    public DomainContractRef Contract => FakeConditionContracts.PlayerLevelBelow;

    public ConditionTruth Evaluate(DomainObject arguments, StateProjection projection)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(projection);
        if (arguments.Contract != Contract || projection.Consistency != ConsistencyStatus.Consistent || projection.GameState is not { } state || state.Schema != FakeWorldNames.Schema)
        {
            return ConditionTruth.Unknown;
        }

        if (arguments.Values.Fields.Count != 1 || arguments.Values.Fields[0].Name != "level" || arguments.Values.Fields[0].Value is not IntegerValue threshold || threshold.Value <= 0)
        {
            return ConditionTruth.Unknown;
        }

        if (!FakeWorldStateReader.TryRead(state, FakeWorldNames.PlayerLevel, out var level))
        {
            return ConditionTruth.Unknown;
        }

        return level < threshold.Value ? ConditionTruth.True : ConditionTruth.False;
    }
}
