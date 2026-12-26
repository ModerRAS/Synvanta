using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using ObservationRecord = Synvanta.Automation.Contracts.Observation.Observation;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Contracts.Verification;

namespace Synvanta.Automation.Contracts.Replay;

public sealed record ReplayRequest(UtcInstant? From = null, UtcInstant? To = null);

public sealed record ReplayedProjection(ProjectionRevision Revision, long ThroughIngestSequence, string ProjectionSha256, bool Consistent);

public sealed record ReplayedDecision(DecisionId Id, DecisionGateOutcome RecordedOutcome, bool Valid, string Detail, ActionId? ActionId);

public sealed record ReplayFinding(
    string Code,
    string Severity,
    string Message,
    ObservationId? ObservationId = null,
    DecisionId? DecisionId = null,
    ActionId? ActionId = null);

public sealed record ReplayReport(
    Guid ReplayId,
    UtcInstant GeneratedAt,
    UtcInstant? From,
    UtcInstant? To,
    bool ReadOnly,
    int ObservationsReplayed,
    int DecisionsChecked,
    int DecisionsMatched,
    int ActionsChecked,
    int Mismatches,
    IReadOnlyList<ReplayedProjection> Projections,
    IReadOnlyList<ReplayedDecision> Decisions,
    IReadOnlyList<ReplayFinding> Findings);

/// <summary>Read-only snapshot of persisted operational facts. Implementations must not expose write operations.</summary>
public interface IReplayDataSource
{
    ValueTask<IReadOnlyList<ObservationRecord>> ListObservationsAsync(CancellationToken cancellationToken = default);
    ValueTask<IReadOnlyList<DecisionRecord>> ListDecisionsAsync(UtcInstant? notBefore = null, UtcInstant? notAfter = null, CancellationToken cancellationToken = default);
    ValueTask<IReadOnlyList<ActionRecord>> ListActionsAsync(CancellationToken cancellationToken = default);
    ValueTask<IReadOnlyList<ActionTransition>> ListTransitionsAsync(ActionId? actionId = null, CancellationToken cancellationToken = default);
    ValueTask<IReadOnlyList<VerificationRecord>> ListVerificationsAsync(ActionId? actionId = null, CancellationToken cancellationToken = default);
    ValueTask<IReadOnlyList<StateCheckpoint>> ListCheckpointsAsync(CancellationToken cancellationToken = default);
}

public sealed record ReplayRunResult(ReplayReport Report, string? JsonPath);