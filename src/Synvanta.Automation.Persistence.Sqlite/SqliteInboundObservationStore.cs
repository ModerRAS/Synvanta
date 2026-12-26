using Microsoft.Data.Sqlite;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.Persistence;

namespace Synvanta.Automation.Persistence.Sqlite;

internal sealed class SqliteInboundObservationStore : IInboundObservationStore
{
    private readonly SqliteConnection _connection;
    private readonly SqliteTransaction _transaction;

    public SqliteInboundObservationStore(SqliteConnection connection, SqliteTransaction transaction)
    {
        _connection = connection;
        _transaction = transaction;
    }

    public async ValueTask<InboundObservation?> GetAsync(InboundObservationId inboundId, CancellationToken cancellationToken = default)
    {
        using var command = CreateCommand("SELECT inbound_id, stored_at, envelope_json FROM inbound_observations WHERE inbound_id = $id;");
        command.Parameters.AddWithValue("$id", inboundId.ToString());
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return ReadInbound(reader);
    }

    public async ValueTask<IReadOnlyList<InboundObservation>> ListPendingAsync(int limit = 100, CancellationToken cancellationToken = default)
    {
        if (limit <= 0)
        {
            return [];
        }

        using var command = CreateCommand("SELECT inbound_id, stored_at, envelope_json FROM inbound_observations WHERE consumed_at IS NULL ORDER BY inbound_sequence LIMIT $limit;");
        command.Parameters.AddWithValue("$limit", Math.Min(limit, 1000));
        var result = new List<InboundObservation>();
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            result.Add(ReadInbound(reader));
        }

        return result;
    }

    public async ValueTask<ObservationId?> GetConsumedObservationIdAsync(InboundObservationId inboundId, CancellationToken cancellationToken = default)
    {
        using var command = CreateCommand("SELECT consumed_observation_id FROM inbound_observations WHERE inbound_id = $id;");
        command.Parameters.AddWithValue("$id", inboundId.ToString());
        var value = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return value is null or DBNull ? null : new ObservationId(Guid.Parse(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture)!));
    }

    public async ValueTask MarkConsumedAsync(InboundObservationId inboundId, ObservationId observationId, UtcInstant consumedAt, CancellationToken cancellationToken = default)
    {
        using var command = CreateCommand("UPDATE inbound_observations SET consumed_observation_id = $observationId, consumed_at = $consumedAt WHERE inbound_id = $id AND consumed_at IS NULL;");
        command.Parameters.AddWithValue("$id", inboundId.ToString());
        command.Parameters.AddWithValue("$observationId", observationId.ToString());
        command.Parameters.AddWithValue("$consumedAt", PersistenceJson.ToDatabase(consumedAt));
        var changed = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        if (changed != 1)
        {
            throw new PersistenceConcurrencyException($"Inbound observation '{inboundId}' is unknown or was already consumed.");
        }
    }

    private static InboundObservation ReadInbound(SqliteDataReader reader)
    {
        return new InboundObservation(
            new InboundObservationId(Guid.Parse(reader.GetString(0))),
            PersistenceJson.Deserialize<RawObservationEnvelope>(reader.GetString(2)),
            PersistenceJson.FromDatabase(reader.GetString(1)));
    }

    private SqliteCommand CreateCommand(string text)
    {
        var command = _connection.CreateCommand();
        command.Transaction = _transaction;
        command.CommandText = text;
        return command;
    }
}
