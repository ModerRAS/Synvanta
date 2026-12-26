using System.Security.Cryptography;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Audit;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.Persistence;
using Synvanta.Automation.Contracts.Runtime;
using Synvanta.Automation.Contracts.State;
using ObservationRecord = Synvanta.Automation.Contracts.Observation.Observation;

namespace Synvanta.Automation.Core.Observation;

/// <summary>Transactional observation ingress: persist raw data, normalize, project, audit, and request recalibration atomically.</summary>
public sealed class ObservationPipeline : IObservationPipeline
{
    private const string PipelineActor = "observation-pipeline";

    private readonly Dictionary<SourceId, IObservationNormalizer> _normalizers;
    private readonly IStateProjector _stateProjector;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IClock _clock;
    private readonly IReadOnlyList<IObservationCommittedHandler> _handlers;

    public ObservationPipeline(
        IEnumerable<IObservationNormalizer> normalizers,
        IStateProjector stateProjector,
        IUnitOfWork unitOfWork,
        IClock clock,
        IEnumerable<IObservationCommittedHandler>? handlers = null)
    {
        ArgumentNullException.ThrowIfNull(normalizers);
        ArgumentNullException.ThrowIfNull(stateProjector);
        ArgumentNullException.ThrowIfNull(unitOfWork);
        ArgumentNullException.ThrowIfNull(clock);

        _normalizers = new Dictionary<SourceId, IObservationNormalizer>();
        foreach (var normalizer in normalizers)
        {
            if (!_normalizers.TryAdd(normalizer.Source, normalizer))
            {
                throw new ArgumentException($"Multiple observation normalizers are registered for source '{normalizer.Source.Value}'.", nameof(normalizers));
            }
        }

        _stateProjector = stateProjector;
        _unitOfWork = unitOfWork;
        _clock = clock;
        _handlers = (handlers ?? []).Where(static handler => handler is not null).ToArray();
    }

    public async ValueTask<IngestResult> IngestAsync(
        RawObservationEnvelope envelope,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        var result = await _unitOfWork.ExecuteAsync(
            (context, token) => IngestInTransactionAsync(context, envelope, null, token),
            cancellationToken);
        await NotifyCommittedAsync(result, cancellationToken);
        return result;
    }

    public async ValueTask<IngestResult> IngestInboundAsync(
        InboundObservationId inboundId,
        CancellationToken cancellationToken = default)
    {
        var outcome = await _unitOfWork.ExecuteAsync(async (context, token) =>
        {
            var consumedObservationId = await context.Inbound.GetConsumedObservationIdAsync(inboundId, token);
            if (consumedObservationId is ObservationId existingId)
            {
                var existing = await context.Observations.GetAsync(existingId, token)
                    ?? throw new InvalidOperationException($"Consumed inbound observation '{inboundId}' references missing observation '{existingId}'.");
                var currentProjection = await context.States.GetCurrentAsync(token);
                return (Result: new IngestResult(existing, currentProjection), Fresh: false);
            }

            var inbound = await context.Inbound.GetAsync(inboundId, token)
                ?? throw new InvalidOperationException($"Inbound observation '{inboundId}' does not exist.");
            var freshResult = await IngestInTransactionAsync(context, inbound.Envelope, inboundId, token);
            return (Result: freshResult, Fresh: true);
        }, cancellationToken);

        if (outcome.Fresh)
        {
            await NotifyCommittedAsync(outcome.Result, cancellationToken);
        }

        return outcome.Result;
    }

    private async ValueTask NotifyCommittedAsync(IngestResult result, CancellationToken cancellationToken)
    {
        foreach (var handler in _handlers)
        {
            await handler.OnObservationCommittedAsync(result, cancellationToken);
        }
    }

