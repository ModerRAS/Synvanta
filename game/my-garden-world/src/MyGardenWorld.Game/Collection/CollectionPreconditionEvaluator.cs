using MyGardenWorld.Rules.Collection;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Runtime;
using Synvanta.Automation.Contracts.State;

namespace MyGardenWorld.Game.Collection;

/// <summary>Recomputes the pure single-type plan against the decision-time projection.</summary>
public sealed class CollectionPreconditionEvaluator : IPreconditionEvaluator
{
    private readonly CollectionStaticConfig? _config;
    private readonly CollectionClaimPolicy _policy;

    public CollectionPreconditionEvaluator(CollectionStaticConfig? config, CollectionClaimPolicy policy)
    {
        _config = config;
        _policy = policy ?? throw new ArgumentNullException(nameof(policy));
    }

    public DomainContractRef Contract => CollectionGameContracts.PreconditionContract;

    public PreconditionEvaluation Evaluate(DomainObject arguments, StateProjection projection)
    {
        if (!CollectionGameValues.TryReadType(arguments, out var type, out _))
        {
            return new PreconditionEvaluation(PreconditionStatus.Unsatisfied, "CollectionInvalidArguments");
        }

        if (projection is null || projection.Consistency != ConsistencyStatus.Consistent || projection.GameState is null)
        {
            return new PreconditionEvaluation(PreconditionStatus.Unknown, "CollectionProjectionUnavailable");
        }

        if (!CollectionGameStateMapper.TryToSnapshot(projection.GameState, out var snapshot))
        {
            return new PreconditionEvaluation(PreconditionStatus.Unknown, "CollectionStateMalformed");
        }

        var plan = CollectionClaimPlanner.Plan(CollectionGameStateMapper.ToSyncValue(snapshot), _config, _policy);
        return plan.CanDispatchSingleClaim && plan.SelectedType == type
            ? new PreconditionEvaluation(PreconditionStatus.Satisfied, "CollectionTypeEligible")
            : new PreconditionEvaluation(PreconditionStatus.Unsatisfied, "CollectionTypeNotEligible");
    }
}
