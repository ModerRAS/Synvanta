using MyGardenWorld.Rules.Achievements;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;

namespace MyGardenWorld.Game.Achievements;

/// <summary>Proposes at most one explicitly approved, unclaimed, eligible achievement per tick.</summary>
public sealed class AchievementStrategy : IStrategy
{
    private readonly AchievementScanConfig? _config;
    private readonly AchievementClaimPolicy _policy;

    public AchievementStrategy(AchievementScanConfig? config, AchievementClaimPolicy policy)
    {
        _config = config;
        _policy = policy ?? throw new ArgumentNullException(nameof(policy));
    }

    public PolicyRef Policy => AchievementGameContracts.StrategyPolicy;

    public ValueTask<IReadOnlyList<ActionProposal>> ProposeAsync(StrategyContext context, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (context is null
            || context.Projection.GameState is null
            || !AchievementGameStateMapper.TryToSnapshot(context.Projection.GameState, out var snapshot)
            || context.Projection.LastObservationId is not { } observationId)
        {
            return ValueTask.FromResult<IReadOnlyList<ActionProposal>>([]);
        }

        var plan = AchievementClaimPlanner.Plan(AchievementGameStateMapper.ToSyncValue(snapshot), _config, _policy);
        if (!plan.CanDispatchSingleClaim || plan.SelectedTaskId is not { } taskId || plan.BeforeRecvCount is not { } before)
        {
            return ValueTask.FromResult<IReadOnlyList<ActionProposal>>([]);
        }

        var parameters = AchievementGameValues.CreateArguments(taskId);
        var proposal = new ActionProposal(
            AchievementGameContracts.ClaimAction,
            parameters,
            observationId,
            context.Projection.Revision,
            [new Precondition(AchievementGameContracts.PreconditionContract, parameters)],
            AchievementGameValues.CreateExpectedEffects(taskId, before));
        return ValueTask.FromResult<IReadOnlyList<ActionProposal>>([proposal]);
    }
}
