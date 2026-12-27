using MyGardenWorld.Rules.DailyTasks;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Contracts.Verification;
using ObservationRecord = Synvanta.Automation.Contracts.Observation.Observation;

namespace MyGardenWorld.Game.DailyTasks;

/// <summary>
/// Confirms only a same-action full snapshot in the explicit business day, with the same task target still
/// valid and a new recvMap key for that task/type. Score increases and unrelated snapshots are never enough.
/// </summary>
public sealed class DailyTaskVerifier : IActionVerifier
{
    private readonly TimeZoneInfo _timeZone;

    public DailyTaskVerifier(TimeZoneInfo timeZone)
    {
        _timeZone = timeZone ?? throw new ArgumentNullException(nameof(timeZone));
    }

    public PolicyRef Policy => DailyTaskGameContracts.VerifierPolicy;

    public IReadOnlyList<StatePath> DeclareAffectedPaths(ActionRecord action)
    {
        ArgumentNullException.ThrowIfNull(action);
        return action.ActionType == DailyTaskGameContracts.ClaimAction
            ? [DailyTaskGameContracts.TaskMapPath, DailyTaskGameContracts.RecvMapPath, DailyTaskGameContracts.ScorePath]
            : [];
    }

    public bool IsRelevant(ActionRecord action, ObservationRecord observation, StateProjection current)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentNullException.ThrowIfNull(current);
        if (observation.ActionId == action.Id || observation.NormalizedUpdates.Any(static update => update is FullSnapshot))
        {
            return true;
        }

        var affected = DeclareAffectedPaths(action);
        return observation.NormalizedUpdates.Any(update => update is AbsoluteSet set && affected.Contains(set.Path));
    }

    public VerificationResult Evaluate(VerificationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Action.ActionType != DailyTaskGameContracts.ClaimAction
            || !DailyTaskGameValues.TryReadTaskId(context.Action.Parameters, out var taskId, out _)
            || !DailyTaskGameValues.TryReadExpectedEffects(context.Action.ExpectedEffects, out var expectedTaskId, out var type, out var target, out _)
            || taskId != expectedTaskId)
        {
            return Indeterminate("DailyTaskActionArgumentsInvalid", "The action parameters or expected effect do not describe one valid task id/type/target.");
        }

        if (!DailyTaskGameStateMapper.TryToSnapshot(context.Baseline.GameState, out var baseline)
            || !DailyTaskGameStateMapper.TryToSnapshot(context.Current.GameState, out var current))
        {
            return Indeterminate("DailyTaskStateUnavailable", "The baseline or current daily task projection could not be read.");
        }

        var businessDay = DailyTaskGameContracts.BusinessDayOf(context.Action.DispatchTime ?? context.EvaluatedAt, _timeZone);
        var baselineMatches = SnapshotDay(baseline, _timeZone) == businessDay
            && !baseline.RecvMapKeys.Contains(taskId) && !baseline.RecvMapKeys.Contains(type)
            && baseline.TaskMap.TryGetValue(taskId, out var baselineEntry)
            && baselineEntry.Error is null
            && baselineEntry.TargetCount == target
            && baselineEntry.Status is null or 1
            && baseline.Progress.TryGetValue(type, out var progress)
            && progress >= target;
        if (!baselineMatches)
        {
            return Indeterminate("DailyTaskBaselineContradiction", "The baseline does not prove an unclaimed, complete task of this type and target in the action business day.");
        }

        var linked = context.Observations
            .Where(observation => observation.ActionId == context.Action.Id)
            .Where(static observation => observation.Status is ObservationProcessingStatus.Applied or ObservationProcessingStatus.AppliedNoChange)
            .Where(observation => ContainsConfirmedSnapshot(observation, taskId, type, target, businessDay))
            .ToArray();
        if (linked.Length > 0)
        {
            var ids = linked.Select(static observation => observation.Id).ToArray();
            return new VerificationResult(
                VerificationVerdict.Confirmed,
                EffectObservation.ExpectedStateObserved,
                CausalityAssessment.ProvenByAuthoritativeLink,
                [new DecisionReason("DailyTaskTransitionConfirmed", "A correlated authoritative snapshot in the same business day shows the expected task/type recvMap mark.")],
                context.UnexpectedlyChangedPaths,
                ids,
                [new VerificationProof(
                    VerificationProofKind.AuthoritativeSuccess,
                    "A full daily task snapshot returned under this action id marks the same task/type and keeps its target ledger valid.",
                    ids)]);
        }

        var observed = SnapshotDay(current, _timeZone) == businessDay
            && DailyTaskClaimPlanner.SummarizeResponse(
                null, DailyTaskGameStateMapper.ToSyncValue(current), taskId, type, target, wasReceivedBefore: false).Confirmed;
        return new VerificationResult(
            context.DeadlineReached ? VerificationVerdict.Indeterminate : VerificationVerdict.NeedMoreEvidence,
            observed ? EffectObservation.ExpectedStateObserved : EffectObservation.NotObserved,
            observed ? CausalityAssessment.Unproven : CausalityAssessment.NotAssessed,
            [new DecisionReason(
                observed ? "DailyTaskExpectedStateUnlinked" : "DailyTaskExpectedStateNotObserved",
                observed
                    ? "Expected recvMap evidence is visible, but no correlated authority proves this action caused it."
                    : "No same-business-day authoritative recvMap mark for this task/type has been observed.")],
            context.UnexpectedlyChangedPaths,
            [],
            []);
    }

    private bool ContainsConfirmedSnapshot(ObservationRecord observation, long taskId, long type, double target, DateOnly businessDay)
    {
        foreach (var update in observation.NormalizedUpdates)
        {
            if (update is FullSnapshot snapshot
                && DailyTaskGameStateMapper.TryToSnapshot(snapshot.State, out var observed)
                && SnapshotDay(observed, _timeZone) == businessDay
                && DailyTaskClaimPlanner.SummarizeResponse(
                    null, DailyTaskGameStateMapper.ToSyncValue(observed), taskId, type, target, wasReceivedBefore: false).Confirmed)
            {
                return true;
            }
        }

        return false;
    }

    private static DateOnly SnapshotDay(DailyTaskSnapshot snapshot, TimeZoneInfo timeZone) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(snapshot.RefreshUnixMs), timeZone).DateTime);

    private static VerificationResult Indeterminate(string code, string message) => new(
        VerificationVerdict.Indeterminate,
        EffectObservation.Unknown,
        CausalityAssessment.NotAssessed,
        [new DecisionReason(code, message)],
        [],
        [],
        []);
}
