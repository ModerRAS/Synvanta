using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Adapters;
using Synvanta.Automation.Core.Decisions;
using Synvanta.Automation.Contracts.Audit;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.Persistence;
using Synvanta.Automation.Contracts.Runtime;
using Synvanta.Automation.Contracts.Scheduling;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Core.Actions;

namespace Synvanta.Automation.Core.Scheduling;

/// <summary>Durable candidate scheduler. It only proposes through IStrategy and IDecisionPipeline; it never sends external writes.</summary>
public sealed class SchedulerCore : IScheduler
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IObservationSource _source;
    private readonly IObservationPipeline _pipeline;
    private readonly IStrategy _strategy;
    private readonly IDecisionPipeline _decisionPipeline;
    private readonly Dictionary<DomainContractRef, ITriggerConditionEvaluator> _evaluators;
    private readonly IClock _clock;
    private readonly IRuntimeGate? _gate;

    public SchedulerCore(
        IUnitOfWork unitOfWork,
        IObservationSource source,
        IObservationPipeline pipeline,
        IStrategy strategy,
        IDecisionPipeline decisionPipeline,
        IEnumerable<ITriggerConditionEvaluator> evaluators,
        IClock clock,
        IRuntimeGate? gate = null)
    {
        _unitOfWork = unitOfWork ?? throw new ArgumentNullException(nameof(unitOfWork));
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _pipeline = pipeline ?? throw new ArgumentNullException(nameof(pipeline));
        _strategy = strategy ?? throw new ArgumentNullException(nameof(strategy));
        _decisionPipeline = decisionPipeline ?? throw new ArgumentNullException(nameof(decisionPipeline));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _gate = gate;
        var map = new Dictionary<DomainContractRef, ITriggerConditionEvaluator>();
        foreach (var evaluator in evaluators ?? [])
        {
            if (evaluator is not null)
            {
                if (!map.TryAdd(evaluator.Contract, evaluator))
                {
                    throw new ArgumentException($"Duplicate condition evaluator for '{evaluator.Contract.Id}'.", nameof(evaluators));
                }
            }
        }

        _evaluators = map;
    }

    public async ValueTask<ScheduleDefinition> AddAsync(ScheduleDefinition definition, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(definition);
        Validate(definition);
        if (definition.Kind == ScheduleKind.ConditionWatch && definition.Condition is not null && !_evaluators.ContainsKey(definition.Condition.Contract))
        {
            throw new ArgumentException($"No condition evaluator is registered for '{definition.Condition.Contract.Id}'.", nameof(definition));
        }
        var normalized = NormalizeNew(definition);
        await _unitOfWork.ExecuteAsync(async (context, token) =>
        {
            await context.Schedules.AddAsync(normalized, token);
            await AuditAsync(context, AuditEventTypes.ScheduleDefinitionChanged, "schedule.added", _clock.UtcNow,
                ActionAudit.Payload("scheduler.definition", ("scheduleId", ActionAudit.S(normalized.Id.ToString())), ("kind", ActionAudit.S(normalized.Kind.ToString())), ("state", ActionAudit.S(normalized.State.ToString()))), token);
        }, cancellationToken);
        return normalized;
    }

    public ValueTask<ScheduleDefinition?> GetScheduleAsync(ScheduleId scheduleId, CancellationToken cancellationToken = default)
    {
        return _unitOfWork.ReadAsync((context, token) => context.Schedules.GetAsync(scheduleId, token), cancellationToken);
    }

    public ValueTask<IReadOnlyList<ScheduleDefinition>> ListSchedulesAsync(CancellationToken cancellationToken = default)
    {
        return _unitOfWork.ReadAsync((context, token) => context.Schedules.ListAsync(token), cancellationToken);
    }

    public ValueTask<IReadOnlyList<ScheduleOccurrence>> ListOccurrencesAsync(ScheduleId scheduleId, CancellationToken cancellationToken = default)
    {
        return _unitOfWork.ReadAsync((context, token) => context.Schedules.ListOccurrencesAsync(scheduleId, token), cancellationToken);
    }

    public ValueTask<bool> SetEnabledAsync(ScheduleId scheduleId, bool enabled, UtcInstant now, CancellationToken cancellationToken = default)
    {
        return _unitOfWork.ExecuteAsync(async (context, token) =>
        {
            var current = await context.Schedules.GetAsync(scheduleId, token);
            if (current is null || current.State is ScheduleState.Completed or ScheduleState.Cancelled)
            {
                return false;
            }

            ScheduleDefinition next;
            if (enabled)
            {
                if (current.State == ScheduleState.Active && current.Enabled)
                {
                    return true;
                }

                if (current.Kind == ScheduleKind.ConditionWatch)
                {
                    next = current with { Enabled = true, State = ScheduleState.Active, NextDueAt = current.Armed ? now : null, RowVersion = current.RowVersion + 1 };
                }
                else
                {
                    var nextDue = NextActivationDue(current, now);
                    var completed = nextDue is null;
                    next = current with { Enabled = !completed, State = completed ? ScheduleState.Completed : ScheduleState.Active, NextDueAt = nextDue, RowVersion = current.RowVersion + 1 };
                }
            }
            else
            {
                next = current with { Enabled = false, State = ScheduleState.Paused, NextDueAt = null, RowVersion = current.RowVersion + 1 };
            }

            await context.Schedules.SaveAsync(current, next, token);
            await AuditAsync(context, AuditEventTypes.ScheduleDefinitionChanged, enabled ? "schedule.enabled" : "schedule.paused", now,
                ActionAudit.Payload("scheduler.definition", ("scheduleId", ActionAudit.S(scheduleId.ToString())), ("enabled", ActionAudit.B(next.Enabled)), ("state", ActionAudit.S(next.State.ToString()))), token);
            return true;
        }, cancellationToken);
    }

    public ValueTask<bool> CancelAsync(ScheduleId scheduleId, UtcInstant now, CancellationToken cancellationToken = default)
    {
        return _unitOfWork.ExecuteAsync(async (context, token) =>
        {
            var current = await context.Schedules.GetAsync(scheduleId, token);
            if (current is null || current.State is ScheduleState.Completed or ScheduleState.Cancelled)
            {
                return false;
            }

            var next = current with { Enabled = false, State = ScheduleState.Cancelled, NextDueAt = null, RowVersion = current.RowVersion + 1 };
            await context.Schedules.SaveAsync(current, next, token);
            await AuditAsync(context, AuditEventTypes.ScheduleDefinitionChanged, "schedule.cancelled", now,
                ActionAudit.Payload("scheduler.definition", ("scheduleId", ActionAudit.S(scheduleId.ToString())), ("state", ActionAudit.S(next.State.ToString()))), token);
            return true;
        }, cancellationToken);
    }

    public ValueTask<bool> ResumeAsync(ScheduleId scheduleId, UtcInstant now, CancellationToken cancellationToken = default)
    {
        return SetEnabledAsync(scheduleId, true, now, cancellationToken);
    }

    public async ValueTask<int> RunAsync(UtcInstant now, CancellationToken cancellationToken = default)
    {
        if (_gate is not null && !_gate.IsReady)
        {
            return 0;
        }

        // Reevaluation may arm a schedule, but only an occurrence inserted by TryClaimAsync counts as a claim.
        _ = await ReevaluateConditionsAsync(now, cancellationToken);
        var claimedCount = 0;
        var due = await _unitOfWork.ReadAsync(async (context, token) =>
        {
            var all = await context.Schedules.ListAsync(token);
            return all.Where(schedule => schedule.State == ScheduleState.Active && schedule.Enabled && schedule.NextDueAt is not null && schedule.NextDueAt.Value.Value <= now.Value
                && !(schedule.Kind == ScheduleKind.ConditionWatch && !schedule.Armed)).Select(static schedule => schedule.Id).ToArray();
        }, cancellationToken);
        foreach (var scheduleId in due)
        {
            var claimed = await TryClaimAsync(scheduleId, now, cancellationToken);
            if (claimed is null)
            {
                continue;
            }

            claimedCount++;
            await ProcessClaimedAsync(claimed, now, cancellationToken);
        }

        return claimedCount;
    }

    private async ValueTask<ScheduleOccurrence?> TryClaimAsync(ScheduleId scheduleId, UtcInstant now, CancellationToken cancellationToken)
    {
        return await _unitOfWork.ExecuteAsync(async (context, token) =>
        {
            var current = await context.Schedules.GetAsync(scheduleId, token);
            if (current is null || current.State != ScheduleState.Active || !current.Enabled || current.NextDueAt is null || current.NextDueAt.Value.Value > now.Value)
            {
                return null;
            }

            if (current.Kind == ScheduleKind.ConditionWatch && !current.Armed)
            {
                return null;
            }

            var scheduledFor = current.NextDueAt!.Value;
            var watermark = await context.Observations.GetMaxIngestSequenceAsync(token);
            var occurrence = new ScheduleOccurrence(OccurrenceId.New(), current.Id, scheduledFor, watermark, ScheduleOccurrenceStatus.Claimed, now, null, null, null, []);
            if (!await context.Schedules.TryAddOccurrenceAsync(occurrence, token))
            {
                return null;
            }

            UtcInstant? nextDue = current.Kind switch
            {
                ScheduleKind.FixedInterval => AdvancePast(current.Interval!.Value, scheduledFor, now),
                _ => null,
            };
            var armed = current.Kind != ScheduleKind.ConditionWatch && current.Armed;
            if (current.Kind == ScheduleKind.OneShot) armed = current.Armed;
            var next = current.Kind == ScheduleKind.ConditionWatch
                ? current with { NextDueAt = nextDue, Armed = false, EvaluationWatermarkSequence = watermark, RowVersion = current.RowVersion + 1 }
                : current with { NextDueAt = nextDue, Armed = armed, RowVersion = current.RowVersion + 1 };
            await context.Schedules.SaveAsync(current, next, token);
            var payload = ActionAudit.Payload("scheduler.occurrence",
                ("occurrenceId", ActionAudit.S(occurrence.Id.ToString())),
                ("scheduleId", ActionAudit.S(current.Id.ToString())),
                ("scheduledFor", ActionAudit.S(scheduledFor.ToString())),
                ("watermark", ActionAudit.I(watermark)),
                ("kind", ActionAudit.S(current.Kind.ToString())));
            await AuditAsync(context, AuditEventTypes.ScheduleOccurrenceClaimed, "scheduler", now, payload, token);
            await context.Outbox.AppendAsync(new OutboxMessageDraft(OutboxEventTypes.DecisionRefreshRequested, payload, now), token);
            return occurrence;
        }, cancellationToken);
    }

    private async ValueTask<int> ReevaluateConditionsAsync(UtcInstant now, CancellationToken cancellationToken)
    {
        var candidates = await _unitOfWork.ReadAsync(async (context, token) =>
        {
            var all = await context.Schedules.ListAsync(token);
            return all.Where(static schedule => schedule is { Kind: ScheduleKind.ConditionWatch, State: ScheduleState.Active, Enabled: true, NextDueAt: null }
                && schedule.Condition is not null).Select(static schedule => schedule.Id).ToArray();
        }, cancellationToken);
        var changedCount = 0;
        foreach (var scheduleId in candidates)
        {
            var changed = await _unitOfWork.ExecuteAsync(async (context, token) =>
            {
                var current = await context.Schedules.GetAsync(scheduleId, token);
                if (current is null || current.Kind != ScheduleKind.ConditionWatch || current.State != ScheduleState.Active || !current.Enabled || current.NextDueAt is not null || current.Condition is null)
                {
                    return false;
                }

                var projection = await context.States.GetCurrentAsync(token);
                if (projection is not { Consistency: ConsistencyStatus.Consistent, GameState: not null })
                {
                    return false;
                }

                var maxSequence = await context.Observations.GetMaxIngestSequenceAsync(token);
                if (maxSequence <= current.EvaluationWatermarkSequence)
                {
                    return false;
                }

                if (!_evaluators.TryGetValue(current.Condition.Contract, out var evaluator))
                {
                    return false;
                }

                var truth = evaluator.Evaluate(current.Condition.Arguments, projection);
                ScheduleDefinition next;
                string reason;
                if (!current.Armed)
                {
                    // A triggered watch stays disarmed while the condition remains true; it rearms only after a fresh
                    // committed observation proves the condition false. If the same observation is already false again
                    // or true, the watch waits for a newer observation rather than polling in a tight loop.
                    next = current with
                    {
                        Armed = truth == ConditionTruth.False,
                        NextDueAt = null,
                        EvaluationWatermarkSequence = maxSequence,
                        RowVersion = current.RowVersion + 1,
                    };
                    reason = truth == ConditionTruth.False ? "schedule.condition-rearmed" : "schedule.condition-disarmed-observed";
                }
                else
                {
                    // Armed and waiting for the condition to become true on a fresh observation.
                    next = truth == ConditionTruth.True
                        ? current with { NextDueAt = now, EvaluationWatermarkSequence = maxSequence, RowVersion = current.RowVersion + 1 }
                        : current with { EvaluationWatermarkSequence = maxSequence, RowVersion = current.RowVersion + 1 };
                    reason = truth == ConditionTruth.True ? "schedule.condition-due" : "schedule.condition-waiting";
                }

                await context.Schedules.SaveAsync(current, next, token);
                await AuditAsync(context, AuditEventTypes.ScheduleDefinitionChanged, reason, now,
                    ActionAudit.Payload("scheduler.definition", ("scheduleId", ActionAudit.S(scheduleId.ToString())), ("armed", ActionAudit.B(next.Armed)), ("observationSequence", ActionAudit.I(maxSequence))), token);
                return true;
            }, cancellationToken);
            if (changed) changedCount++;
        }

        return changedCount;
    }

    private async ValueTask ProcessClaimedAsync(ScheduleOccurrence occurrence, UtcInstant now, CancellationToken cancellationToken)
    {
        TriggerOutcome outcome;
        try
        {
            outcome = await TriggerAsync(occurrence, now, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            outcome = TriggerOutcome.Skipped("TriggerException:" + exception.GetType().Name, null, null, null, false);
        }

        var resolved = await _unitOfWork.ExecuteAsync(async (context, token) =>
        {
            var currentOccurrence = await context.Schedules.GetOccurrenceAsync(occurrence.ScheduleId, occurrence.ScheduledFor, token);
            if (currentOccurrence is null || currentOccurrence.Id != occurrence.Id || currentOccurrence.Status != ScheduleOccurrenceStatus.Claimed)
            {
                return (Resolved: false, Status: occurrence.Status);
            }

            var schedule = await context.Schedules.GetAsync(occurrence.ScheduleId, token);
            var status = outcome.Completed ? ScheduleOccurrenceStatus.Completed : ScheduleOccurrenceStatus.Skipped;
            var updatedOccurrence = currentOccurrence with
            {
                Status = status,
                ResolvedAt = now,
                ReasonCode = outcome.ReasonCode,
                RefreshObservationId = outcome.RefreshObservationId,
                DecisionIds = outcome.DecisionIds,
            };
            await context.Schedules.SaveOccurrenceAsync(currentOccurrence, updatedOccurrence, token);
            if (schedule is not null && schedule.State == ScheduleState.Active)
            {
                var next = schedule;
                if (schedule.Kind == ScheduleKind.OneShot)
                {
                    if (!outcome.Completed && outcome.RearmCondition)
                    {
                        // A retryable infrastructure/refresh skip never reached strategy evaluation. Keep the
                        // one-shot intent alive under a fresh occurrence: the skipped occurrence remains as audit
                        // evidence, and the retry is scheduled strictly after now when now equals the original slot
                        // so the UNIQUE(schedule_id, scheduled_for) guard cannot swallow every retry at the same instant.
                        var retryDue = now.Value > occurrence.ScheduledFor.Value ? now : new UtcInstant(now.Value.AddTicks(10));
                        next = schedule with { State = ScheduleState.Active, Enabled = true, NextDueAt = retryDue, RowVersion = schedule.RowVersion + 1 };
                    }
                    else
                    {
                        next = schedule with { State = ScheduleState.Completed, Enabled = false, NextDueAt = null, RowVersion = schedule.RowVersion + 1 };
                    }
                }
                else if (schedule.Kind == ScheduleKind.ConditionWatch)
                {
                    if (outcome.ObservedSequence is null)
                    {
                        // Infrastructure failure before any fresh observation: keep the watch armed for a bounded retry
                        // at the next scheduler cycle; no condition was evaluated and no state was re-used as fresh.
                        next = schedule with { Armed = true, NextDueAt = now, RowVersion = schedule.RowVersion + 1 };
                    }
                    else
                    {
                        // The trigger consumed a fresh observation. Stay disarmed until a later committed observation
                        // proves the condition false (or, if false/unknown now, remain armed waiting for true).
                        var observed = outcome.ObservedSequence.Value;
                        next = schedule with
                        {
                            Armed = !outcome.Completed && outcome.ReasonCode is "ConditionFalse" or "ConditionUnknown",
                            NextDueAt = null,
                            EvaluationWatermarkSequence = observed,
                            RowVersion = schedule.RowVersion + 1,
                        };
                    }
                }

                if (!ReferenceEquals(next, schedule))
                {
                    await context.Schedules.SaveAsync(schedule, next, token);
                }
            }

            var payload = ActionAudit.Payload("scheduler.occurrence.resolved",
                ("occurrenceId", ActionAudit.S(currentOccurrence.Id.ToString())),
                ("scheduleId", ActionAudit.S(currentOccurrence.ScheduleId.ToString())),
                ("status", ActionAudit.S(status.ToString())),
                ("reasonCode", ActionAudit.S(outcome.ReasonCode)),
                ("decisionCount", ActionAudit.I(outcome.DecisionIds.Count)));
            await AuditAsync(context, outcome.Completed ? AuditEventTypes.ScheduleOccurrenceCompleted : AuditEventTypes.ScheduleOccurrenceSkipped, "scheduler", now, payload, token);
            return (Resolved: true, Status: status);
        }, cancellationToken);
        _ = resolved;
    }

    private async ValueTask<TriggerOutcome> TriggerAsync(ScheduleOccurrence occurrence, UtcInstant now, CancellationToken cancellationToken)
    {
        if (_gate is not null && !_gate.IsReady)
        {
            return TriggerOutcome.Skipped("RuntimeNotReady", null, null, null, true);
        }

        var schedule = await _unitOfWork.ReadAsync((context, token) => context.Schedules.GetAsync(occurrence.ScheduleId, token), cancellationToken);
        if (schedule is null || schedule.State != ScheduleState.Active || !schedule.Enabled)
        {
            return TriggerOutcome.Skipped("ScheduleInactive", null, null, null, true);
        }

        RawObservationEnvelope snapshotEnvelope;
        try
        {
            snapshotEnvelope = await _source.FetchSnapshotAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return TriggerOutcome.Skipped("RefreshUnavailable:" + exception.GetType().Name, null, null, null, true);
        }

        IngestResult ingest;
        try
        {
            ingest = await _pipeline.IngestAsync(snapshotEnvelope, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return TriggerOutcome.Skipped("RefreshRejected:" + exception.GetType().Name, null, null, null, true);
        }

        if (ingest.Observation.IngestSequence <= occurrence.WatermarkIngestSequence)
        {
            return TriggerOutcome.Skipped("NoNewObservation", ingest.Observation.Id, ingest.Observation.IngestSequence, null, true);
        }

        if (!ingest.Observation.NormalizedUpdates.Any(static update => update is FullSnapshot))
        {
            return TriggerOutcome.Skipped("RefreshNotFullSnapshot", ingest.Observation.Id, ingest.Observation.IngestSequence, null, true);
        }

        if (ingest.Observation.Status is not (ObservationProcessingStatus.Applied or ObservationProcessingStatus.AppliedNoChange))
        {
            return TriggerOutcome.Skipped("RefreshNotApplied", ingest.Observation.Id, ingest.Observation.IngestSequence, null, true);
        }

        var projection = ingest.Projection;
        if (projection is null || projection.Consistency != ConsistencyStatus.Consistent || projection.GameState is null)
        {
            return TriggerOutcome.Skipped("ProjectionNotConsistent", ingest.Observation.Id, ingest.Observation.IngestSequence, null, true);
        }

        if (_gate is not null && !_gate.IsReady)
        {
            return TriggerOutcome.Skipped("RuntimeNotReady", ingest.Observation.Id, ingest.Observation.IngestSequence, null, true);
        }

        if (schedule.Kind == ScheduleKind.ConditionWatch)
        {
            if (schedule.Condition is null || !_evaluators.TryGetValue(schedule.Condition.Contract, out var evaluator))
            {
                return TriggerOutcome.Skipped("ConditionEvaluatorMissing", ingest.Observation.Id, ingest.Observation.IngestSequence, null, true);
            }

            var truth = evaluator.Evaluate(schedule.Condition.Arguments, projection);
            if (truth == ConditionTruth.False)
            {
                return TriggerOutcome.Skipped("ConditionFalse", ingest.Observation.Id, ingest.Observation.IngestSequence, null, false);
            }

            if (truth != ConditionTruth.True)
            {
                return TriggerOutcome.Skipped("ConditionUnknown", ingest.Observation.Id, ingest.Observation.IngestSequence, null, true);
            }
        }

        IReadOnlyList<ActionProposal> proposals;
        try
        {
            var context = new StrategyContext(projection, now, occurrence.Id.GetHashCode() & 0x7fffffff)
            {
                Trigger = new TriggerInfo(occurrence.Id, occurrence.ScheduleId, occurrence.ScheduledFor, ingest.Observation.Id),
            };
            proposals = await _strategy.ProposeAsync(context, cancellationToken) ?? [];
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return TriggerOutcome.Skipped("StrategyFailed:" + exception.GetType().Name, ingest.Observation.Id, ingest.Observation.IngestSequence, null, true);
        }

        var decisionIds = new List<DecisionId>(proposals.Count);
        foreach (var proposal in proposals)
        {
            if (proposal is null) continue;
            try
            {
                var decision = await _decisionPipeline.SubmitAsync(proposal, _strategy.Policy, occurrence.Id.GetHashCode() & 0x7fffffff, cancellationToken);
                decisionIds.Add(decision.Id);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                var failure = ActionAudit.S("DecisionSubmitFailed:" + exception.GetType().Name);
                _ = failure;
                return TriggerOutcome.Skipped("DecisionFailed:" + exception.GetType().Name, ingest.Observation.Id, ingest.Observation.IngestSequence, decisionIds, true);
            }
        }

        return TriggerOutcome.Success(ingest.Observation.Id, ingest.Observation.IngestSequence, decisionIds);
    }

    public async ValueTask<int> RecoverAsync(UtcInstant now, CancellationToken cancellationToken = default)
    {
        return await _unitOfWork.ExecuteAsync(async (context, token) =>
        {
            var changed = 0;
            var unresolved = await context.Schedules.ListUnresolvedOccurrencesAsync(token);
            foreach (var occurrence in unresolved)
            {
                var expired = occurrence with { Status = ScheduleOccurrenceStatus.Expired, ResolvedAt = now, ReasonCode = "RecoveryExpiredAfterClaim" };
                await context.Schedules.SaveOccurrenceAsync(occurrence, expired, token);
                changed++;
                await AuditAsync(context, AuditEventTypes.ScheduleOccurrenceExpired, "recovery", now,
                    ActionAudit.Payload("scheduler.occurrence.expired", ("occurrenceId", ActionAudit.S(occurrence.Id.ToString())), ("scheduleId", ActionAudit.S(occurrence.ScheduleId.ToString())), ("scheduledFor", ActionAudit.S(occurrence.ScheduledFor.ToString()))), token);
                var owner = await context.Schedules.GetAsync(occurrence.ScheduleId, token);
                if (owner is not null && owner.State == ScheduleState.Active)
                {
                    if (owner.Kind == ScheduleKind.OneShot)
                    {
                        var completed = owner with { State = ScheduleState.Completed, Enabled = false, NextDueAt = null, RowVersion = owner.RowVersion + 1 };
                        await context.Schedules.SaveAsync(owner, completed, token);
                    }
                    else if (owner.Kind == ScheduleKind.FixedInterval && owner.Interval is not null)
                    {
                        var basis = owner.NextDueAt ?? occurrence.ScheduledFor;
                        var nextDue = AdvancePast(owner.Interval.Value, basis, now);
                        var advanced = owner with { NextDueAt = nextDue, RowVersion = owner.RowVersion + 1 };
                        await context.Schedules.SaveAsync(owner, advanced, token);
                    }
                    else if (owner.Kind == ScheduleKind.ConditionWatch)
                    {
                        var nextDue = owner.Armed ? now : (UtcInstant?)null;
                        var adjusted = owner with { NextDueAt = nextDue, RowVersion = owner.RowVersion + 1 };
                        await context.Schedules.SaveAsync(owner, adjusted, token);
                    }
                }
            }

            var schedules = await context.Schedules.ListAsync(token);
            foreach (var schedule in schedules)
            {
                if (schedule.State != ScheduleState.Active || !schedule.Enabled)
                {
                    continue;
                }

                if (schedule.Kind == ScheduleKind.FixedInterval && schedule.Interval is not null && (schedule.NextDueAt is null || schedule.NextDueAt.Value.Value <= now.Value))
                {
                    var basis = schedule.NextDueAt ?? schedule.RunAt ?? schedule.CreatedAt;
                    var nextDue = AdvancePast(schedule.Interval.Value, basis, now);
                    if (schedule.NextDueAt is null || nextDue.Value != schedule.NextDueAt.Value.Value)
                    {
                        var advanced = schedule with { NextDueAt = nextDue, RowVersion = schedule.RowVersion + 1 };
                        await context.Schedules.SaveAsync(schedule, advanced, token);
                        changed++;
                    }
                }
                else if (schedule.Kind == ScheduleKind.OneShot && schedule.NextDueAt is not null && schedule.NextDueAt.Value.Value <= now.Value)
                {
                    var missed = schedule with { State = ScheduleState.Completed, Enabled = false, NextDueAt = null, RowVersion = schedule.RowVersion + 1 };
                    await context.Schedules.SaveAsync(schedule, missed, token);
                    changed++;
                    await AuditAsync(context, AuditEventTypes.ScheduleDefinitionChanged, "recovery", now,
                        ActionAudit.Payload("scheduler.definition", ("scheduleId", ActionAudit.S(schedule.Id.ToString())), ("state", ActionAudit.S(ScheduleState.Completed.ToString())), ("reason", ActionAudit.S("MissedOneShotNotReplayed"))), token);
                }
            }

            return changed;
        }, cancellationToken);
    }

    private static UtcInstant? NextActivationDue(ScheduleDefinition schedule, UtcInstant now)
    {
        return schedule.Kind switch
        {
            ScheduleKind.OneShot => schedule.RunAt is not null && schedule.RunAt.Value.Value > now.Value ? schedule.RunAt : null,
            ScheduleKind.FixedInterval when schedule.Interval is not null && schedule.Interval.Value > TimeSpan.Zero => AdvancePast(schedule.Interval.Value, schedule.RunAt ?? schedule.CreatedAt, now),
            ScheduleKind.ConditionWatch when schedule.Armed => now,
            _ => null,
        };
    }

    private static UtcInstant AdvancePast(TimeSpan interval, UtcInstant from, UtcInstant now)
    {
        if (interval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(interval), "Interval must be positive.");
        }

        var delta = now.Value.UtcTicks - from.Value.UtcTicks;
        if (delta < 0)
        {
            return from;
        }

        var steps = checked((delta / interval.Ticks) + 1);
        var ticks = checked(from.Value.UtcTicks + checked(steps * interval.Ticks));
        return new UtcInstant(new DateTimeOffset(ticks, TimeSpan.Zero));
    }

    private static void Validate(ScheduleDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (definition.Id.Value == Guid.Empty) throw new ArgumentException("Schedule id is required.", nameof(definition));
        if (string.IsNullOrWhiteSpace(definition.Name) || definition.Name.Length > 128) throw new ArgumentException("Schedule name is required and at most 128 characters.", nameof(definition));
        if (definition.Enabled && definition.State != ScheduleState.Active) throw new ArgumentException("Only Active schedules can be enabled at creation.", nameof(definition));
        switch (definition.Kind)
        {
            case ScheduleKind.OneShot:
                if (definition.RunAt is null || definition.Interval is not null || definition.Condition is not null || !definition.Armed) throw new ArgumentException("OneShot requires RunAt, Armed=true, and no Interval/Condition.", nameof(definition));
                break;
            case ScheduleKind.FixedInterval:
                if (definition.RunAt is null || definition.Interval is null || definition.Interval <= TimeSpan.Zero || definition.Condition is not null) throw new ArgumentException("FixedInterval requires RunAt, positive Interval, and no Condition.", nameof(definition));
                break;
            case ScheduleKind.ConditionWatch:
                if (definition.Condition is null || definition.Interval is not null) throw new ArgumentException("ConditionWatch requires Condition and no Interval.", nameof(definition));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(definition), "Unknown schedule kind.");
        }
    }

    private static ScheduleDefinition NormalizeNew(ScheduleDefinition definition)
    {
        var nextDue = definition.Kind switch
        {
            ScheduleKind.OneShot => definition.NextDueAt ?? definition.RunAt,
            ScheduleKind.FixedInterval => definition.NextDueAt ?? definition.RunAt,
            ScheduleKind.ConditionWatch => definition.Armed ? definition.NextDueAt ?? definition.CreatedAt : null,
            _ => definition.NextDueAt,
        };
        return definition with { Enabled = definition.Enabled, State = definition.Enabled ? ScheduleState.Active : ScheduleState.Paused, NextDueAt = definition.Enabled ? nextDue : null, RowVersion = 1, EvaluationWatermarkSequence = 0 };
    }

    private static ValueTask AuditAsync(IUnitOfWorkContext context, string eventType, string reason, UtcInstant at, DomainObject payload, CancellationToken token)
    {
        return new ValueTask(context.Audit.AppendAsync(new AuditEventDraft(at, eventType, "scheduler", reason, null, null, null, payload), token).AsTask());
    }

    private sealed record TriggerOutcome(bool Completed, string ReasonCode, ObservationId? RefreshObservationId, long? ObservedSequence, IReadOnlyList<DecisionId> DecisionIds, bool ConditionFalse, bool RearmCondition)
    {
        public static TriggerOutcome Success(ObservationId observationId, long sequence, IReadOnlyList<DecisionId> decisionIds) => new(true, "TriggerEvaluated", observationId, sequence, decisionIds, false, false);
        public static TriggerOutcome Skipped(string reason, ObservationId? observationId, long? sequence, IReadOnlyList<DecisionId>? decisionIds, bool rearmOrRetry) => new(false, reason, observationId, sequence, decisionIds ?? [], reason == "ConditionFalse", rearmOrRetry);
    }
}
