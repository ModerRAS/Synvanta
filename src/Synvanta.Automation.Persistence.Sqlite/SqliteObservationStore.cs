using System.Globalization;
using Microsoft.Data.Sqlite;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.Persistence;
using Synvanta.Automation.Contracts.State;

namespace Synvanta.Automation.Persistence.Sqlite;

internal sealed class SqliteObservationStore : IObservationStore
{
    private const string SelectColumns = """
        ingest_sequence, observation_id, source, request_id, action_id, received_at, protocol_version,
        remote_position_json, raw_payload, raw_sha256, normalizer_id, normalizer_version,
        schema_json, normalized_json, status, conflict_json, payload_content_type
        """;

    private readonly SqliteConnection _connection;
    private readonly SqliteTransaction _transaction;

    public SqliteObservationStore(SqliteConnection connection, SqliteTransaction transaction)
    {
        _connection = connection;
        _transaction = transaction;
    }

    public async ValueTask<Observation> AddAsync(Observation observation, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(observation);
        if (observation.IngestSequence != 0)
        {
            throw new ArgumentException("A new observation must have IngestSequence 0; the sequence is assigned by storage.", nameof(observation));
        }

        using var command = CreateCommand();
        command.CommandText = """
            INSERT INTO observations (
                observation_id, source, request_id, action_id, received_at, protocol_version,
                remote_position_json, raw_payload, raw_sha256, normalizer_id, normalizer_version,
                schema_json, normalized_json, status, conflict_json, payload_content_type)
            VALUES (
                $observationId, $source, $requestId, $actionId, $receivedAt, $protocolVersion,
                $remotePositionJson, $rawPayload, $rawSha256, $normalizerId, $normalizerVersion,
                $schemaJson, $normalizedJson, $status, $conflictJson, $payloadContentType)
            RETURNING ingest_sequence;
            """;
        command.Parameters.AddWithValue("$observationId", observation.Id.ToString());
        command.Parameters.AddWithValue("$source", observation.Source.Value);
        command.Parameters.AddWithValue("$requestId", (object?)observation.RequestId ?? DBNull.Value);
        command.Parameters.AddWithValue("$actionId", observation.ActionId?.ToString() ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("$receivedAt", PersistenceJson.ToDatabase(observation.ReceivedAt));
        command.Parameters.AddWithValue("$protocolVersion", (object?)observation.ProtocolVersion ?? DBNull.Value);
        command.Parameters.AddWithValue("$remotePositionJson", observation.RemotePosition is null
            ? DBNull.Value
            : PersistenceJson.Serialize(observation.RemotePosition));
        command.Parameters.Add("$rawPayload", SqliteType.Blob).Value = observation.RawPayload.Bytes;
        command.Parameters.AddWithValue("$rawSha256", Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(observation.RawPayload.Bytes)).ToLowerInvariant());
        command.Parameters.AddWithValue("$normalizerId", observation.Normalizer?.Id ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("$normalizerVersion", observation.Normalizer?.Version ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("$schemaJson", observation.Schema is null ? DBNull.Value : PersistenceJson.Serialize(observation.Schema));
        command.Parameters.AddWithValue("$normalizedJson", PersistenceJson.Serialize(observation.NormalizedUpdates));
        command.Parameters.AddWithValue("$status", observation.Status.ToString());
        command.Parameters.AddWithValue("$conflictJson", observation.Conflict is null ? DBNull.Value : PersistenceJson.Serialize(observation.Conflict));
        command.Parameters.AddWithValue("$payloadContentType", observation.RawPayload.ContentType);

        var scalar = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        var sequence = Convert.ToInt64(scalar, CultureInfo.InvariantCulture);
        return observation with { IngestSequence = sequence };
    }

    public async ValueTask<Observation?> GetAsync(ObservationId id, CancellationToken cancellationToken = default)
    {
        using var command = CreateCommand();
        command.CommandText = $"SELECT {SelectColumns} FROM observations WHERE observation_id = $id LIMIT 1;";
        command.Parameters.AddWithValue("$id", id.ToString());
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadObservation(reader) : null;
    }

    public async ValueTask<IReadOnlyList<Observation>> ListAsync(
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
        command.CommandText = $"SELECT {SelectColumns} FROM observations WHERE ingest_sequence > $after ORDER BY ingest_sequence LIMIT $limit;";
        command.Parameters.AddWithValue("$after", afterSequence);
        command.Parameters.AddWithValue("$limit", limit);
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var results = new List<Observation>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(ReadObservation(reader));
        }

        return results;
    }

    public async ValueTask<long> GetMaxIngestSequenceAsync(CancellationToken cancellationToken = default)
    {
        using var command = CreateCommand();
        command.CommandText = "SELECT COALESCE(MAX(ingest_sequence), 0) FROM observations;";
        var scalar = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt64(scalar, CultureInfo.InvariantCulture);
    }

    private SqliteCommand CreateCommand()
    {
        var command = _connection.CreateCommand();
        command.Transaction = _transaction;
        return command;
    }

    private static Observation ReadObservation(SqliteDataReader reader)
    {
        var id = new ObservationId(Guid.Parse(reader.GetString(1)));
        var actionId = reader.IsDBNull(4) ? (ActionId?)null : new ActionId(Guid.Parse(reader.GetString(4)));
        var remotePosition = reader.IsDBNull(7) ? null : PersistenceJson.Deserialize<RemotePosition>(reader.GetString(7));
        var normalizer = reader.IsDBNull(10)
            ? null
            : new NormalizerRef(reader.GetString(10), reader.GetInt32(11));
        var schema = reader.IsDBNull(12) ? null : PersistenceJson.Deserialize<StateSchemaRef>(reader.GetString(12));
        var normalized = PersistenceJson.Deserialize<List<NormalizedUpdate>>(reader.GetString(13));
        var conflict = reader.IsDBNull(15) ? null : PersistenceJson.Deserialize<ProjectionConflict>(reader.GetString(15));

        return new Observation(
            id,
            reader.GetInt64(0),
            new SourceId(reader.GetString(2)),
            reader.IsDBNull(3) ? null : reader.GetString(3),
            actionId,
            PersistenceJson.FromDatabase(reader.GetString(5)),
            reader.IsDBNull(6) ? null : reader.GetString(6),
            remotePosition,
            new RawPayload(reader.GetString(16), (byte[])reader[8]),
            normalizer,
            schema,
            normalized,
            Enum.Parse<ObservationProcessingStatus>(reader.GetString(14), ignoreCase: false),
            conflict);
    }
}
