using Microsoft.Data.Sqlite;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.Replay;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Contracts.Verification;
using ObservationRecord = Synvanta.Automation.Contracts.Observation.Observation;

namespace Synvanta.Automation.Persistence.Sqlite;

/// <summary>Read-only replay adapter. It opens SQLite with Mode=ReadOnly and exposes no write method.</summary>
public sealed class SqliteReplayDataSource : IReplayDataSource, IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly SqliteDatabase _database;

    public SqliteReplayDataSource(SqliteDatabase database, TimeSpan? busyTimeout = null)
    {
        _database = database ?? throw new ArgumentNullException(nameof(database));
        if (!File.Exists(database.DatabasePath))
        {
            throw new FileNotFoundException("Replay requires an existing operational database; it never creates or migrates one.", database.DatabasePath);
        }

        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = database.DatabasePath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
            DefaultTimeout = 5,
        };
        _connection = new SqliteConnection(builder.ToString());
        _connection.Open();
    }

    public async ValueTask<IReadOnlyList<ObservationRecord>> ListObservationsAsync(CancellationToken cancellationToken = default)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "SELECT ingest_sequence, observation_id, source, request_id, action_id, received_at, protocol_version, remote_position_json, raw_payload, normalizer_id, normalizer_version, schema_json, normalized_json, status, conflict_json, payload_content_type FROM observations ORDER BY ingest_sequence";
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var rows = new List<ObservationRecord>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rows.Add(new ObservationRecord(
                new ObservationId(Guid.Parse(reader.GetString(1))),
                reader.GetInt64(0),
                new SourceId(reader.GetString(2)),
                reader.IsDBNull(3) ? null : reader.GetString(3),
                reader.IsDBNull(4) ? null : new ActionId(Guid.Parse(reader.GetString(4))),
                PersistenceJson.FromDatabase(reader.GetString(5)),
                reader.IsDBNull(6) ? null : reader.GetString(6),
                reader.IsDBNull(7) ? null : PersistenceJson.FromDatabase<RemotePosition>(reader.GetString(7)),
                new RawPayload(reader.GetString(15), (byte[])reader[8]),
                reader.IsDBNull(9) ? null : new NormalizerRef(reader.GetString(9), reader.GetInt32(10)),
                reader.IsDBNull(11) ? null : PersistenceJson.FromDatabase<StateSchemaRef>(reader.GetString(11)),
                PersistenceJson.FromDatabase<IReadOnlyList<NormalizedUpdate>>(reader.GetString(12)).ToArray(),
                Enum.Parse<ObservationProcessingStatus>(reader.GetString(13), false),
                reader.IsDBNull(14) ? null : PersistenceJson.FromDatabase<ProjectionConflict>(reader.GetString(14))));
        }
        return rows;
    }

    public async ValueTask<IReadOnlyList<DecisionRecord>> ListDecisionsAsync(UtcInstant? notBefore = null, UtcInstant? notAfter = null, CancellationToken cancellationToken = default)
    {
        using var command = _connection.CreateCommand();
        var clauses = new List<string>();
        if (notBefore is not null) { clauses.Add("decided_at >= $notBefore"); command.Parameters.AddWithValue("$notBefore", PersistenceJson.FormatInstant(notBefore.Value)); }
        if (notAfter is not null) { clauses.Add("decided_at <= $notAfter"); command.Parameters.AddWithValue("$notAfter", PersistenceJson.FormatInstant(notAfter.Value)); }
        command.CommandText = "SELECT decision_id, proposal_json, policy_id, policy_version, deterministic_seed, outcome, reasons_json, decided_at, action_id FROM decisions" + (clauses.Count == 0 ? "" : " WHERE " + string.Join(" AND ", clauses)) + " ORDER BY decided_at, decision_id";
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var rows = new List<DecisionRecord>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rows.Add(new DecisionRecord(
                new DecisionId(Guid.Parse(reader.GetString(0))),
                PersistenceJson.FromDatabase<ActionProposal>(reader.GetString(1)),
                new PolicyRef(reader.GetString(2), reader.GetInt32(3)),
                reader.GetInt32(4),
                Enum.Parse<DecisionGateOutcome>(reader.GetString(5), false),
                PersistenceJson.FromDatabase<IReadOnlyList<DecisionReason>>(reader.GetString(6)).ToArray(),
                PersistenceJson.ParseInstant(reader.GetString(7)),
                reader.IsDBNull(8) ? null : new ActionId(Guid.Parse(reader.GetString(8)))));
        }
        return rows;
    }

    public async ValueTask<IReadOnlyList<ActionRecord>> ListActionsAsync(CancellationToken cancellationToken = default)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "SELECT action_id, decision_id, action_type, parameters_json, based_on_observation_id, based_on_revision, preconditions_json, expected_effects_json, baseline_json, status, final_status, created_at, updated_at, dispatch_time, verification_deadline, dispatch_attempt_count, latest_verification_id, dispatch_intent_json, row_version FROM actions ORDER BY created_at, action_id";
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var rows = new List<ActionRecord>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var id = new ActionId(Guid.Parse(reader.GetString(0)));
            using var evidence = _connection.CreateCommand();
            evidence.CommandText = "SELECT observation_id FROM action_evidence WHERE action_id = $id ORDER BY rowid";
            evidence.Parameters.AddWithValue("$id", id.ToString());
            var evidenceIds = new List<ObservationId>();
            using (var er = await evidence.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
            {
                while (await er.ReadAsync(cancellationToken).ConfigureAwait(false)) evidenceIds.Add(new ObservationId(Guid.Parse(er.GetString(0))));
            }
            rows.Add(new ActionRecord(
                id,
                new DecisionId(Guid.Parse(reader.GetString(1))),
                new ActionType(reader.GetString(2)),
                PersistenceJson.FromDatabase<DomainObject>(reader.GetString(3)),
                new ObservationId(Guid.Parse(reader.GetString(4))),
                new ProjectionRevision(reader.GetInt64(5)),
                PersistenceJson.FromDatabase<IReadOnlyList<Precondition>>(reader.GetString(6)).ToArray(),
                PersistenceJson.FromDatabase<ExpectedEffects>(reader.GetString(7)),
                PersistenceJson.FromDatabase<ActionBaseline>(reader.GetString(8)),
                Enum.Parse<ActionStatus>(reader.GetString(9), false),
                reader.IsDBNull(10) ? null : Enum.Parse<ActionStatus>(reader.GetString(10), false),
                PersistenceJson.ParseInstant(reader.GetString(11)),
                PersistenceJson.ParseInstant(reader.GetString(12)),
                reader.IsDBNull(13) ? null : PersistenceJson.ParseInstant(reader.GetString(13)),
                reader.IsDBNull(14) ? null : PersistenceJson.ParseInstant(reader.GetString(14)),
                reader.GetInt32(15),
                reader.IsDBNull(16) ? null : new VerificationId(Guid.Parse(reader.GetString(16))),
                evidenceIds,
                reader.IsDBNull(17) ? null : PersistenceJson.FromDatabase<DispatchIntent>(reader.GetString(17)),
                reader.GetInt64(18)));
        }
        return rows;
    }

    public async ValueTask<IReadOnlyList<ActionTransition>> ListTransitionsAsync(ActionId? actionId = null, CancellationToken cancellationToken = default)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "SELECT action_id, sequence, from_status, to_status, occurred_at, reason_code, evidence_json FROM action_transitions" + (actionId is null ? "" : " WHERE action_id = $id") + " ORDER BY action_id, sequence";
        if (actionId is not null) command.Parameters.AddWithValue("$id", actionId.Value.ToString());
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var rows = new List<ActionTransition>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rows.Add(new ActionTransition(new ActionId(Guid.Parse(reader.GetString(0))), reader.GetInt64(1), Enum.Parse<ActionStatus>(reader.GetString(2), false), Enum.Parse<ActionStatus>(reader.GetString(3), false), PersistenceJson.ParseInstant(reader.GetString(4)), reader.GetString(5), PersistenceJson.FromDatabase<DomainObject>(reader.GetString(6))));
        }
        return rows;
    }

    public async ValueTask<IReadOnlyList<VerificationRecord>> ListVerificationsAsync(ActionId? actionId = null, CancellationToken cancellationToken = default)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "SELECT verification_id, action_id, verifier_id, verifier_version, evaluated_at, result_json FROM verification_records" + (actionId is null ? "" : " WHERE action_id = $id") + " ORDER BY action_id, rowid";
        if (actionId is not null) command.Parameters.AddWithValue("$id", actionId.Value.ToString());
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var rows = new List<VerificationRecord>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rows.Add(new VerificationRecord(new VerificationId(Guid.Parse(reader.GetString(0))), new ActionId(Guid.Parse(reader.GetString(1))), new PolicyRef(reader.GetString(2), reader.GetInt32(3)), PersistenceJson.FromDatabase<VerificationResult>(reader.GetString(5)), PersistenceJson.ParseInstant(reader.GetString(4))));
        }
        return rows;
    }

    public async ValueTask<IReadOnlyList<StateCheckpoint>> ListCheckpointsAsync(CancellationToken cancellationToken = default)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "SELECT checkpoint_id, revision, through_ingest_sequence, projection_json, content_sha256, created_at, reason FROM state_checkpoints ORDER BY revision, created_at";
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var rows = new List<StateCheckpoint>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rows.Add(new StateCheckpoint(new CheckpointId(Guid.Parse(reader.GetString(0))), new ProjectionRevision(reader.GetInt64(1)), reader.GetInt64(2), PersistenceJson.FromDatabase<StateProjection>(reader.GetString(3)), reader.GetString(4), PersistenceJson.ParseInstant(reader.GetString(5)), reader.GetString(6)));
        }
        return rows;
    }

    public void Dispose() => _connection.Dispose();
}