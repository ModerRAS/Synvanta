using MyGardenWorld.Rules.Pearl;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;

namespace MyGardenWorld.Game.Pearl;

/// <summary>Proposes at most one daily-free claim from explicit enablement and injected time/timezone.</summary>
public sealed class PearlDailyFreeStrategy : IStrategy
{
    private readonly PearlDailyFreePolicy _policy;
    private readonly TimeZoneInfo _timeZone;
    public PearlDailyFreeStrategy(PearlDailyFreePolicy policy, TimeZoneInfo timeZone)
    {
        _policy = policy ?? throw new ArgumentNullException(nameof(policy));
        _timeZone = timeZone ?? throw new ArgumentNullException(nameof(timeZone));
    }
    public PolicyRef Policy => PearlDailyFreeGameContracts.StrategyPolicy;
    public ValueTask<IReadOnlyList<ActionProposal>> ProposeAsync(StrategyContext context, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (context is null || !PearlDailyFreeGameStateMapper.TryToSnapshot(context.Projection.GameState, out var snapshot)
            || context.Projection.LastObservationId is not { } observationId)
            return ValueTask.FromResult<IReadOnlyList<ActionProposal>>([]);
        var plan = PearlDailyFreePlanner.Plan(PearlDailyFreeGameStateMapper.ToSyncValue(snapshot), _policy,
            context.Now.Value.ToUnixTimeMilliseconds(), _timeZone);
        if (plan.Phase != PearlDailyFreePlanner.PhaseReady || plan.PlannedRequest is null
            || plan.RecvDailyDateUnixMs is not { } previous || plan.NowLocalDay is not { } expectedDay)
            return ValueTask.FromResult<IReadOnlyList<ActionProposal>>([]);
        var parameters = PearlDailyFreeGameValues.CreateArguments();
        var proposal = new ActionProposal(PearlDailyFreeGameContracts.ClaimAction, parameters, observationId,
            context.Projection.Revision,
            [new Precondition(PearlDailyFreeGameContracts.PreconditionContract, parameters)],
            PearlDailyFreeGameValues.CreateExpectedEffects(previous, expectedDay));
        return ValueTask.FromResult<IReadOnlyList<ActionProposal>>([proposal]);
    }
}
