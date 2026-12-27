using MyGardenWorld.Rules.SignIn;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Contracts.Verification;
using ObservationRecord = Synvanta.Automation.Contracts.Observation.Observation;

namespace MyGardenWorld.Game.SignIn;

/// <summary>
/// Verifies only the narrow sign slice. Confirmation requires an observation whose envelope is correlated
/// to this action and whose authoritative full snapshot proves the exact expected state transition.
/// Uncorrelated snapshots showing the expected value are never treated as proof.
/// </summary>
public sealed class SignVerifier : IActionVerifier
{
    private readonly SignConfig _config;
    private readonly ISignBusinessCalendar _calendar;

    public SignVerifier(SignConfig config, ISignBusinessCalendar calendar)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _calendar = calendar ?? throw new ArgumentNullException(nameof(calendar));
    }

    public PolicyRef Policy => SignGameContracts.VerifierPolicy;

    public IReadOnlyList<StatePath> DeclareAffectedPaths(ActionRecord action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (action.ActionType == SignGameContracts.DailySignAction)
        {
            return [SignGameContracts.DoneCountPath, SignGameContracts.PatchesCountPath, SignGameContracts.LastSignUnixMsPath];
        }

        if (action.ActionType == SignGameContracts.GradeRewardAction)
        {
            return [SignGameContracts.GradeRecordPath];
        }

        return [];
    }

    public bool IsRelevant(ActionRecord action, ObservationRecord observation, StateProjection current)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentNullException.ThrowIfNull(current);
        if (observation.ActionId == action.Id)
        {
            return true;
        }

        if (observation.NormalizedUpdates.Any(static update => update is FullSnapshot))
        {
            return true;
        }

        var affected = DeclareAffectedPaths(action);
        foreach (var update in observation.NormalizedUpdates)
        {
            if (update is AbsoluteSet absolute && affected.Contains(absolute.Path))
            {
                return true;
            }
        }

        return false;
    }

    public VerificationResult Evaluate(VerificationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!SignGameValues.TryReadCommand(context.Action.ActionType, context.Action.Parameters, out var command, out var argumentReason)
            || command is null)
        {
            return Indeterminate("SignActionArgumentsInvalid", argumentReason ?? "The action parameters are not a known sign command.");
        }

        if (!SignGameStateMapper.TryToLedger(context.Baseline.GameState, out var baseline)
            || !SignGameStateMapper.TryToLedger(context.Current.GameState, out var current))
        {
            return Indeterminate("SignStateUnavailable", "The baseline or current sign projection could not be read.");
        }

        var referenceTime = context.Action.DispatchTime ?? context.EvaluatedAt;
        var businessDay = _calendar.BusinessDayOf(referenceTime);
        var expected = JudgeExpectedTransition(command, baseline, current, businessDay);
        if (expected is null)
        {
            return Indeterminate("SignBaselineContradiction", "The baseline and current state do not describe a valid transition for this sign action.");
        }

        var linked = context.Observations
            .Where(observation => observation.ActionId == context.Action.Id)
            .ToArray();
        var proven = linked
            .Where(static observation => observation.Status is ObservationProcessingStatus.Applied or ObservationProcessingStatus.AppliedNoChange)
            .Where(observation => ContainsExpectedSnapshot(observation, command, baseline, businessDay!.Value))
            .ToArray();
        if (proven.Length > 0)
        {
            var ids = proven.Select(static observation => observation.Id).ToArray();
            return new VerificationResult(
                VerificationVerdict.Confirmed,
                EffectObservation.ExpectedStateObserved,
                CausalityAssessment.ProvenByAuthoritativeLink,
                [new DecisionReason("SignTransitionConfirmed", "Correlated authoritative observation proves the expected sign-state transition.")],
                [],
                ids,
                [new VerificationProof(
                    VerificationProofKind.AuthoritativeSuccess,
                    "A full sign snapshot returned under this action id contains the expected post-state transition.",
                    ids)]);
        }

        var verdict = context.DeadlineReached ? VerificationVerdict.Indeterminate : VerificationVerdict.NeedMoreEvidence;
        var observedEffects = expected.Value ? EffectObservation.ExpectedStateObserved : EffectObservation.NotObserved;
        var causality = expected.Value ? CausalityAssessment.Unproven : CausalityAssessment.NotAssessed;
        var code = expected.Value ? "SignExpectedStateUnlinked" : "SignExpectedStateNotObserved";
        var message = expected.Value
            ? "The expected post-state is visible, but no observation correlated to this action contains it."
            : "The expected sign-state transition has not been observed.";
        return new VerificationResult(
            verdict,
            observedEffects,
            causality,
            [new DecisionReason(code, message)],
            context.UnexpectedlyChangedPaths,
            [],
            []);
    }

    private bool? JudgeExpectedTransition(SignCommand command, SignLedgerSnapshot baseline, SignLedgerSnapshot current, DateOnly? businessDay)
    {
        if (businessDay is null)
        {
            return null;
        }

        if (command.Kind == SignActionKind.DailySign)
        {
            var wasSigned = IsSignedOn(baseline, businessDay.Value);
            var isSigned = IsSignedOn(current, businessDay.Value);
            if (wasSigned)
            {
                return null;
            }

            return isSigned;
        }

        if (command.GradeIndex is not { } index || index >= _config.GradeDays.Count)
        {
            return null;
        }

        if (baseline.ClaimedGradeIndexes is null || current.ClaimedGradeIndexes is null)
        {
            return null;
        }

        if (baseline.ClaimedGradeIndexes.Contains(index) || current.TotalSignDays < _config.GradeDays[index])
        {
            return null;
        }

        return current.ClaimedGradeIndexes.Contains(index);
    }

    private bool ContainsExpectedSnapshot(ObservationRecord observation, SignCommand command, SignLedgerSnapshot baseline, DateOnly businessDay)
    {
        foreach (var update in observation.NormalizedUpdates)
        {
            if (update is FullSnapshot snapshot)
            {
                if (!SignGameStateMapper.TryToLedger(snapshot.State, out var observed))
                {
                    continue;
                }

                var transition = JudgeExpectedTransition(command, baseline, observed, businessDay);
                if (transition == true)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private bool IsSignedOn(SignLedgerSnapshot ledger, DateOnly businessDay) =>
        ledger.LastSign is SignLastSignTime.SignedAt signedAt
        && _calendar.BusinessDayOfUnixMilliseconds(signedAt.UnixMilliseconds) == businessDay;

    private static VerificationResult Indeterminate(string code, string message) => new(
        VerificationVerdict.Indeterminate,
        EffectObservation.Unknown,
        CausalityAssessment.NotAssessed,
        [new DecisionReason(code, message)],
        [],
        [],
        []);
}
