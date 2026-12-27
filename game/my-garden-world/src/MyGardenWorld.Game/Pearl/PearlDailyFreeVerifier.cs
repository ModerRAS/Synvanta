using System.Globalization;
using MyGardenWorld.Rules.Pearl;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Contracts.Verification;
using ObservationRecord = Synvanta.Automation.Contracts.Observation.Observation;

namespace MyGardenWorld.Game.Pearl;

/// <summary>Confirms only same-action authoritative snapshots whose ledger date advances into the planned local day.</summary>
public sealed class PearlDailyFreeVerifier : IActionVerifier
{
    private readonly TimeZoneInfo _timeZone;
    public PearlDailyFreeVerifier(TimeZoneInfo timeZone) => _timeZone = timeZone ?? throw new ArgumentNullException(nameof(timeZone));
    public PolicyRef Policy => PearlDailyFreeGameContracts.VerifierPolicy;
    public IReadOnlyList<StatePath> DeclareAffectedPaths(ActionRecord action)
    {
        ArgumentNullException.ThrowIfNull(action);
        return action.ActionType == PearlDailyFreeGameContracts.ClaimAction ? [PearlDailyFreeGameContracts.LedgerDatePath] : [];
    }
    public bool IsRelevant(ActionRecord action, ObservationRecord observation, StateProjection current)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentNullException.ThrowIfNull(current);
        return observation.ActionId == action.Id
            || observation.NormalizedUpdates.Any(static update => update is FullSnapshot)
            || observation.NormalizedUpdates.Any(update => update is AbsoluteSet set && set.Path == PearlDailyFreeGameContracts.LedgerDatePath);
    }
    public VerificationResult Evaluate(VerificationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Action.ActionType != PearlDailyFreeGameContracts.ClaimAction
            || !PearlDailyFreeGameValues.TryReadArguments(context.Action.Parameters)
            || !PearlDailyFreeGameValues.TryReadExpectedEffects(context.Action.ExpectedEffects, out var previous, out var expectedDayText, out _)
            || !DateOnly.TryParseExact(expectedDayText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var expectedDay))
            return Indeterminate("PearlDailyFreeActionArgumentsInvalid", "Action arguments or durable expected effect are invalid.");
        if (!PearlDailyFreeGameStateMapper.TryToSnapshot(context.Baseline.GameState, out var baseline)
            || !PearlDailyFreeGameStateMapper.TryToSnapshot(context.Current.GameState, out var current))
            return Indeterminate("PearlDailyFreeStateUnavailable", "Baseline or current pearl daily-free ledger projection is unavailable.");
        if (baseline.RecvDailyDateUnixMs != previous
            || !PearlDailyFreePlanner.TryLocalDay(previous, _timeZone, out var baselineDay) || baselineDay == expectedDay)
            return Indeterminate("PearlDailyFreeBaselineContradiction", "Baseline ledger date does not match the durable expected-effect baseline in the planned timezone.");
        var linked = context.Observations
            .Where(observation => observation.ActionId == context.Action.Id)
            .Where(static observation => observation.Status is ObservationProcessingStatus.Applied or ObservationProcessingStatus.AppliedNoChange)
            .Where(observation => ContainsConfirmedSnapshot(observation, previous, expectedDayText))
            .ToArray();
        if (linked.Length > 0)
        {
            var ids = linked.Select(static observation => observation.Id).ToArray();
            return new VerificationResult(VerificationVerdict.Confirmed, EffectObservation.ExpectedStateObserved,
                CausalityAssessment.ProvenByAuthoritativeLink,
                [new DecisionReason("PearlDailyFreeTransitionConfirmed", "A correlated authoritative snapshot advances recvDailyDate into the planned local day.")],
                context.UnexpectedlyChangedPaths, ids,
                [new VerificationProof(VerificationProofKind.AuthoritativeSuccess, "A full pearl ledger snapshot returned under this action id advances the daily-free date.", ids)]);
        }
        var observed = IsConfirmedDate(current.RecvDailyDateUnixMs, previous, expectedDayText);
        return new VerificationResult(context.DeadlineReached ? VerificationVerdict.Indeterminate : VerificationVerdict.NeedMoreEvidence,
            observed ? EffectObservation.ExpectedStateObserved : EffectObservation.NotObserved,
            observed ? CausalityAssessment.Unproven : CausalityAssessment.NotAssessed,
            [new DecisionReason(observed ? "PearlDailyFreeExpectedStateUnlinked" : "PearlDailyFreeExpectedStateNotObserved",
                observed ? "Expected ledger date is visible but not linked to this action." : "No authoritative advanced ledger date was observed.")],
            context.UnexpectedlyChangedPaths, [], []);
    }
    private bool ContainsConfirmedSnapshot(ObservationRecord observation, long previous, string expectedDayText)
    {
        foreach (var update in observation.NormalizedUpdates)
        {
            if (update is FullSnapshot snapshot && PearlDailyFreeGameStateMapper.TryToSnapshot(snapshot.State, out var observed)
                && IsConfirmedDate(observed.RecvDailyDateUnixMs, previous, expectedDayText)) return true;
        }
        return false;
    }
    private bool IsConfirmedDate(long afterMs, long previous, string expectedDayText)
    {
        var baseline = new PearlDailyFreePlan(PearlDailyFreePlanner.PhaseReady, [], previous, null, expectedDayText,
            PearlDailyFreePlannedRequest.Create(), false, false);
        return PearlDailyFreeReceiptVerifier.Verify(baseline, PearlDailyFreeGameStateMapper.ToSyncValue(afterMs), _timeZone).Confirmed;
    }
    private static VerificationResult Indeterminate(string code, string message) => new(
        VerificationVerdict.Indeterminate, EffectObservation.Unknown, CausalityAssessment.NotAssessed,
        [new DecisionReason(code, message)], [], [], []);
}
