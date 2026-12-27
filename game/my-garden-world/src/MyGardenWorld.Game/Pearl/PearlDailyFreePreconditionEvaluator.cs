using MyGardenWorld.Rules.Pearl;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Runtime;
using Synvanta.Automation.Contracts.State;

namespace MyGardenWorld.Game.Pearl;

/// <summary>Recomputes the explicit-timezone daily-free gate with the injected clock and policy.</summary>
public sealed class PearlDailyFreePreconditionEvaluator : IPreconditionEvaluator
{
    private readonly PearlDailyFreePolicy _policy;
    private readonly TimeZoneInfo _timeZone;
    private readonly IClock _clock;
    public PearlDailyFreePreconditionEvaluator(PearlDailyFreePolicy policy, TimeZoneInfo timeZone, IClock clock)
    {
        _policy = policy ?? throw new ArgumentNullException(nameof(policy));
        _timeZone = timeZone ?? throw new ArgumentNullException(nameof(timeZone));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }
    public DomainContractRef Contract => PearlDailyFreeGameContracts.PreconditionContract;
    public PreconditionEvaluation Evaluate(DomainObject arguments, StateProjection projection)
    {
        if (!PearlDailyFreeGameValues.TryReadArguments(arguments))
            return new PreconditionEvaluation(PreconditionStatus.Unsatisfied, "PearlDailyFreeInvalidArguments");
        if (projection is null || projection.Consistency != ConsistencyStatus.Consistent || projection.GameState is null)
            return new PreconditionEvaluation(PreconditionStatus.Unknown, "PearlDailyFreeProjectionUnavailable", "PearlDailyFreeProjectionUnavailable");
        if (!PearlDailyFreeGameStateMapper.TryToSnapshot(projection.GameState, out var snapshot))
            return new PreconditionEvaluation(PreconditionStatus.Unknown, "PearlDailyFreeStateMalformed", "PearlDailyFreeStateMalformed");
        var plan = PearlDailyFreePlanner.Plan(PearlDailyFreeGameStateMapper.ToSyncValue(snapshot), _policy,
            _clock.UtcNow.Value.ToUnixTimeMilliseconds(), _timeZone);
        return plan.Phase == PearlDailyFreePlanner.PhaseReady && plan.PlannedRequest is not null
            ? new PreconditionEvaluation(PreconditionStatus.Satisfied, "PearlDailyFreeEligible")
            : new PreconditionEvaluation(PreconditionStatus.Unsatisfied, "PearlDailyFreeNotEligible", "PearlDailyFreeNotEligible");
    }
}
