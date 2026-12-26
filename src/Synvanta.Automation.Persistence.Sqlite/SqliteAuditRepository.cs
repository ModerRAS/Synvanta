using System.Globalization;
using Microsoft.Data.Sqlite;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Audit;
using Synvanta.Automation.Contracts.Persistence;

namespace Synvanta.Automation.Persistence.Sqlite;

internal sealed class SqliteAuditRepository : IAuditRepository
{
    private readonly SqliteConnection _connection;
    private readonly SqliteTransaction _transaction;

    public SqliteAuditRepository(SqliteConnection connection, SqliteTransaction transaction)
    {
        _connection = connection;
        _transaction = transaction;
    }

    public async ValueTask<AuditEvent> AppendAsync(AuditEventDraft draft, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentException.ThrowIfNullOrWhiteSpace(draft.EventType);
        ArgumentException.ThrowIfNullOrWhiteSpace(draft.Actor);

        using var command = CreateCommand();
        command.CommandText = """
            INSERT INTO audit_events (
                occurred_at, event_type, actor, correlation_id, observation_id, decision_id, action_id, payload_json)
            VALUES ($occurredAt, $eventType, $actor, $correlationId, $observationId, $decisionId, $actionId, $payloadJson)
            RETURNING sequence;
            """;
        command.Parameters.AddWithValue("$occurredAt", PersistenceJson.ToDatabase(draft.OccurredAt));
        command.Parameters.AddWithValue("$eventType", draft.EventType);
        command.Parameters.AddWithValue("$actor", draft.Actor);
        command.Parameters.AddWithValue("$correlationId", (object?)draft.CorrelationId ?? DBNull.Value);
        command.Parameters.AddWithValue("$observationId", draft.ObservationId?.ToString() ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("$decisionId", draft.DecisionId?.ToString() ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("$actionId", draft.ActionId?.ToString() ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("$payloadJson", PersistenceJson.Serialize(draft.Payload));

        var sequence = Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture);
        return new AuditEvent(
            new AuditSequence(sequence),
            draft.OccurredAt,
            draft.EventType,
            draft.Actor,
            draft.CorrelationId,
            draft.ObservationId,
            draft.DecisionId,
            draft.ActionId,
            draft.Payload);
    }

    public async ValueTask<IReadOnlyList<AuditEvent>> ReadAsync(
        long afterSequence = 0,
        int limit = 1000,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(afterSequence);

        if (limit is < 1 or > 10000)
        {
            throw new ArgumentOutOfRangeException(nameof(limit), "Limit must be between 1 and 10000.");
        }

        using var command = CreateCommand();
        command.CommandText = """
            SELECT sequence, occurred_at, event_type, actor, correlation_id, observation_id, decision_id, action_id, payload_json
            FROM audit_events WHERE sequence > $after ORDER BY sequence LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$after", afterSequence);
        command.Parameters.AddWithValue("$limit", limit);
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var events = new List<AuditEvent>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            events.Add(new AuditEvent(
                new AuditSequence(reader.GetInt64(0)),
                PersistenceJson.FromDatabase(reader.GetString(1)),
                reader.GetString(2),
                reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.IsDBNull(5) ? null : new ObservationId(Guid.Parse(reader.GetString(5))),
                reader.IsDBNull(6) ? null : new DecisionId(Guid.Parse(reader.GetString(6))),
                reader.IsDBNull(7) ? null : new ActionId(Guid.Parse(reader.GetString(7))),
                PersistenceJson.Deserialize<DomainObject>(reader.GetString(8))));
        }

        return events;
    }

    private SqliteCommand CreateCommand()
    {
        var command = _connection.CreateCommand();
        command.Transaction = _transaction;
        return command;
    }
}
