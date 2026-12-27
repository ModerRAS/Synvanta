using MyGardenWorld.Rules.Collection;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;

namespace MyGardenWorld.Game.Collection;

/// <summary>Proposes at most one default-disabled, explicitly enabled collection {type} request per tick.</summary>
public sealed class CollectionStrategy : IStrategy
{
    private readonly CollectionStaticConfig? _config;
    private readonly CollectionClaimPolicy _policy;

    public CollectionStrategy(CollectionStaticConfig? config, CollectionClaimPolicy policy)
    {
        _config = config;
        _policy = policy ?? throw new ArgumentNullException(nameof(policy));
    }

    public PolicyRef Policy => CollectionGameContracts.StrategyPolicy;

    public ValueTask<IReadOnlyList<ActionProposal>> ProposeAsync(StrategyContext context, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (context is null
            || context.Projection.GameState is null
            || !CollectionGameStateMapper.TryToSnapshot(context.Projection.GameState, out var snapshot)
            || context.Projection.LastObservationId is not { } observationId)
        {
            return ValueTask.FromResult<IReadOnlyList<ActionProposal>>([]);
        }

        var plan = CollectionClaimPlanner.Plan(CollectionGameStateMapper.ToSyncValue(snapshot), _config, _policy);
        if (!plan.CanDispatchSingleClaim || plan.Requests.Count != 1 || plan.SelectedType is not { } type)
        {
            return ValueTask.FromResult<IReadOnlyList<ActionProposal>>([]);
        }

        var request = plan.Requests[0];
        var parameters = CollectionGameValues.CreateArguments(type);
        var proposal = new ActionProposal(
            CollectionGameContracts.ClaimAction,
            parameters,
            observationId,
            context.Projection.Revision,
            [new Precondition(CollectionGameContracts.PreconditionContract, parameters)],
            CollectionGameValues.CreateExpectedEffects(type, request.CandidateTierIds));
        return ValueTask.FromResult<IReadOnlyList<ActionProposal>>([proposal]);
    }
}
