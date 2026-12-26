using Synvanta.Automation.Contracts.Audit;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.Recovery;
using Synvanta.Automation.Contracts.State;
using ObservationRecord = Synvanta.Automation.Contracts.Observation.Observation;

namespace Synvanta.Automation.Contracts.Persistence;

public interface IUnitOfWork
{
    ValueTask ExecuteAsync(
        Func<IUnitOfWorkContext, CancellationToken, ValueTask> work,
        CancellationToken cancellationToken = default);

    ValueTask<T> ExecuteAsync<T>(
        Func<IUnitOfWorkContext, CancellationToken, ValueTask<T>> work,
        CancellationToken cancellationToken = default);

    ValueTask<T> ReadAsync<T>(
        Func<IUnitOfWorkContext, CancellationToken, ValueTask<T>> work,
        CancellationToken cancellationToken = default);
}

public interface IUnitOfWorkContext
{
    IObservationStore Observations { get; }

    IStateRepository States { get; }

    IAuditRepository Audit { get; }

    IOutboxRepository Outbox { get; }

    IActionRepository Actions { get; }

    IDecisionRepository Decisions { get; }

    IInboundObservationStore Inbound { get; }

    IStateCheckpointRepository Checkpoints { get; }

    IRecoveryRepository Recovery { get; }

    IScheduleRepository Schedules { get; }
}

public interface IObservationStore
{
    ValueTask<ObservationRecord> AddAsync(ObservationRecord observation, CancellationToken cancellationToken = default);

    ValueTask<long> GetMaxIngestSequenceAsync(CancellationToken cancellationToken = default);

    ValueTask<ObservationRecord?> GetAsync(ObservationId id, CancellationToken cancellationToken = default);

    ValueTask<IReadOnlyList<ObservationRecord>> ListAsync(
        long afterSequence = 0, int limit = 1000, CancellationToken cancellationToken = default);
}

public interface IStateRepository
{
    ValueTask<StateProjection?> GetCurrentAsync(CancellationToken cancellationToken = default);

    ValueTask SaveProjectionAsync(
        StateProjection? expected,
        StateProjection nextProjection,
        CancellationToken cancellationToken = default);
}

public interface IAuditRepository
{
    ValueTask<AuditEvent> AppendAsync(AuditEventDraft draft, CancellationToken cancellationToken = default);

    ValueTask<IReadOnlyList<AuditEvent>> ReadAsync(
        long afterSequence = 0, int limit = 1000, CancellationToken cancellationToken = default);
}

public sealed record OutboxMessageDraft(string EventType, DomainObject Payload, UtcInstant CreatedAt);

public sealed record OutboxMessage(
    long Sequence,
    string EventType,
    DomainObject Payload,
    UtcInstant CreatedAt,
    UtcInstant? DispatchedAt);

public interface IOutboxRepository
{
    ValueTask<OutboxMessage> AppendAsync(OutboxMessageDraft draft, CancellationToken cancellationToken = default);

    ValueTask<IReadOnlyList<OutboxMessage>> ReadPendingAsync(int limit = 100, CancellationToken cancellationToken = default);

    ValueTask MarkDispatchedAsync(long sequence, UtcInstant dispatchedAt, CancellationToken cancellationToken = default);
}

public class PersistenceException : Exception
{
    public PersistenceException()
    {
    }

    public PersistenceException(string message) : base(message)
    {
    }

    public PersistenceException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

public sealed class PersistenceConcurrencyException : PersistenceException
{
    public PersistenceConcurrencyException()
    {
    }

    public PersistenceConcurrencyException(string message) : base(message)
    {
    }

    public PersistenceConcurrencyException(string message, Exception innerException) : base(message, innerException)
    {
    }
}