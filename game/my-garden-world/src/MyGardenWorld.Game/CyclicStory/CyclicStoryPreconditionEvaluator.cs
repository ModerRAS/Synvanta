using MyGardenWorld.Rules.CyclicStory;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.State;

namespace MyGardenWorld.Game.CyclicStory;

/// <summary>
/// Evaluation-only precondition: re-evaluates admission from the current projected ledger,
/// the injected policy/read model and the explicit period key. It never reserves, writes,
/// enters the activity, or treats an eligible candidate as authorization to claim.
/// </summary>
public sealed class CyclicStoryPreconditionEvaluator : IPreconditionEvaluator
{
    private readonly CyclicStoryOrderPolicy _policy;
    private readonly CyclicStoryOrderReadModel _model;
    private readonly string _periodKey;

    public CyclicStoryPreconditionEvaluator(CyclicStoryOrderPolicy policy, CyclicStoryOrderReadModel model, string periodKey)
    {
        _policy = policy ?? throw new ArgumentNullException(nameof(policy));
        _model = model ?? throw new ArgumentNullException(nameof(model));
        if (string.IsNullOrWhiteSpace(periodKey)) throw new ArgumentException("Period key must not be empty.", nameof(periodKey));
        _periodKey = periodKey;
    }

    public DomainContractRef Contract => CyclicStoryEvaluationContracts.PreconditionContract;

    public PreconditionEvaluation Evaluate(DomainObject arguments, StateProjection projection)
    {
        if (!CyclicStoryEvaluationValues.TryReadArguments(arguments, out var batchId, out var periodKey, out var orderIdx))
            return new PreconditionEvaluation(PreconditionStatus.Unsatisfied, "CyclicStoryInvalidArguments", "CyclicStoryInvalidArguments");
        if (projection is null || projection.Consistency != ConsistencyStatus.Consistent || projection.GameState is null)
            return new PreconditionEvaluation(PreconditionStatus.Unknown, "CyclicStoryProjectionUnavailable", "CyclicStoryProjectionUnavailable");
        if (!CyclicStoryEvaluationStateMapper.TryToLedger(projection.GameState, out var ledger))
            return new PreconditionEvaluation(PreconditionStatus.Unknown, "CyclicStoryLedgerUnavailable", "CyclicStoryLedgerUnavailable");
        var decision = CyclicStoryOrderAdmissionRules.Evaluate(_policy, _model, ledger, _periodKey);
        if (!decision.Eligible)
            return new PreconditionEvaluation(PreconditionStatus.Unsatisfied, "CyclicStoryNotEligible", decision.Reason);
        if (_model.BatchId != batchId || periodKey != _periodKey || !decision.Candidates.Any(c => c.OrderIdx == orderIdx))
            return new PreconditionEvaluation(PreconditionStatus.Unsatisfied, "CyclicStoryTargetNotCandidate", decision.Reason);
        return new PreconditionEvaluation(PreconditionStatus.Satisfied, "CyclicStoryEligible", decision.Reason);
    }
}