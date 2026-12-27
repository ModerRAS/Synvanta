using MyGardenWorld.Rules.BenefitBox;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;

namespace MyGardenWorld.Game.BenefitBox;

/// <summary>Proposes one empty-argument draw per tick; accumulated-only (raw drawCnt zero) state stays unproposed.</summary>
public sealed class BenefitBoxStrategy : IStrategy
{
    private readonly BenefitBoxConfig _config;
    private readonly BenefitBoxClaimPolicy _policy;
    public BenefitBoxStrategy(BenefitBoxConfig config, BenefitBoxClaimPolicy policy)
    { _config = config ?? throw new ArgumentNullException(nameof(config)); _policy = policy ?? throw new ArgumentNullException(nameof(policy)); }
    public PolicyRef Policy => BenefitBoxGameContracts.StrategyPolicy;
    public ValueTask<IReadOnlyList<ActionProposal>> ProposeAsync(StrategyContext context, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (context is null || !BenefitBoxGameStateMapper.TryToSnapshot(context.Projection.GameState, out var snapshot)
            || context.Projection.LastObservationId is not { } observationId || snapshot.DrawCnt == 0)
            return ValueTask.FromResult<IReadOnlyList<ActionProposal>>([]);
        var plan = BenefitBoxClaimPlanner.Plan(BenefitBoxStatusReader.ToSyncValue(snapshot), _config,
            context.Now.Value.ToUnixTimeMilliseconds(), _policy);
        if (plan.Phase != BenefitBoxClaimPlanner.PhaseReady || plan.ProposedDraws.Count == 0)
            return ValueTask.FromResult<IReadOnlyList<ActionProposal>>([]);
        var parameters = BenefitBoxGameValues.CreateArguments();
        var proposal = new ActionProposal(BenefitBoxGameContracts.DrawAction, parameters, observationId,
            context.Projection.Revision, [new Precondition(BenefitBoxGameContracts.PreconditionContract, parameters)],
            BenefitBoxGameValues.CreateExpectedEffects(snapshot.DrawCnt, snapshot.ResetAtUnixMs));
        return ValueTask.FromResult<IReadOnlyList<ActionProposal>>([proposal]);
    }
}
