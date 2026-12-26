using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.Persistence;
using Synvanta.Automation.Contracts.State;

namespace Synvanta.Automation.Persistence.Sqlite;

internal sealed class SqliteStateRepository : IStateRepository
{
    private readonly SqliteConnection _connection;
    private readonly SqliteTransaction _transaction;

    public SqliteStateRepository(SqliteConnection connection, SqliteTransaction transaction)
    {
        _connection = connection;
        _transaction = transaction;
    }

    public async ValueTask<StateProjection?> GetCurrentAsync(CancellationToken cancellationToken = default)
    {
        using var command = CreateCommand();
        command.CommandText = """
            SELECT revision, remote_position_json, last_snapshot_id, last_observation_id, consistency,
                   game_state_json, derived_state_json, projection_sha256, updated_at
            FROM state_projections WHERE scope_id = $scope LIMIT 1;
            """;
        command.Parameters.AddWithValue("$scope", SqliteDatabase.NormalizedScopeId);
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        var revision = reader.GetInt64(0);
        var remoteJson = reader.IsDBNull(1) ? null : reader.GetString(1);
        var lastSnapshotId = reader.IsDBNull(2) ? null : reader.GetString(2);
        var lastObservationId = reader.IsDBNull(3) ? null : reader.GetString(3);
        var consistency = reader.GetString(4);
        var gameJson = reader.IsDBNull(5) ? null : reader.GetString(5);
        var derivedJson = reader.IsDBNull(6) ? null : reader.GetString(6);
        var storedHash = reader.GetString(7);
        var computedHash = ComputeProjectionHash(revision, remoteJson, lastSnapshotId, lastObservationId, consistency, gameJson, derivedJson);
        if (!string.Equals(storedHash, computedHash, StringComparison.Ordinal))
        {
            throw new PersistenceException($"Stored state projection at revision {revision} failed its integrity hash check.");
        }

        var remotePosition = remoteJson is null ? null : PersistenceJson.Deserialize<RemotePosition>(remoteJson);
        var gameState = gameJson is null ? null : PersistenceJson.Deserialize<GameState>(gameJson);
        var derivedState = derivedJson is null ? null : PersistenceJson.Deserialize<DerivedState>(derivedJson);
        return new StateProjection(
            new ProjectionRevision(revision),
            remotePosition,
            lastSnapshotId is null ? null : new ObservationId(Guid.Parse(lastSnapshotId)),
            lastObservationId is null ? null : new ObservationId(Guid.Parse(lastObservationId)),
            Enum.Parse<ConsistencyStatus>(consistency, ignoreCase: false),
            gameState,
            derivedState);
    }

    public async ValueTask SaveProjectionAsync(
        StateProjection? expected,
        StateProjection next,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(next);
        if (next.GameState is null || next.Revision.Value < 1)
        {
            throw new ArgumentException("A persisted projection requires a GameState and a positive revision.", nameof(next));
        }

        if (expected is not null && next.Revision.Value != expected.Revision.Value + 1)
        {
            throw new ArgumentException("The next projection revision must increment exactly once.", nameof(next));
        }

        var remoteJson = next.RemotePosition is null ? null : PersistenceJson.Serialize(next.RemotePosition);
        var gameJson = PersistenceJson.Serialize(next.GameState);
        var derivedJson = next.DerivedState is null ? null : PersistenceJson.Serialize(next.DerivedState);
        var lastSnapshotId = next.LastSnapshotId?.ToString();
        var lastObservationId = next.LastObservationId?.ToString();
        var consistency = next.Consistency.ToString();
        var hash = ComputeProjectionHash(next.Revision.Value, remoteJson, lastSnapshotId, lastObservationId, consistency, gameJson, derivedJson);
        var updatedAt = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);

        using var command = CreateCommand();
        if (expected is null)
        {
            command.CommandText = """
                INSERT INTO state_projections (
                    scope_id, revision, remote_position_json, last_snapshot_id, last_observation_id,
                    consistency, game_state_json, derived_state_json, projection_sha256, updated_at)
                VALUES ($scope, $revision, $remote, $lastSnapshot, $lastObservation, $consistency, $game, $derived, $hash, $updatedAt);
                """;
        }
        else
        {
            command.CommandText = """
                UPDATE state_projections SET
                    revision = $revision, remote_position_json = $remote, last_snapshot_id = $lastSnapshot,
                    last_observation_id = $lastObservation, consistency = $consistency,
                    game_state_json = $game, derived_state_json = $derived, projection_sha256 = $hash, updated_at = $updatedAt
                WHERE scope_id = $scope AND revision = $expectedRevision;
                """;
            command.Parameters.AddWithValue("$expectedRevision", expected.Revision.Value);
        }

        command.Parameters.AddWithValue("$scope", SqliteDatabase.NormalizedScopeId);
        command.Parameters.AddWithValue("$revision", next.Revision.Value);
        command.Parameters.AddWithValue("$remote", (object?)remoteJson ?? DBNull.Value);
        command.Parameters.AddWithValue("$lastSnapshot", (object?)lastSnapshotId ?? DBNull.Value);
        command.Parameters.AddWithValue("$lastObservation", (object?)lastObservationId ?? DBNull.Value);
        command.Parameters.AddWithValue("$consistency", consistency);
        command.Parameters.AddWithValue("$game", gameJson);
        command.Parameters.AddWithValue("$derived", (object?)derivedJson ?? DBNull.Value);
        command.Parameters.AddWithValue("$hash", hash);
        command.Parameters.AddWithValue("$updatedAt", updatedAt);

        try
        {
            var affected = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            if (expected is not null && affected != 1)
            {
                throw new PersistenceConcurrencyException(
                    $"State projection revision {expected.Revision.Value} was not current; the write was rejected.");
            }
        }
        catch (SqliteException exception) when (exception.SqliteErrorCode == 19)
        {
            throw new PersistenceConcurrencyException("A state projection already exists or violates a storage constraint.", exception);
        }
    }

    private SqliteCommand CreateCommand()
    {
        var command = _connection.CreateCommand();
        command.Transaction = _transaction;
        return command;
    }

    private static string ComputeProjectionHash(
        long revision,
        string? remoteJson,
        string? lastSnapshotId,
        string? lastObservationId,
        string consistency,
        string? gameJson,
        string? derivedJson)
    {
        var canonical = string.Join('\n',
            "revision:" + revision.ToString(CultureInfo.InvariantCulture),
            "remote:" + (remoteJson ?? "<null>"),
            "snapshot:" + (lastSnapshotId ?? "<null>"),
            "observation:" + (lastObservationId ?? "<null>"),
            "consistency:" + consistency,
            "game:" + (gameJson ?? "<null>"),
            "derived:" + (derivedJson ?? "<null>"));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();
    }
}
