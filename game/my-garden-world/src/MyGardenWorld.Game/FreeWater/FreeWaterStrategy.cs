using MyGardenWorld.Rules.GardenWater;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;

namespace MyGardenWorld.Game.FreeWater;

/// <summary>Explicit settings for the single free-water slot action; disabled by default at host composition.</summary>
public sealed record FreeWaterGamePolicy(bool Enabled, int Threshold = FreeWaterEligibilityPlanner.DefaultThreshold,
    IReadOnlyList<FreeWaterWindow>? Windows = null);

public sealed class FreeWaterStrategy : IStrategy
{
    private readonly FreeWaterGamePolicy _policy;
    private readonly TimeZoneInfo _timeZone;
    private readonly IReadOnlyList<FreeWaterWindow>? _windows;
    public FreeWaterStrategy(FreeWaterGamePolicy policy, TimeZoneInfo timeZone)
    { _policy = policy ?? throw new ArgumentNullException(nameof(policy)); _timeZone = timeZone ?? throw new ArgumentNullException(nameof(timeZone));
      _windows = policy.Windows?.ToArray(); }
    public PolicyRef Policy => FreeWaterGameContracts.StrategyPolicy;
    public ValueTask<IReadOnlyList<ActionProposal>> ProposeAsync(StrategyContext context, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (context is null || !FreeWaterGameStateMapper.TryToSnapshot(context.Projection.GameState, out var snapshot)
            || context.Projection.LastObservationId is not { } observationId) return ValueTask.FromResult<IReadOnlyList<ActionProposal>>([]);
        var nowMs = context.Now.Value.ToUnixTimeMilliseconds();
        var authority = WaterAuthorityState.FromServerSnapshot(new(true, snapshot.AuthoritativeWater, "$usrTot", null), nowMs);
        var plan = FreeWaterEligibilityPlanner.PlanWithAuthority(FreeWaterGameStateMapper.ToSyncValue(snapshot), _windows,
            _policy.Enabled, authority, _policy.Threshold, nowMs, _timeZone);
        if (plan.PlannedRequest is not { } request) return ValueTask.FromResult<IReadOnlyList<ActionProposal>>([]);
        var parameters = FreeWaterGameValues.CreateArguments(request.Idx);
        var proposal = new ActionProposal(FreeWaterGameContracts.RecvAction, parameters, observationId,
            context.Projection.Revision, [new Precondition(FreeWaterGameContracts.PreconditionContract, parameters)],
            FreeWaterGameValues.CreateExpectedEffects(snapshot.AuthoritativeWater, request.Idx));
        return ValueTask.FromResult<IReadOnlyList<ActionProposal>>([proposal]);
    }
}
