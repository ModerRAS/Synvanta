using MyGardenWorld.Rules.FlowerUpgrade;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Contracts.Verification;
using ObservationRecord = Synvanta.Automation.Contracts.Observation.Observation;

namespace MyGardenWorld.Game.FlowerUpgrade;

/// <summary>
/// Read-only verification of an already-issued internal flower-upgrade action. Confirms only a strict level increase
/// for the exact flower in a linked full snapshot. Never proves payment, reward, deduction reason, or protocol delivery.
/// </summary>
public sealed class FlowerUpgradeGuardVerifier : IActionVerifier
{
    public PolicyRef Policy => FlowerUpgradeGuardGameContracts.VerifierPolicy;

    public IReadOnlyList<StatePath> DeclareAffectedPaths(ActionRecord action)
    {
        ArgumentNullException.ThrowIfNull(action);
        return action.ActionType == FlowerUpgradeGuardGameContracts.UpgradeAction ? [FlowerUpgradeGuardGameContracts.SyncPath] : [];
    }

    public bool IsRelevant(ActionRecord action, ObservationRecord observation, StateProjection current)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentNullException.ThrowIfNull(current);
        return observation.ActionId == action.Id
            || observation.NormalizedUpdates.Any(static update => update is FullSnapshot { State.Schema: var schema } && schema == FlowerUpgradeGuardGameContracts.StateSchema)
            || observation.NormalizedUpdates.Any(static update => update is AbsoluteSet { Path: var path } && path == FlowerUpgradeGuardGameContracts.SyncPath);
    }

    public VerificationResult Evaluate(VerificationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Action.ActionType != FlowerUpgradeGuardGameContracts.UpgradeAction
            || !FlowerUpgradeGuardGameValues.TryReadArguments(context.Action.Parameters, out var flowerId)
            || !FlowerUpgradeGuardGameValues.TryReadExpectedEffects(context.Action.ExpectedEffects, out var effectFlowerId, out var beforeLevel,
                out var goldCost, out var eliteItemId, out var eliteCost)
            || flowerId != effectFlowerId || beforeLevel > int.MaxValue)
            return Indeterminate("FlowerUpgradeActionInvalid", "Action arguments or expected level evidence are malformed or disagree.");
        if (!TryReadLevel(context.Baseline.GameState, flowerId, out var baselineLevel))
            return Indeterminate("FlowerUpgradeBaselineUnavailable", "The strict baseline level for the target flower is unavailable.");
        if (baselineLevel != beforeLevel)
            return Indeterminate("FlowerUpgradeBaselineContradiction", "The baseline level does not match the recorded expected level.");
        var cost = new FlowerUpgradeCostRow(flowerId, (int)beforeLevel, goldCost, eliteItemId, eliteCost);
        var linked = context.Observations
            .Where(observation => observation.ActionId == context.Action.Id)
            .Where(static observation => observation.Status is ObservationProcessingStatus.Applied or ObservationProcessingStatus.AppliedNoChange)
            .Where(observation => ContainsConfirmedIncrease(observation, flowerId, baselineLevel, cost))
            .Select(static observation => observation.Id).ToArray();
        if (linked.Length > 0)
            return new VerificationResult(VerificationVerdict.Confirmed, EffectObservation.ExpectedStateObserved,
                CausalityAssessment.ProvenByAuthoritativeLink,
                [new DecisionReason("FlowerUpgradeLevelConfirmed", "A linked full snapshot shows a strict level increase for the requested flower; deductions are not used as success evidence.")],
                context.UnexpectedlyChangedPaths, linked,
                [new VerificationProof(VerificationProofKind.AuthoritativeSuccess, "A linked normalized full snapshot contains a higher strict level for this flower.", linked)]);
        var unlinked = context.Current.Consistency == ConsistencyStatus.Consistent
            && TryReadLevel(context.Current.GameState, flowerId, out var currentLevel)
            && Evidence(baselineLevel, currentLevel, cost).Confirmed;
        return new VerificationResult(context.DeadlineReached ? VerificationVerdict.Indeterminate : VerificationVerdict.NeedMoreEvidence,
            unlinked ? EffectObservation.ExpectedStateObserved : EffectObservation.NotObserved,
            unlinked ? CausalityAssessment.Unproven : CausalityAssessment.NotAssessed,
            [new DecisionReason(unlinked ? "FlowerUpgradeLevelUnlinked" : "FlowerUpgradeLevelNotObserved",
                unlinked ? "A higher level is visible but no linked authoritative snapshot confirms it." : "No strict linked level increase is visible.")],
            context.UnexpectedlyChangedPaths, [], []);
    }

    private static bool ContainsConfirmedIncrease(ObservationRecord observation, long flowerId, long baselineLevel, FlowerUpgradeCostRow cost)
    {
        foreach (var update in observation.NormalizedUpdates)
            if (update is FullSnapshot snapshot && TryReadLevel(snapshot.State, flowerId, out var afterLevel)
                && Evidence(baselineLevel, afterLevel, cost).Confirmed) return true;
        return false;
    }

    private static FlowerUpgradeEvidence Evidence(long beforeLevel, long afterLevel, FlowerUpgradeCostRow cost)
    {
        if (beforeLevel is <= 0 or > int.MaxValue || afterLevel is <= 0 or > int.MaxValue)
            return new(false, FlowerUpgradeEvidenceKind.Unavailable, "flower-upgrade-level-unavailable", 0, null, null, false, false);
        return FlowerUpgradeEvidenceEvaluator.Evaluate((int)beforeLevel, (int)afterLevel, null, null, null, null, cost);
    }

    private static bool TryReadLevel(GameState? state, long flowerId, out long level)
    {
        level = 0;
        if (!FlowerUpgradeGuardStateMapper.TryToProjection(state, out var projection) || projection is null
            || FlowerUpgradeGuardStateMapper.ToSyncObject(projection) is not { } sync) return false;
        var report = FlowerCultivateLevelReader.Read(sync);
        if (!report.MapKnown || report.Issues.Count != 0) return false;
        var matches = report.Flowers.Where(entry => entry.FlowerId == flowerId).ToArray();
        if (matches.Length != 1) return false;
        level = matches[0].Level;
        return true;
    }

    private static VerificationResult Indeterminate(string code, string message) => new(
        VerificationVerdict.Indeterminate, EffectObservation.Unknown, CausalityAssessment.NotAssessed,
        [new DecisionReason(code, message)], [], [], []);
}
