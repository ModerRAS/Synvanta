using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.State;

namespace Synvanta.Automation.Simulation;

public sealed class FakeBalanceAtLeastEvaluator : IPreconditionEvaluator
{
    public DomainContractRef Contract => FakeActionContracts.BalanceAtLeastRef;

    public PreconditionEvaluation Evaluate(DomainObject arguments, StateProjection projection)
    {
        if (arguments is null
            || arguments.Contract != FakeActionContracts.BalanceAtLeastArgumentsRef
            || !FakeActionCatalog.TryReadSingleField(arguments, "minimum", out var minimum)
            || minimum < 0)
        {
            return new PreconditionEvaluation(PreconditionStatus.Unknown, "InvalidPreconditionArguments");
        }

        if (projection.Consistency != ConsistencyStatus.Consistent
            || projection.GameState is null
            || projection.GameState.Schema != FakeWorldNames.Schema)
        {
            return new PreconditionEvaluation(PreconditionStatus.Unknown, "ProjectionUnavailable");
        }

        if (!FakeWorldStateReader.TryRead(projection.GameState, FakeWorldNames.AccountBalance, out var balance))
        {
            return new PreconditionEvaluation(PreconditionStatus.Unknown, "BalanceUnavailable");
        }

        return balance >= minimum
            ? new PreconditionEvaluation(PreconditionStatus.Satisfied, "BalanceCoversCost")
            : new PreconditionEvaluation(PreconditionStatus.Unsatisfied, "InsufficientBalance", $"Required {minimum}, observed {balance}.");
    }
}

internal static class FakeWorldStateReader
{
    public static bool TryRead(GameState? state, string fieldName, out long value)
    {
        value = 0;
        if (state?.Root?.Fields is null)
        {
            return false;
        }

        foreach (var field in state.Root.Fields)
        {
            if (string.Equals(field.Name, fieldName, StringComparison.Ordinal))
            {
                if (field.Value is IntegerValue integer)
                {
                    value = integer.Value;
                    return true;
                }

                return false;
            }
        }

        return false;
    }
}