    private async ValueTask<IngestResult> IngestInTransactionAsync(
        IUnitOfWorkContext context,
        RawObservationEnvelope envelope,
        InboundObservationId? inboundId,
        CancellationToken cancellationToken)
    {
        var now = _clock.UtcNow;
        var observationId = ObservationId.New();
        NormalizerRef? normalizerRef = null;
        NormalizedObservation? normalized = null;
        NormalizationException? normalizationError = null;

        if (_normalizers.TryGetValue(envelope.Source, out var normalizer))
        {
            normalizerRef = normalizer.Normalizer;
            try
            {
                normalized = normalizer.Normalize(envelope);
            }
            catch (NormalizationException exception)
            {
                normalizationError = exception;
            }
        }
        else
        {
            normalizationError = new NormalizationException($"No observation normalizer is registered for source '{envelope.Source.Value}'.");
        }

        var current = await context.States.GetCurrentAsync(cancellationToken).ConfigureAwait(false);
        ProjectionDecision decision;
        if (normalized is null)
        {
            var normalizationConflict = new ProjectionConflict(
                ProjectionConflictCodes.NormalizationFailed,
                normalizationError?.Message ?? "Observation normalization failed.",
                null,
                true);
            decision = _stateProjector.QuarantineInvalidNormalization(current, normalizationConflict);
        }
        else
        {
            decision = _stateProjector.Decide(current, normalized, observationId);
        }

        var draft = new ObservationRecord(
            observationId,
            0,
            envelope.Source,
            envelope.RequestId,
            envelope.ActionId,
            now,
            envelope.ProtocolVersion,
            envelope.RemotePosition,
            envelope.Payload,
            normalizerRef,
            normalized?.Schema,
            normalized?.Updates ?? [],
            ObservationProcessingStatus.AppliedNoChange,
            null);

        ObservationProcessingStatus status;
        ProjectionConflict? conflict;
        switch (decision)
        {
            case ApplyProjection:
                status = ObservationProcessingStatus.Applied;
                conflict = null;
                break;
            case NoProjectionChange:
                status = ObservationProcessingStatus.AppliedNoChange;
                conflict = null;
                break;
            case QuarantineObservation quarantine:
                status = normalized is null
                    ? ObservationProcessingStatus.InvalidNormalization
                    : ObservationProcessingStatus.Quarantined;
                conflict = quarantine.Conflict;
                break;
            default:
                throw new InvalidOperationException($"Unsupported projection decision '{decision.GetType().Name}'.");
        }

        var inserted = await context.Observations.AddAsync(
            draft with { Status = status, Conflict = conflict },
            cancellationToken).ConfigureAwait(false);

        // The observation row exists before audit insertion so the audit foreign key is satisfied in the same transaction.
        await AppendAuditAsync(context, now, AuditEventTypes.ObservationReceived, inserted.Id,
            Payload("audit.observation.received",
                ("source", Text(envelope.Source.Value)),
                ("rawSha256", Text(Convert.ToHexString(SHA256.HashData(envelope.Payload.Bytes)).ToLowerInvariant())),
                ("protocolVersion", Text(envelope.ProtocolVersion))),
            cancellationToken).ConfigureAwait(false);

        var resultingProjection = current;
        switch (decision)
        {
            case ApplyProjection apply:
                await context.States.SaveProjectionAsync(current, apply.Next, cancellationToken).ConfigureAwait(false);
                resultingProjection = apply.Next;
                await AppendAuditAsync(context, now, AuditEventTypes.ObservationApplied, inserted.Id,
                    Payload("audit.observation.applied",
                        ("status", Text("Applied")),
                        ("revision", Integer(apply.Next.Revision.Value)),
                        ("previousRevision", Integer(current?.Revision.Value ?? 0)),
                        ("stateChanged", Bool(apply.ChangedState)),
                        ("positionChanged", Bool(apply.ChangedPosition)),
                        ("appliedPathCount", Integer(apply.AppliedPaths.Count)),
                        ("suppressedCount", Integer(apply.Suppressed.Count)),
                        ("remotePosition", Text(apply.Next.RemotePosition?.Token))),
                    cancellationToken).ConfigureAwait(false);
                break;

            case NoProjectionChange noChange:
                await AppendAuditAsync(context, now, AuditEventTypes.ObservationAppliedNoChange, inserted.Id,
                    Payload("audit.observation.no-change",
                        ("status", Text("AppliedNoChange")),
                        ("revision", Integer(current?.Revision.Value ?? 0)),
                        ("suppressedCount", Integer(noChange.Suppressed.Count))),
                    cancellationToken).ConfigureAwait(false);
                break;

            case QuarantineObservation quarantine:
                if (quarantine.NextProjection is not null)
                {
                    await context.States.SaveProjectionAsync(current, quarantine.NextProjection, cancellationToken).ConfigureAwait(false);
                    resultingProjection = quarantine.NextProjection;
                }

                await AppendAuditAsync(context, now, AuditEventTypes.ObservationQuarantined, inserted.Id,
                    Payload("audit.observation.quarantined",
                        ("status", Text(status.ToString())),
                        ("conflictCode", Text(quarantine.Conflict.Code)),
                        ("message", Text(quarantine.Conflict.Message)),
                        ("requiresRecalibration", Bool(quarantine.RequiresRecalibration)),
                        ("nextConsistency", Text(resultingProjection?.Consistency.ToString())),
                        ("revision", Integer(resultingProjection?.Revision.Value ?? 0))),
                    cancellationToken).ConfigureAwait(false);

                if (quarantine.RequiresRecalibration)
                {
                    var recalibrationPayload = Payload("outbox.recalibration-requested",
                        ("observationId", Text(observationId.ToString())),
                        ("conflictCode", Text(quarantine.Conflict.Code)));
                    await context.Outbox.AppendAsync(
                        new OutboxMessageDraft(OutboxEventTypes.RecalibrationRequested, recalibrationPayload, now),
                        cancellationToken).ConfigureAwait(false);
                    await AppendAuditAsync(context, now, AuditEventTypes.RecalibrationRequested, inserted.Id,
                        recalibrationPayload, cancellationToken).ConfigureAwait(false);
                }

                break;
        }

        var previousConsistency = current?.Consistency ?? ConsistencyStatus.Uninitialized;
        var nextConsistency = resultingProjection?.Consistency ?? ConsistencyStatus.Uninitialized;
        if (previousConsistency != nextConsistency)
        {
            await AppendAuditAsync(context, now, AuditEventTypes.ProjectionConsistencyChanged, inserted.Id,
                Payload("audit.projection.consistency-changed",
                    ("previous", Text(previousConsistency.ToString())),
                    ("next", Text(nextConsistency.ToString())),
                    ("revision", Integer(resultingProjection?.Revision.Value ?? 0))),
                cancellationToken).ConfigureAwait(false);
        }

        if (inboundId is not null)
        {
            await context.Inbound.MarkConsumedAsync(inboundId.Value, inserted.Id, now, cancellationToken).ConfigureAwait(false);
            var inboundPayload = Payload("audit.inbound.consumed",
                ("inboundObservationId", Text(inboundId.Value.ToString())),
                ("observationId", Text(inserted.Id.ToString())));
            await context.Audit.AppendAsync(
                new AuditEventDraft(
                    now,
                    AuditEventTypes.InboundObservationConsumed,
                    PipelineActor,
                    inboundId.Value.ToString(),
                    inserted.Id,
                    null,
                    null,
                    inboundPayload),
                cancellationToken).ConfigureAwait(false);
        }

        return new IngestResult(inserted, resultingProjection);
    }

    private static async ValueTask AppendAuditAsync(
        IUnitOfWorkContext context,
        UtcInstant occurredAt,
        string eventType,
        ObservationId observationId,
        DomainObject payload,
        CancellationToken cancellationToken)
    {
        await context.Audit.AppendAsync(
            new AuditEventDraft(
                occurredAt,
                eventType,
                PipelineActor,
                observationId.ToString(),
                observationId,
                null,
                null,
                payload),
            cancellationToken).ConfigureAwait(false);
    }

    private static DomainObject Payload(string contract, params (string Name, DomainValue Value)[] fields)
    {
        return new DomainObject(
            new DomainContractRef(contract, 1),
            new ObjectValue(fields.Select(static field => new DomainField(field.Name, field.Value)).ToArray()));
    }

    private static TextValue Text(string? value) => new(value ?? string.Empty);

    private static IntegerValue Integer(long value) => new(value);

    private static BoolValue Bool(bool value) => new(value);
}
