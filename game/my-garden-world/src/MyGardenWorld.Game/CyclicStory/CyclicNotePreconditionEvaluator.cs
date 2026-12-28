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
public sealed class CyclicNotePreconditionEvaluator : IPreconditionEvaluator
{
    private readonly CyclicNoteRewardPolicy _policy;
    private readonly CyclicNoteRewardReadModel _model;
    private readonly string _periodKey;

    public CyclicNotePreconditionEvaluator(CyclicNoteRewardPolicy policy, CyclicNoteRewardReadModel model, string periodKey)
    {
        _policy = policy ?? throw new ArgumentNullException(nameof(policy));
        _model = model ?? throw new ArgumentNullException(nameof(model));
        if (string.IsNullOrWhiteSpace(periodKey)) throw new ArgumentException("Period key must not be empty.", nameof(periodKey));
        _periodKey = periodKey;
    }

    public DomainContractRef Contract => CyclicNoteEvaluationContracts.PreconditionContract;

    public PreconditionEvaluation Evaluate(DomainObject arguments, StateProjection projection)
    {
        if (!CyclicNoteEvaluationValues.TryReadArguments(arguments, out var batchId, out var periodKey, out var taskId))
            return new PreconditionEvaluation(PreconditionStatus.Unsatisfied, "CyclicNoteInvalidArguments", "CyclicNoteInvalidArguments");
        if (projection is null || projection.Consistency != ConsistencyStatus.Consistent || projection.GameState is null)
            return new PreconditionEvaluation(PreconditionStatus.Unknown, "CyclicNoteProjectionUnavailable", "CyclicNoteProjectionUnavailable");
        if (!CyclicNoteEvaluationStateMapper.TryToLedger(projection.GameState, out var ledger))
            return new PreconditionEvaluation(PreconditionStatus.Unknown, "CyclicNoteLedgerUnavailable", "CyclicNoteLedgerUnavailable");
        var decision = CyclicNoteRewardAdmissionRules.Evaluate(_policy, _model, ledger, _periodKey);
        if (!decision.Eligible)
            return new PreconditionEvaluation(PreconditionStatus.Unsatisfied, "CyclicNoteNotEligible", decision.Reason);
        if (_model.BatchId != batchId || periodKey != _periodKey || !decision.Candidates.Any(c => c.TaskId == taskId))
            return new PreconditionEvaluation(PreconditionStatus.Unsatisfied, "CyclicNoteTargetNotCandidate", decision.Reason);
        return new PreconditionEvaluation(PreconditionStatus.Satisfied, "CyclicNoteEligible", decision.Reason);
    }
}
