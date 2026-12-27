using MyGardenWorld.Rules.Achievements;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Runtime;
using Synvanta.Automation.Contracts.State;

namespace MyGardenWorld.Game.Achievements;

/// <summary>Recomputes the strict claim plan against the decision-time projection.</summary>
public sealed class AchievementPreconditionEvaluator : IPreconditionEvaluator
{
    private readonly AchievementScanConfig? _config;
    private readonly AchievementClaimPolicy _policy;

    public AchievementPreconditionEvaluator(AchievementScanConfig? config, AchievementClaimPolicy policy)
    {
        _config = config;
        _policy = policy ?? throw new ArgumentNullException(nameof(policy));
    }

    public DomainContractRef Contract => AchievementGameContracts.PreconditionContract;

    public PreconditionEvaluation Evaluate(DomainObject arguments, StateProjection projection)
    {
        if (!AchievementGameValues.TryReadTaskId(arguments, out var taskId, out _))
        {
            return new PreconditionEvaluation(PreconditionStatus.Unsatisfied, "AchievementInvalidArguments");
        }

        if (projection is null || projection.Consistency != ConsistencyStatus.Consistent || projection.GameState is null)
        {
            return new PreconditionEvaluation(PreconditionStatus.Unknown, "AchievementProjectionUnavailable");
        }

        if (!AchievementGameStateMapper.TryToSnapshot(projection.GameState, out var snapshot))
        {
            return new PreconditionEvaluation(PreconditionStatus.Unknown, "AchievementStateMalformed");
        }

        var plan = AchievementClaimPlanner.Plan(
            AchievementGameStateMapper.ToSyncValue(snapshot), _config, _policy);
        return plan.CanDispatchSingleClaim && plan.SelectedTaskId == taskId
            ? new PreconditionEvaluation(PreconditionStatus.Satisfied, "AchievementTaskEligible")
            : new PreconditionEvaluation(PreconditionStatus.Unsatisfied, "AchievementTaskNotEligible");
    }
}
