using MyGardenWorld.Rules.GardenWater;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Contracts.Verification;
using ObservationRecord = Synvanta.Automation.Contracts.Observation.Observation;

namespace MyGardenWorld.Game.FreeWater;

/// <summary>Confirms only server-authoritative balance increase or same-day recvIdx mark in a linked full snapshot.</summary>
public sealed class FreeWaterVerifier : IActionVerifier
{
    private readonly FreeWaterGamePolicy _policy; private readonly TimeZoneInfo _timeZone; private readonly IReadOnlyList<FreeWaterWindow>? _windows;
    public FreeWaterVerifier(FreeWaterGamePolicy policy, TimeZoneInfo timeZone)
    { _policy = policy ?? throw new ArgumentNullException(nameof(policy)); _timeZone = timeZone ?? throw new ArgumentNullException(nameof(timeZone)); _windows = policy.Windows?.ToArray(); }
    public PolicyRef Policy => FreeWaterGameContracts.VerifierPolicy;
    public IReadOnlyList<StatePath> DeclareAffectedPaths(ActionRecord action)
    {
        ArgumentNullException.ThrowIfNull(action);
        return action.ActionType == FreeWaterGameContracts.RecvAction
            ? [FreeWaterGameContracts.WaterPath, FreeWaterGameContracts.RTimePath, FreeWaterGameContracts.RecvIdxPath] : [];
    }
    public bool IsRelevant(ActionRecord action, ObservationRecord observation, StateProjection current)
    {
        ArgumentNullException.ThrowIfNull(action); ArgumentNullException.ThrowIfNull(observation); ArgumentNullException.ThrowIfNull(current);
        return observation.ActionId == action.Id || observation.NormalizedUpdates.Any(static update => update is FullSnapshot)
            || observation.NormalizedUpdates.Any(update => update is AbsoluteSet set && (set.Path == FreeWaterGameContracts.WaterPath
                || set.Path == FreeWaterGameContracts.RTimePath || set.Path == FreeWaterGameContracts.RecvIdxPath));
    }
    public VerificationResult Evaluate(VerificationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Action.ActionType != FreeWaterGameContracts.RecvAction
            || !FreeWaterGameValues.TryReadArguments(context.Action.Parameters, out var idx, out _)
            || !FreeWaterGameValues.TryReadExpectedEffects(context.Action.ExpectedEffects, out var beforeWater, out var expectedIdx, out _)
            || idx != expectedIdx)
            return Indeterminate("FreeWaterActionArgumentsInvalid", "Arguments or expected effect do not describe one valid free-water slot and baseline balance.");
        if (!FreeWaterGameStateMapper.TryToSnapshot(context.Baseline.GameState, out var baseline)
            || !FreeWaterGameStateMapper.TryToSnapshot(context.Current.GameState, out var current))
            return Indeterminate("FreeWaterStateUnavailable", "Baseline or current free-water state is unavailable.");
        var evidenceMs = (context.Action.DispatchTime ?? context.EvaluatedAt).Value.ToUnixTimeMilliseconds();
        var baselineAuthority = Authority(baseline.AuthoritativeWater, evidenceMs);
        var baselinePlan = FreeWaterEligibilityPlanner.PlanWithAuthority(FreeWaterGameStateMapper.ToSyncValue(baseline), _windows,
            _policy.Enabled, baselineAuthority, _policy.Threshold, evidenceMs, _timeZone);
        if (baseline.AuthoritativeWater != beforeWater || baselinePlan.PlannedRequest is not { } planned || planned.Idx != idx)
            return Indeterminate("FreeWaterBaselineContradiction", "Baseline ledger and authoritative balance do not match a ready planned slot.");
        var linked = context.Observations.Where(observation => observation.ActionId == context.Action.Id)
            .Where(static observation => observation.Status is ObservationProcessingStatus.Applied or ObservationProcessingStatus.AppliedNoChange)
            .Where(observation => ContainsReceipt(observation, baselinePlan, beforeWater, evidenceMs)).ToArray();
        if (linked.Length > 0)
        {
            var ids = linked.Select(static observation => observation.Id).ToArray();
            return new VerificationResult(VerificationVerdict.Confirmed, EffectObservation.ExpectedStateObserved,
                CausalityAssessment.ProvenByAuthoritativeLink,
                [new DecisionReason("FreeWaterReceiptConfirmed", "A correlated authoritative snapshot shows increased water or the planned recvIdx mark.")],
                context.UnexpectedlyChangedPaths, ids,
                [new VerificationProof(VerificationProofKind.AuthoritativeSuccess, "A full free-water snapshot under this action id carries server receipt evidence.", ids)]);
        }
        var observed = ReceiptFor(current, baselinePlan, beforeWater, evidenceMs).Confirmed;
        return new VerificationResult(context.DeadlineReached ? VerificationVerdict.Indeterminate : VerificationVerdict.NeedMoreEvidence,
            observed ? EffectObservation.ExpectedStateObserved : EffectObservation.NotObserved,
            observed ? CausalityAssessment.Unproven : CausalityAssessment.NotAssessed,
            [new DecisionReason(observed ? "FreeWaterReceiptUnlinked" : "FreeWaterReceiptNotObserved",
                observed ? "Receipt evidence is visible but not linked to this action." : "No server-authoritative receipt evidence is visible.")],
            context.UnexpectedlyChangedPaths, [], []);
    }
    private bool ContainsReceipt(ObservationRecord observation, FreeWaterEligibilityReport baseline, long beforeWater, long evidenceMs)
    {
        foreach (var update in observation.NormalizedUpdates)
            if (update is FullSnapshot snapshot && FreeWaterGameStateMapper.TryToSnapshot(snapshot.State, out var after)
                && ReceiptFor(after, baseline, beforeWater, evidenceMs).Confirmed) return true;
        return false;
    }
    private FreeWaterReceiptReport ReceiptFor(FreeWaterGameSnapshot after, FreeWaterEligibilityReport baseline, long beforeWater, long evidenceMs) =>
        FreeWaterReceiptVerifier.Verify(baseline, beforeWater, FreeWaterGameStateMapper.ToSyncValue(after),
            Authority(after.AuthoritativeWater, evidenceMs), evidenceMs, _timeZone);
    private static WaterAuthorityState Authority(long count, long observedAtMs) =>
        WaterAuthorityState.FromServerSnapshot(new(true, count, "$usrTot", null), observedAtMs);
    private static VerificationResult Indeterminate(string code, string message) => new(
        VerificationVerdict.Indeterminate, EffectObservation.Unknown, CausalityAssessment.NotAssessed,
        [new DecisionReason(code, message)], [], [], []);
}
