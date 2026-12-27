using MyGardenWorld.Rules.BenefitBox;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Contracts.Verification;
using ObservationRecord = Synvanta.Automation.Contracts.Observation.Observation;

namespace MyGardenWorld.Game.BenefitBox;

/// <summary>Conservative receipt model: same-action full snapshot must consume exactly one known raw draw count without reset rollback.</summary>
public sealed class BenefitBoxVerifier : IActionVerifier
{
    public PolicyRef Policy => BenefitBoxGameContracts.VerifierPolicy;
    public IReadOnlyList<StatePath> DeclareAffectedPaths(ActionRecord action)
    {
        ArgumentNullException.ThrowIfNull(action);
        return action.ActionType == BenefitBoxGameContracts.DrawAction ? [BenefitBoxGameContracts.DrawCountPath, BenefitBoxGameContracts.ResetTimePath] : [];
    }
    public bool IsRelevant(ActionRecord action, ObservationRecord observation, StateProjection current)
    {
        ArgumentNullException.ThrowIfNull(action); ArgumentNullException.ThrowIfNull(observation); ArgumentNullException.ThrowIfNull(current);
        return observation.ActionId == action.Id
            || observation.NormalizedUpdates.Any(static update => update is FullSnapshot)
            || observation.NormalizedUpdates.Any(update => update is AbsoluteSet set && (set.Path == BenefitBoxGameContracts.DrawCountPath || set.Path == BenefitBoxGameContracts.ResetTimePath));
    }
    public VerificationResult Evaluate(VerificationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Action.ActionType != BenefitBoxGameContracts.DrawAction
            || !BenefitBoxGameValues.TryReadArguments(context.Action.Parameters)
            || !BenefitBoxGameValues.TryReadExpectedEffects(context.Action.ExpectedEffects, out var previousDraw, out var previousReset, out _))
            return Indeterminate("BenefitBoxActionArgumentsInvalid", "Action arguments or durable expected effect are invalid.");
        if (!BenefitBoxGameStateMapper.TryToSnapshot(context.Baseline.GameState, out var baseline)
            || !BenefitBoxGameStateMapper.TryToSnapshot(context.Current.GameState, out var current))
            return Indeterminate("BenefitBoxStateUnavailable", "Baseline or current benefit box ledger state is unavailable.");
        if (baseline.DrawCnt != previousDraw || baseline.ResetAtUnixMs != previousReset || baseline.DrawCnt <= 0)
            return Indeterminate("BenefitBoxBaselineContradiction", "Baseline ledger does not match a positive raw draw count and reset in the expected effect.");
        var linked = context.Observations
            .Where(observation => observation.ActionId == context.Action.Id)
            .Where(static observation => observation.Status is ObservationProcessingStatus.Applied or ObservationProcessingStatus.AppliedNoChange)
            .Where(observation => ContainsConfirmedSnapshot(observation, previousDraw, previousReset)).ToArray();
        if (linked.Length > 0)
        {
            var ids = linked.Select(static observation => observation.Id).ToArray();
            return new VerificationResult(VerificationVerdict.Confirmed, EffectObservation.ExpectedStateObserved,
                CausalityAssessment.ProvenByAuthoritativeLink,
                [new DecisionReason("BenefitBoxDrawConfirmed", "A correlated full snapshot shows exactly one raw box consumed and no reset rollback.")],
                context.UnexpectedlyChangedPaths, ids,
                [new VerificationProof(VerificationProofKind.AuthoritativeSuccess, "A full benefit box ledger snapshot under this action id shows drawCnt decreased by one.", ids)]);
        }
        var observed = IsConfirmedLedger(current.DrawCnt, current.ResetAtUnixMs, previousDraw, previousReset);
        return new VerificationResult(context.DeadlineReached ? VerificationVerdict.Indeterminate : VerificationVerdict.NeedMoreEvidence,
            observed ? EffectObservation.ExpectedStateObserved : EffectObservation.NotObserved,
            observed ? CausalityAssessment.Unproven : CausalityAssessment.NotAssessed,
            [new DecisionReason(observed ? "BenefitBoxExpectedStateUnlinked" : "BenefitBoxExpectedStateNotObserved",
                observed ? "Expected box consumption is visible but not linked to this action." : "No authoritative one-box consumption was observed.")],
            context.UnexpectedlyChangedPaths, [], []);
    }
    private static bool IsConfirmedLedger(long afterDraw, long afterReset, long previousDraw, long previousReset) =>
        previousDraw > 0 && afterDraw == previousDraw - 1 && afterReset >= previousReset;
    private static bool ContainsConfirmedSnapshot(ObservationRecord observation, long previousDraw, long previousReset)
    {
        foreach (var update in observation.NormalizedUpdates)
            if (update is FullSnapshot snapshot && BenefitBoxGameStateMapper.TryToSnapshot(snapshot.State, out var observed)
                && IsConfirmedLedger(observed.DrawCnt, observed.ResetAtUnixMs, previousDraw, previousReset)) return true;
        return false;
    }
    private static VerificationResult Indeterminate(string code, string message) => new(
        VerificationVerdict.Indeterminate, EffectObservation.Unknown, CausalityAssessment.NotAssessed,
        [new DecisionReason(code, message)], [], [], []);
}
