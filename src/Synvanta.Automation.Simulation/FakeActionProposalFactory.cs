using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.State;

namespace Synvanta.Automation.Simulation;

/// <summary>Pure proposal factory for the fictional application rules. No execution or persistence capability.</summary>
public static class FakeActionProposalFactory
{
    public static ActionProposal CreateBuyItemProposal(StateProjection projection, long quantity = 1)
    {
        var (observationId, revision) = ProjectionBase(projection);
        if (quantity <= 0 || quantity > FakeActionContracts.MaxQuantity)
        {
            throw new ArgumentOutOfRangeException(nameof(quantity));
        }

        var cost = checked(quantity * FakeActionContracts.BuyItemUnitPrice);
        var parameters = Object(FakeActionContracts.BuyItemParametersRef, ("quantity", quantity));
        var precondition = new Precondition(
            FakeActionContracts.BalanceAtLeastRef,
            Object(FakeActionContracts.BalanceAtLeastArgumentsRef, ("minimum", cost)));
        var expectedEffects = ExpectedEffects(FakeActionContracts.BuyItemEffectKind, ("quantity", quantity));
        return new ActionProposal(
            FakeActionContracts.BuyItemType,
            parameters,
            observationId,
            revision,
            [precondition],
            expectedEffects);
    }

    public static ActionProposal CreateGainExperienceProposal(StateProjection projection, long amount = 1)
    {
        var (observationId, revision) = ProjectionBase(projection);
        if (amount <= 0 || amount > FakeActionContracts.MaxQuantity)
        {
            throw new ArgumentOutOfRangeException(nameof(amount));
        }

        var parameters = Object(FakeActionContracts.GainExperienceParametersRef, ("amount", amount));
        var expectedEffects = ExpectedEffects(FakeActionContracts.GainExperienceEffectKind, ("amount", amount));
        return new ActionProposal(
            FakeActionContracts.GainExperienceType,
            parameters,
            observationId,
            revision,
            [],
            expectedEffects);
    }

    private static (ObservationId ObservationId, ProjectionRevision Revision) ProjectionBase(StateProjection projection)
    {
        ArgumentNullException.ThrowIfNull(projection);
        if (projection.GameState is null || projection.LastObservationId is null)
        {
            throw new InvalidOperationException("Cannot propose an action without an observed game state.");
        }

        return (projection.LastObservationId.Value, projection.Revision);
    }

    private static DomainObject Object(DomainContractRef contract, params (string Name, long Value)[] fields)
    {
        var domainFields = fields.Select(static field => new DomainField(field.Name, new IntegerValue(field.Value))).ToArray();
        return new DomainObject(contract, new ObjectValue(domainFields));
    }

    private static ExpectedEffects ExpectedEffects(string kind, params (string Name, long Value)[] fields)
    {
        var arguments = Object(FakeActionContracts.EffectArgumentsRef, fields);
        return new ExpectedEffects(
            FakeActionContracts.ExpectedEffectsRef,
            [new ExpectedEffect(kind, arguments)]);
    }
}
