using System.Globalization;
using Microsoft.Data.Sqlite;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Persistence;

namespace Synvanta.Automation.Persistence.Sqlite;

internal sealed class SqliteOutboxRepository : IOutboxRepository
{
    private readonly SqliteConnection _connection;
    private readonly SqliteTransaction _transaction;

    public SqliteOutboxRepository(SqliteConnection connection, SqliteTransaction transaction)
    {
        _connection = connection;
        _transaction = transaction;
    }

    public async ValueTask<OutboxMessage> AppendAsync(OutboxMessageDraft draft, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentException.ThrowIfNullOrWhiteSpace(draft.EventType);

        using var command = CreateCommand();
        command.CommandText = """
            INSERT INTO outbox_events (event_type, payload_json, created_at)
            VALUES ($eventType, $payloadJson, $createdAt)
            RETURNING sequence;
            """;
        command.Parameters.AddWithValue("$eventType", draft.EventType);
        command.Parameters.AddWithValue("$payloadJson", PersistenceJson.Serialize(draft.Payload));
        command.Parameters.AddWithValue("$createdAt", PersistenceJson.ToDatabase(draft.CreatedAt));
        var sequence = Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture);
        return new OutboxMessage(sequence, draft.EventType, draft.Payload, draft.CreatedAt, null);
    }

    public async ValueTask<IReadOnlyList<OutboxMessage>> ReadPendingAsync(int limit = 100, CancellationToken cancellationToken = default)
    {
        if (limit is < 1 or > 1000)
        {
            throw new ArgumentOutOfRangeException(nameof(limit), "Limit must be between 1 and 1000.");
        }

        using var command = CreateCommand();
        command.CommandText = """
            SELECT sequence, event_type, payload_json, created_at, dispatched_at
            FROM outbox_events WHERE dispatched_at IS NULL ORDER BY sequence LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$limit", limit);
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var messages = new List<OutboxMessage>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            messages.Add(new OutboxMessage(
                reader.GetInt64(0),
                reader.GetString(1),
                PersistenceJson.Deserialize<DomainObject>(reader.GetString(2)),
                PersistenceJson.FromDatabase(reader.GetString(3)),
                reader.IsDBNull(4) ? null : PersistenceJson.FromDatabase(reader.GetString(4))));
        }

        return messages;
    }

    public async ValueTask MarkDispatchedAsync(long sequence, UtcInstant dispatchedAt, CancellationToken cancellationToken = default)
    {
        using var command = CreateCommand();
        command.CommandText = """
            UPDATE outbox_events SET dispatched_at = $dispatchedAt, attempts = attempts + 1
            WHERE sequence = $sequence AND dispatched_at IS NULL;
            """;
        command.Parameters.AddWithValue("$dispatchedAt", PersistenceJson.ToDatabase(dispatchedAt));
        command.Parameters.AddWithValue("$sequence", sequence);
        _ = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private SqliteCommand CreateCommand()
    {
        var command = _connection.CreateCommand();
        command.Transaction = _transaction;
        return command;
    }
}
