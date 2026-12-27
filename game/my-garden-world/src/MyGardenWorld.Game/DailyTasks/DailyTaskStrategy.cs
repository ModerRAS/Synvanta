using MyGardenWorld.Rules.DailyTasks;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;

namespace MyGardenWorld.Game.DailyTasks;

/// <summary>Proposes at most one task recv per tick from explicit policy; never proposes enter, box, or refresh.</summary>
public sealed class DailyTaskStrategy : IStrategy
{
    private readonly DailyTaskStaticConfig? _config;
    private readonly DailyTaskClaimPolicy _policy;
    private readonly TimeZoneInfo _timeZone;

    public DailyTaskStrategy(DailyTaskStaticConfig? config, DailyTaskClaimPolicy policy, TimeZoneInfo timeZone)
    {
        _config = config;
        _policy = policy ?? throw new ArgumentNullException(nameof(policy));
        _timeZone = timeZone ?? throw new ArgumentNullException(nameof(timeZone));
    }

    public PolicyRef Policy => DailyTaskGameContracts.StrategyPolicy;

    public ValueTask<IReadOnlyList<ActionProposal>> ProposeAsync(StrategyContext context, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (context is null
            || context.Projection.GameState is null
            || !DailyTaskGameStateMapper.TryToSnapshot(context.Projection.GameState, out var snapshot)
            || context.Projection.LastObservationId is not { } observationId)
        {
            return ValueTask.FromResult<IReadOnlyList<ActionProposal>>([]);
        }

        var businessDay = DailyTaskGameContracts.BusinessDayOf(context.Now, _timeZone);
        var plan = DailyTaskClaimPlanner.Plan(
            DailyTaskGameStateMapper.ToSyncValue(snapshot), _config, businessDay, _timeZone, _policy);
        if (!plan.CanDispatchSingleClaim || plan.Requests.Count != 1
            || plan.SelectedType is not { } type || plan.TargetCount is not { } target)
        {
            return ValueTask.FromResult<IReadOnlyList<ActionProposal>>([]);
        }

        var taskId = plan.Requests[0].Id;
        var parameters = DailyTaskGameValues.CreateArguments(taskId);
        var proposal = new ActionProposal(
            DailyTaskGameContracts.ClaimAction,
            parameters,
            observationId,
            context.Projection.Revision,
            [new Precondition(DailyTaskGameContracts.PreconditionContract, parameters)],
            DailyTaskGameValues.CreateExpectedEffects(taskId, type, target));
        return ValueTask.FromResult<IReadOnlyList<ActionProposal>>([proposal]);
    }
}
