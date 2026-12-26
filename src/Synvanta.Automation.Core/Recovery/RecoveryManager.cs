using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Adapters;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.Audit;
using Synvanta.Automation.Contracts.Persistence;
using Synvanta.Automation.Contracts.Recovery;
using Synvanta.Automation.Contracts.Scheduling;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Core.Actions;
using Synvanta.Automation.Core.State;
using Synvanta.Automation.Core.Verification;
using Synvanta.Automation.Contracts.Runtime;

namespace Synvanta.Automation.Core.Recovery;

/// <summary>Idempotent restart recovery R0-R7. Never calls IActionExecutor and never resumes a dispatch.</summary>
public sealed class RecoveryManager : IRecoveryManager
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IObservationPipeline _pipeline;
    private readonly IObservationSource _source;
    private readonly IVerificationCoordinator _coordinator;
    private readonly IScheduler _scheduler;
    private readonly IClock _clock;

    public RecoveryManager(
        IUnitOfWork unitOfWork,
        IObservationPipeline pipeline,
        IObservationSource source,
        IVerificationCoordinator coordinator,
        IScheduler scheduler,
        IClock clock)
    {
        _unitOfWork = unitOfWork ?? throw new ArgumentNullException(nameof(unitOfWork));
        _pipeline = pipeline ?? throw new ArgumentNullException(nameof(pipeline));
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
        _scheduler = scheduler ?? throw new ArgumentNullException(nameof(scheduler));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public async ValueTask<RecoveryRun?> GetLatestRunAsync(CancellationToken cancellationToken = default)
    {
        return await _unitOfWork.ReadAsync(static (context, token) => context.Recovery.GetLatestAsync(token), cancellationToken);
    }

    public async ValueTask<bool> TryRecoverAsync(CancellationToken cancellationToken = default)
    {
        var startedAt = _clock.UtcNow;
        var phases = new List<RecoveryPhaseResult>();
        var run = new RecoveryRun(RecoveryRunId.New(), startedAt, null, "Recovering", phases);
        await SaveRunAsync(run, cancellationToken);
        await AuditAsync(AuditEventTypes.RecoveryStarted, "recovery.starting", startedAt, ActionAudit.Payload("recovery.started", ("runId", ActionAudit.S(run.Id.ToString()))), cancellationToken);
        var currentPhase = "R0";
        try
        {
            // Host composition owns the exclusive lease, integrity check and migration before the supervisor invokes recovery.
            await CompletePhaseAsync(run, phases, "R0", "Completed", "preconditions accepted from host composition (exclusive lease held; database open, checked and migrated)", cancellationToken);
            currentPhase = "R1";
            var checkpointCheck = await CheckCheckpointAsync(cancellationToken);
            if (!checkpointCheck.Ok)
            {
                return await FailAsync(run, phases, "R1", checkpointCheck.Detail, cancellationToken);
            }

            await CompletePhaseAsync(run, phases, "R1", "Completed", checkpointCheck.Detail, cancellationToken);
            currentPhase = "R2";
            var now = _clock.UtcNow;
            var r2 = await _unitOfWork.ExecuteAsync(async (context, token) =>
            {
                var nonTerminal = await context.Actions.ListNonTerminalAsync(token);
                var holder = await context.Actions.GetSlotHolderAsync(token);
                ActionId? desired = nonTerminal.Count switch
                {
                    0 => null,
                    1 => nonTerminal[0].Id,
                    _ => throw new InvalidOperationException("More than one non-terminal action exists; the strict serial invariant is broken."),
                };
                var repaired = holder != desired;
                if (repaired)
                {
                    await context.Actions.RepairSlotAsync(desired, token);
                }

                var recovered = 0;
                foreach (var current in nonTerminal)
                {
                    if (current.Status == ActionStatus.Indeterminate)
                    {
                        continue;
                    }

                    ActionStatus target;
                    string reason;
                    switch (current.Status)
                    {
                        case ActionStatus.Dispatched:
                            target = ActionStatus.Indeterminate;
                            reason = "RecoveryDispatchedUnconfirmed";
                            break;
                        case ActionStatus.AwaitingObservation:
                            target = ActionStatus.Indeterminate;
                            reason = "RecoveryAwaitingObservationUnconfirmed";
                            break;
                        case ActionStatus.Verifying:
                            target = ActionStatus.Indeterminate;
                            reason = "RecoveryVerifyingUnfinished";
                            break;
                        case ActionStatus.Accepted:
                        case ActionStatus.Validating:
                        case ActionStatus.Proposed:
                            // A durable DispatchIntent is written before any executor call. Without it these states are
                            // provably unsent; cancel them instead of leaving the host permanently unable to recover.
                            target = ActionStatus.Cancelled;
                            reason = "RecoveryPreDispatchCancelled";
                            break;
                        default:
                            throw new InvalidOperationException($"Action '{current.Id}' has unexpected persisted status {current.Status}.");
                    }

                    var evidence = ActionAudit.Payload("action.recovery",
                        ("reason", ActionAudit.S(reason)),
                        ("previousStatus", ActionAudit.S(current.Status.ToString())));
                    var step = ActionStateMachine.Apply(current, target, now, reason, evidence: evidence);
                    await context.Actions.SaveAsync(
                        new ActionSaveRequest(current, step.Next, [step.Transition], null, null, [], false, step.Next.FinalStatus is not null),
                        token);
                    await ActionAudit.AppendTransitionAsync(context, step.Transition, current.DecisionId, token);
                    recovered++;
                }

                return (Total: nonTerminal.Count, Recovered: recovered, Holder: desired?.ToString() ?? "none", Repaired: repaired);
            }, cancellationToken);
            await CompletePhaseAsync(run, phases, "R2", "Completed", $"unfinished={r2.Total} reconciled={r2.Recovered} holder={r2.Holder} slot-repaired={r2.Repaired}", cancellationToken);

            currentPhase = "R3";
            var evidenceObservationIds = new List<ObservationId>();
            var consumedInbox = 0;
            while (true)
            {
                var pendingInbox = await _unitOfWork.ReadAsync(async (context, token) =>
                    (await context.Inbound.ListPendingAsync(1000, token)).Select(static item => item.Id).ToArray(), cancellationToken);
                if (pendingInbox.Length == 0)
                {
                    break;
                }

                foreach (var inboundId in pendingInbox)
                {
                    var consumed = await _pipeline.IngestInboundAsync(inboundId, cancellationToken);
                    evidenceObservationIds.Add(consumed.Observation.Id);
                    consumedInbox++;
                }

                if (pendingInbox.Length < 1000)
                {
                    break;
                }
            }

            var snapshotEnvelope = await _source.FetchSnapshotAsync(cancellationToken);
            var snapshotResult = await _pipeline.IngestAsync(snapshotEnvelope, cancellationToken);
            var isFullSnapshot = snapshotResult.Observation.NormalizedUpdates.Any(static update => update is Synvanta.Automation.Contracts.Observation.FullSnapshot);
            var consistent = snapshotResult.Projection is not null && snapshotResult.Projection.Consistency == ConsistencyStatus.Consistent;
            // A fresh full snapshot of an unchanged world is legitimately AppliedNoChange; both applied statuses are authoritative.
            var snapshotApplied = snapshotResult.Observation.Status is Synvanta.Automation.Contracts.Observation.ObservationProcessingStatus.Applied
                or Synvanta.Automation.Contracts.Observation.ObservationProcessingStatus.AppliedNoChange;
            if (!isFullSnapshot || !snapshotApplied || !consistent)
            {
                return await FailAsync(run, phases, "R3", $"snapshot was not accepted as a consistent full snapshot (status={snapshotResult.Observation.Status}, consistency={snapshotResult.Projection?.Consistency.ToString() ?? "none"})", cancellationToken);
            }

            evidenceObservationIds.Add(snapshotResult.Observation.Id);
            await CompletePhaseAsync(run, phases, "R3", "Completed", $"inbox-consumed={consumedInbox} snapshot={snapshotResult.Observation.Id} status={snapshotResult.Observation.Status} sequence={snapshotResult.Observation.IngestSequence} revision={snapshotResult.Projection!.Revision.Value} consistency=Consistent", cancellationToken);

            currentPhase = "R4";
            var nowR4 = _clock.UtcNow;
            var checkpoint = snapshotResult.Projection!;
            var latestSequence = snapshotResult.Observation.IngestSequence;
            var checkpointId = CheckpointId.New();
            var checkpointRecord = new StateCheckpoint(
                checkpointId,
                checkpoint.Revision,
                latestSequence,
                checkpoint,
                StateCheckpointHasher.Compute(checkpoint),
                nowR4,
                "recovery-r4");
            await _unitOfWork.ExecuteAsync(async (context, token) =>
            {
                await context.Checkpoints.AddAsync(checkpointRecord, token);
                await context.Audit.AppendAsync(new AuditEventDraft(
                    nowR4,
                    AuditEventTypes.CheckpointCreated,
                    "recovery-manager",
                    checkpointId.ToString(),
                    null,
                    null,
                    null,
                    ActionAudit.Payload("recovery.checkpoint",
                        ("checkpointId", ActionAudit.S(checkpointId.ToString())),
                        ("revision", ActionAudit.I(checkpoint.Revision.Value)),
                        ("throughSequence", ActionAudit.I(latestSequence)),
                        ("contentSha256", ActionAudit.S(checkpointRecord.ContentSha256)))),
                    token);
            }, cancellationToken);
            await CompletePhaseAsync(run, phases, "R4", "Completed", $"checkpoint={checkpointId} revision={checkpoint.Revision.Value} throughSequence={latestSequence} sha256={checkpointRecord.ContentSha256}", cancellationToken);

            currentPhase = "R5";
            // Close the crash window between an observation's transaction commit and its post-commit
            // verification handler: evidence already persisted by the previous process must be reconsidered
            // even when its Inbox record was already consumed before the crash.
            var persistedObservationIds = await _unitOfWork.ReadAsync(async (context, token) =>
            {
                var ids = new List<ObservationId>();
                long afterSequence = 0;
                while (true)
                {
                    var page = await context.Observations.ListAsync(afterSequence, 1000, token);
                    foreach (var observation in page)
                    {
                        ids.Add(observation.Id);
                        afterSequence = observation.IngestSequence;
                    }

                    if (page.Count < 1000)
                    {
                        break;
                    }
                }

                return ids;
            }, cancellationToken);
            evidenceObservationIds.AddRange(persistedObservationIds);
            var verified = 0;
            foreach (var observationId in evidenceObservationIds.Distinct())
            {
                var result = await _coordinator.VerifyForRecoveryAsync(observationId, cancellationToken);
                if (result is not null)
                {
                    verified++;
                }
            }

            var afterR5 = await _unitOfWork.ReadAsync(async (context, token) =>
            {
                var holder = await context.Actions.GetSlotHolderAsync(token);
                return holder is null ? (ActionStatus?)null : (await context.Actions.GetAsync(holder.Value, token))?.Status;
            }, cancellationToken);
            await CompletePhaseAsync(run, phases, "R5", "Completed", $"evidence-candidates={evidenceObservationIds.Distinct().Count()} verifications={verified} remaining={(afterR5?.ToString() ?? "none")}", cancellationToken);

            currentPhase = "R6";
            var expired = await _scheduler.RecoverAsync(_clock.UtcNow, cancellationToken);
            await CompletePhaseAsync(run, phases, "R6", "Completed", $"reconciled-occurrences-and-schedules={expired}; no-trigger-executed", cancellationToken);

            currentPhase = "R7";
            var final = await _unitOfWork.ReadAsync(async (context, token) =>
            {
                var projection = await context.States.GetCurrentAsync(token);
                var nonTerminal = await context.Actions.ListNonTerminalAsync(token);
                var holder = await context.Actions.GetSlotHolderAsync(token);
                var consistent = projection is not null && projection.Consistency == ConsistencyStatus.Consistent;
                var serialOk = nonTerminal.Count <= 1 && ((nonTerminal.Count == 0 && holder is null) || (nonTerminal.Count == 1 && holder == nonTerminal[0].Id));
                return (Ok: consistent && serialOk, Detail: $"consistent={consistent} unfinished={nonTerminal.Count} holder={(holder?.ToString() ?? "none")} serial-invariant={serialOk}");
            }, cancellationToken);
            if (!final.Ok)
            {
                return await FailAsync(run, phases, "R7", final.Detail, cancellationToken);
            }

            var completedAt = _clock.UtcNow;
            phases.Add(new RecoveryPhaseResult("R7", "Completed", final.Detail, completedAt));
            var ready = run with { CompletedAt = completedAt, Outcome = "Ready", Phases = phases.ToArray() };
            await SaveRunAsync(ready, cancellationToken);
            await AuditAsync(AuditEventTypes.RecoveryCompleted, "recovery.completed", completedAt, ActionAudit.Payload("recovery.completed", ("runId", ActionAudit.S(run.Id.ToString())), ("detail", ActionAudit.S(final.Detail))), cancellationToken);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return await FailAsync(run, phases, currentPhase, $"exception={exception.GetType().Name}: {exception.Message}", cancellationToken);
        }
    }

    private async ValueTask<(bool Ok, string Detail)> CheckCheckpointAsync(CancellationToken cancellationToken)
    {
        return await _unitOfWork.ReadAsync(async (context, token) =>
        {
            var projection = await context.States.GetCurrentAsync(token);
            var latest = await context.Checkpoints.GetLatestAsync(token);
            if (projection is null)
            {
                return (true, latest is null ? "projection=uninitialized; no-checkpoint" : $"projection=uninitialized; latest-checkpoint={latest.Id} retained-for-diagnosis");
            }

            if (latest is null)
            {
                return (true, $"projection present (revision={projection.Revision.Value}, consistency={projection.Consistency}); no-checkpoint");
            }

            // Validate the checkpoint against its own immutable projection content. The live projection may
            // legitimately be newer than the last checkpoint because checkpoints are rebuilt at each recovery.
            var computed = StateCheckpointHasher.Compute(latest.Projection);
            if (latest.ContentSha256 != computed)
            {
                return (false, $"latest checkpoint {latest.Id} content hash mismatch: stored={latest.ContentSha256} computed={computed}");
            }

            if (latest.Revision.Value > projection.Revision.Value)
            {
                return (false, $"latest checkpoint {latest.Id} revision {latest.Revision.Value} is newer than live projection {projection.Revision.Value}");
            }

            return (true, $"latest checkpoint {latest.Id} sha256 verified; checkpointRevision={latest.Revision.Value}; liveRevision={projection.Revision.Value}; liveConsistency={projection.Consistency}");
        }, cancellationToken);
    }

    private async ValueTask CompletePhaseAsync(
        RecoveryRun run,
        List<RecoveryPhaseResult> phases,
        string phase,
        string outcome,
        string detail,
        CancellationToken cancellationToken)
    {
        var now = _clock.UtcNow;
        phases.Add(new RecoveryPhaseResult(phase, outcome, detail, now));
        await SaveRunAsync(run with { Phases = phases.ToArray() }, cancellationToken);
        await AuditAsync(AuditEventTypes.RecoveryPhaseCompleted, "recovery-manager", now, ActionAudit.Payload("recovery.phase", ("runId", ActionAudit.S(run.Id.ToString())), ("phase", ActionAudit.S(phase)), ("outcome", ActionAudit.S(outcome)), ("detail", ActionAudit.S(detail))), cancellationToken);
    }

    private async ValueTask<bool> FailAsync(
        RecoveryRun run,
        List<RecoveryPhaseResult> phases,
        string phase,
        string detail,
        CancellationToken cancellationToken)
    {
        var now = _clock.UtcNow;
        phases.Add(new RecoveryPhaseResult(phase, "NotReady", detail, now));
        var next = run with { CompletedAt = now, Outcome = "NotReady", Phases = phases.ToArray() };
        await SaveRunAsync(next, cancellationToken);
        await AuditAsync(AuditEventTypes.RecoveryAttemptFailed, "recovery-manager", now, ActionAudit.Payload("recovery.not-ready", ("runId", ActionAudit.S(run.Id.ToString())), ("phase", ActionAudit.S(phase)), ("detail", ActionAudit.S(detail))), cancellationToken);
        return false;
    }

    private async ValueTask SaveRunAsync(RecoveryRun run, CancellationToken cancellationToken)
    {
        await _unitOfWork.ExecuteAsync((context, token) => context.Recovery.SaveAsync(run, token), cancellationToken);
    }

    private async ValueTask AuditAsync(string eventType, string actor, UtcInstant occurredAt, DomainObject payload, CancellationToken cancellationToken)
    {
        await _unitOfWork.ExecuteAsync(async (context, token) =>
        {
            await context.Audit.AppendAsync(new AuditEventDraft(occurredAt, eventType, actor, null, null, null, null, payload), token);
        }, cancellationToken);
    }
}
