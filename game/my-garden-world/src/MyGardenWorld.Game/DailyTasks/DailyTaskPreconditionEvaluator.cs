using MyGardenWorld.Rules.DailyTasks;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Runtime;
using Synvanta.Automation.Contracts.State;

namespace MyGardenWorld.Game.DailyTasks;

/// <summary>Recomputes default-disabled single-task planning with injected clock and explicit timezone.</summary>
public sealed class DailyTaskPreconditionEvaluator : IPreconditionEvaluator
{
    private readonly DailyTaskStaticConfig? _config;
    private readonly DailyTaskClaimPolicy _policy;
    private readonly TimeZoneInfo _timeZone;
    private readonly IClock _clock;

    public DailyTaskPreconditionEvaluator(DailyTaskStaticConfig? config, DailyTaskClaimPolicy policy, TimeZoneInfo timeZone, IClock clock)
    {
        _config = config;
        _policy = policy ?? throw new ArgumentNullException(nameof(policy));
        _timeZone = timeZone ?? throw new ArgumentNullException(nameof(timeZone));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public DomainContractRef Contract => DailyTaskGameContracts.PreconditionContract;

    public PreconditionEvaluation Evaluate(DomainObject arguments, StateProjection projection)
    {
        if (!DailyTaskGameValues.TryReadTaskId(arguments, out var taskId, out _))
        {
            return new PreconditionEvaluation(PreconditionStatus.Unsatisfied, "DailyTaskInvalidArguments");
        }

        if (projection is null || projection.Consistency != ConsistencyStatus.Consistent || projection.GameState is null)
        {
            return new PreconditionEvaluation(PreconditionStatus.Unknown, "DailyTaskProjectionUnavailable");
        }

        if (!DailyTaskGameStateMapper.TryToSnapshot(projection.GameState, out var snapshot))
        {
            return new PreconditionEvaluation(PreconditionStatus.Unknown, "DailyTaskStateMalformed");
        }

        var businessDay = DailyTaskGameContracts.BusinessDayOf(_clock.UtcNow, _timeZone);
        var plan = DailyTaskClaimPlanner.Plan(
            DailyTaskGameStateMapper.ToSyncValue(snapshot), _config, businessDay, _timeZone, _policy);
        return plan.CanDispatchSingleClaim && plan.Requests.Count == 1 && plan.Requests[0].Id == taskId
            ? new PreconditionEvaluation(PreconditionStatus.Satisfied, "DailyTaskEligible")
            : new PreconditionEvaluation(PreconditionStatus.Unsatisfied, "DailyTaskNotEligible");
    }
}
