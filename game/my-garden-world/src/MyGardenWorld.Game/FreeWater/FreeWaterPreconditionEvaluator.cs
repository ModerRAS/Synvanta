using MyGardenWorld.Rules.GardenWater;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Runtime;
using Synvanta.Automation.Contracts.State;

namespace MyGardenWorld.Game.FreeWater;

public sealed class FreeWaterPreconditionEvaluator : IPreconditionEvaluator
{
    private readonly FreeWaterGamePolicy _policy; private readonly TimeZoneInfo _timeZone; private readonly IClock _clock;
    private readonly IReadOnlyList<FreeWaterWindow>? _windows;
    public FreeWaterPreconditionEvaluator(FreeWaterGamePolicy policy, TimeZoneInfo timeZone, IClock clock)
    { _policy = policy ?? throw new ArgumentNullException(nameof(policy)); _timeZone = timeZone ?? throw new ArgumentNullException(nameof(timeZone));
      _clock = clock ?? throw new ArgumentNullException(nameof(clock)); _windows = policy.Windows?.ToArray(); }
    public DomainContractRef Contract => FreeWaterGameContracts.PreconditionContract;
    public PreconditionEvaluation Evaluate(DomainObject arguments, StateProjection projection)
    {
        if (!FreeWaterGameValues.TryReadArguments(arguments, out var requestedIdx, out _))
            return new(PreconditionStatus.Unsatisfied, "FreeWaterInvalidArguments", "FreeWaterInvalidArguments");
        if (projection is null || projection.Consistency != ConsistencyStatus.Consistent || projection.GameState is null)
            return new(PreconditionStatus.Unknown, "FreeWaterProjectionUnavailable", "FreeWaterProjectionUnavailable");
        if (!FreeWaterGameStateMapper.TryToSnapshot(projection.GameState, out var snapshot))
            return new(PreconditionStatus.Unknown, "FreeWaterStateMalformed", "FreeWaterStateMalformed");
        var nowMs = _clock.UtcNow.Value.ToUnixTimeMilliseconds();
        var authority = WaterAuthorityState.FromServerSnapshot(new(true, snapshot.AuthoritativeWater, "$usrTot", null), nowMs);
        var plan = FreeWaterEligibilityPlanner.PlanWithAuthority(FreeWaterGameStateMapper.ToSyncValue(snapshot), _windows,
            _policy.Enabled, authority, _policy.Threshold, nowMs, _timeZone);
        return plan.PlannedRequest is { } request && request.Idx == requestedIdx
            ? new(PreconditionStatus.Satisfied, "FreeWaterEligible")
            : new(PreconditionStatus.Unsatisfied, "FreeWaterNotEligible", "FreeWaterNotEligible");
    }
}
