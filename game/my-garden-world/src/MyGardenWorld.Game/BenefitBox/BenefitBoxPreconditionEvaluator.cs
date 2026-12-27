using MyGardenWorld.Rules.BenefitBox;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Runtime;
using Synvanta.Automation.Contracts.State;

namespace MyGardenWorld.Game.BenefitBox;

public sealed class BenefitBoxPreconditionEvaluator : IPreconditionEvaluator
{
    private readonly BenefitBoxConfig _config; private readonly BenefitBoxClaimPolicy _policy; private readonly IClock _clock;
    public BenefitBoxPreconditionEvaluator(BenefitBoxConfig config, BenefitBoxClaimPolicy policy, IClock clock)
    { _config = config ?? throw new ArgumentNullException(nameof(config)); _policy = policy ?? throw new ArgumentNullException(nameof(policy)); _clock = clock ?? throw new ArgumentNullException(nameof(clock)); }
    public DomainContractRef Contract => BenefitBoxGameContracts.PreconditionContract;
    public PreconditionEvaluation Evaluate(DomainObject arguments, StateProjection projection)
    {
        if (!BenefitBoxGameValues.TryReadArguments(arguments))
            return new PreconditionEvaluation(PreconditionStatus.Unsatisfied, "BenefitBoxInvalidArguments", "BenefitBoxInvalidArguments");
        if (projection is null || projection.Consistency != ConsistencyStatus.Consistent || projection.GameState is null)
            return new PreconditionEvaluation(PreconditionStatus.Unknown, "BenefitBoxProjectionUnavailable", "BenefitBoxProjectionUnavailable");
        if (!BenefitBoxGameStateMapper.TryToSnapshot(projection.GameState, out var snapshot) || snapshot.DrawCnt == 0)
            return new PreconditionEvaluation(PreconditionStatus.Unsatisfied, "BenefitBoxNotEligible", "BenefitBoxNotEligible");
        var plan = BenefitBoxClaimPlanner.Plan(BenefitBoxStatusReader.ToSyncValue(snapshot), _config,
            _clock.UtcNow.Value.ToUnixTimeMilliseconds(), _policy);
        return plan.Phase == BenefitBoxClaimPlanner.PhaseReady && plan.ProposedDraws.Count > 0
            ? new PreconditionEvaluation(PreconditionStatus.Satisfied, "BenefitBoxEligible")
            : new PreconditionEvaluation(PreconditionStatus.Unsatisfied, "BenefitBoxNotEligible", "BenefitBoxNotEligible");
    }
}
