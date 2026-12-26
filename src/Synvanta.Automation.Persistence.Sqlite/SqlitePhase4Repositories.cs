using System.Globalization;
using Microsoft.Data.Sqlite;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Persistence;
using Synvanta.Automation.Contracts.Recovery;
using Synvanta.Automation.Contracts.Scheduling;
using Synvanta.Automation.Contracts.State;

namespace Synvanta.Automation.Persistence.Sqlite;

internal sealed class SqliteStateCheckpointRepository : IStateCheckpointRepository
{
    private readonly SqliteConnection _connection;
    private readonly SqliteTransaction _transaction;

    public SqliteStateCheckpointRepository(SqliteConnection connection, SqliteTransaction transaction)
    {
        _connection = connection;
        _transaction = transaction;
    }

    public async ValueTask AddAsync(StateCheckpoint checkpoint, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(checkpoint);
        using var command = _connection.CreateCommand();
        command.Transaction = _transaction;
        command.CommandText = "INSERT INTO state_checkpoints (checkpoint_id, revision, through_ingest_sequence, projection_json, content_sha256, created_at, reason) VALUES ($id, $revision, $sequence, $projection, $sha, $createdAt, $reason)";
        command.Parameters.AddWithValue("$id", checkpoint.Id.ToString());
        command.Parameters.AddWithValue("$revision", checkpoint.Revision.Value);
        command.Parameters.AddWithValue("$sequence", checkpoint.ThroughIngestSequence);
        command.Parameters.AddWithValue("$projection", PersistenceJson.ToDatabase(checkpoint.Projection));
        command.Parameters.AddWithValue("$sha", checkpoint.ContentSha256);
        command.Parameters.AddWithValue("$createdAt", PersistenceJson.FormatInstant(checkpoint.CreatedAt));
        command.Parameters.AddWithValue("$reason", checkpoint.Reason);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask<StateCheckpoint?> GetLatestAsync(CancellationToken cancellationToken = default)
    {
        using var command = _connection.CreateCommand();
        command.Transaction = _transaction;
        command.CommandText = "SELECT checkpoint_id, revision, through_ingest_sequence, projection_json, content_sha256, created_at, reason FROM state_checkpoints ORDER BY revision DESC, created_at DESC LIMIT 1";
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? Read(reader) : null;
    }

    public async ValueTask<IReadOnlyList<StateCheckpoint>> ListAsync(int limit = 100, CancellationToken cancellationToken = default)
    {
        var rows = new List<StateCheckpoint>();
        using var command = _connection.CreateCommand();
        command.Transaction = _transaction;
        command.CommandText = "SELECT checkpoint_id, revision, through_ingest_sequence, projection_json, content_sha256, created_at, reason FROM state_checkpoints ORDER BY revision, created_at LIMIT $limit";
        command.Parameters.AddWithValue("$limit", Math.Max(1, limit));
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) rows.Add(Read(reader));
        return rows;
    }

    private static StateCheckpoint Read(SqliteDataReader reader) => new(
        new CheckpointId(Guid.Parse(reader.GetString(0), CultureInfo.InvariantCulture)),
        new ProjectionRevision(reader.GetInt64(1)),
        reader.GetInt64(2),
        PersistenceJson.FromDatabase<StateProjection>(reader.GetString(3)),
        reader.GetString(4),
        PersistenceJson.ParseInstant(reader.GetString(5)),
        reader.GetString(6));
}

internal sealed class SqliteRecoveryRepository : IRecoveryRepository
{
    private readonly SqliteConnection _connection;
    private readonly SqliteTransaction _transaction;

    public SqliteRecoveryRepository(SqliteConnection connection, SqliteTransaction transaction)
    {
        _connection = connection;
        _transaction = transaction;
    }

    public async ValueTask SaveAsync(RecoveryRun run, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(run);
        using var command = _connection.CreateCommand();
        command.Transaction = _transaction;
        command.CommandText = "INSERT INTO recovery_runs (run_id, started_at, completed_at, outcome, phases_json) VALUES ($id, $started, $completed, $outcome, $phases) ON CONFLICT(run_id) DO UPDATE SET completed_at = excluded.completed_at, outcome = excluded.outcome, phases_json = excluded.phases_json";
        command.Parameters.AddWithValue("$id", run.Id.ToString());
        command.Parameters.AddWithValue("$started", PersistenceJson.FormatInstant(run.StartedAt));
        command.Parameters.AddWithValue("$completed", run.CompletedAt is null ? DBNull.Value : PersistenceJson.FormatInstant(run.CompletedAt.Value));
        command.Parameters.AddWithValue("$outcome", run.Outcome);
        command.Parameters.AddWithValue("$phases", PersistenceJson.ToDatabase(run.Phases));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask<RecoveryRun?> GetAsync(RecoveryRunId runId, CancellationToken cancellationToken = default)
    {
        using var command = _connection.CreateCommand();
        command.Transaction = _transaction;
        command.CommandText = "SELECT run_id, started_at, completed_at, outcome, phases_json FROM recovery_runs WHERE run_id = $id";
        command.Parameters.AddWithValue("$id", runId.ToString());
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? Read(reader) : null;
    }

    public async ValueTask<RecoveryRun?> GetLatestAsync(CancellationToken cancellationToken = default)
    {
        using var command = _connection.CreateCommand();
        command.Transaction = _transaction;
        command.CommandText = "SELECT run_id, started_at, completed_at, outcome, phases_json FROM recovery_runs ORDER BY started_at DESC, rowid DESC LIMIT 1";
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? Read(reader) : null;
    }

    private static RecoveryRun Read(SqliteDataReader reader) => new(
        new RecoveryRunId(Guid.Parse(reader.GetString(0), CultureInfo.InvariantCulture)),
        PersistenceJson.ParseInstant(reader.GetString(1)),
        reader.IsDBNull(2) ? null : PersistenceJson.ParseInstant(reader.GetString(2)),
        reader.GetString(3),
        PersistenceJson.FromDatabase<IReadOnlyList<RecoveryPhaseResult>>(reader.GetString(4)) is var phases ? phases.ToArray() : []);
}

internal sealed class SqliteScheduleRepository : IScheduleRepository
{
    private readonly SqliteConnection _connection;
    private readonly SqliteTransaction _transaction;

    public SqliteScheduleRepository(SqliteConnection connection, SqliteTransaction transaction)
    {
        _connection = connection;
        _transaction = transaction;
    }

    public async ValueTask AddAsync(ScheduleDefinition schedule, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        using var command = _connection.CreateCommand();
        command.Transaction = _transaction;
        command.CommandText = "INSERT INTO schedules (schedule_id, name, kind, created_at, run_at, interval_ticks, condition_json, enabled, state, armed, next_due_at, row_version, evaluation_watermark_sequence) VALUES ($id, $name, $kind, $created, $runAt, $interval, $condition, $enabled, $state, $armed, $nextDue, $version, $evalWatermark)";
        command.Parameters.AddWithValue("$id", schedule.Id.ToString());
        command.Parameters.AddWithValue("$name", schedule.Name);
        command.Parameters.AddWithValue("$kind", schedule.Kind.ToString());
        command.Parameters.AddWithValue("$created", PersistenceJson.FormatInstant(schedule.CreatedAt));
        command.Parameters.AddWithValue("$runAt", schedule.RunAt is null ? DBNull.Value : PersistenceJson.FormatInstant(schedule.RunAt.Value));
        command.Parameters.AddWithValue("$interval", schedule.Interval is null ? DBNull.Value : schedule.Interval.Value.Ticks);
        command.Parameters.AddWithValue("$condition", schedule.Condition is null ? DBNull.Value : PersistenceJson.ToDatabase(schedule.Condition));
        command.Parameters.AddWithValue("$enabled", schedule.Enabled ? 1 : 0);
        command.Parameters.AddWithValue("$state", schedule.State.ToString());
        command.Parameters.AddWithValue("$armed", schedule.Armed ? 1 : 0);
        command.Parameters.AddWithValue("$nextDue", schedule.NextDueAt is null ? DBNull.Value : PersistenceJson.FormatInstant(schedule.NextDueAt.Value));
        command.Parameters.AddWithValue("$version", schedule.RowVersion);
        command.Parameters.AddWithValue("$evalWatermark", schedule.EvaluationWatermarkSequence);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask<ScheduleDefinition?> GetAsync(ScheduleId scheduleId, CancellationToken cancellationToken = default)
    {
        using var command = _connection.CreateCommand();
        command.Transaction = _transaction;
        command.CommandText = "SELECT schedule_id, name, kind, created_at, run_at, interval_ticks, condition_json, enabled, state, armed, next_due_at, row_version, evaluation_watermark_sequence FROM schedules WHERE schedule_id = $id";
        command.Parameters.AddWithValue("$id", scheduleId.ToString());
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadSchedule(reader) : null;
    }

    public async ValueTask<IReadOnlyList<ScheduleDefinition>> ListAsync(CancellationToken cancellationToken = default)
    {
        var rows = new List<ScheduleDefinition>();
        using var command = _connection.CreateCommand();
        command.Transaction = _transaction;
        command.CommandText = "SELECT schedule_id, name, kind, created_at, run_at, interval_ticks, condition_json, enabled, state, armed, next_due_at, row_version, evaluation_watermark_sequence FROM schedules ORDER BY created_at, schedule_id";
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) rows.Add(ReadSchedule(reader));
        return rows;
    }

    public async ValueTask SaveAsync(ScheduleDefinition expected, ScheduleDefinition next, CancellationToken cancellationToken = default)
    {
        using var command = _connection.CreateCommand();
        command.Transaction = _transaction;
        command.CommandText = "UPDATE schedules SET name = $name, enabled = $enabled, state = $state, armed = $armed, next_due_at = $nextDue, row_version = $version, evaluation_watermark_sequence = $evalWatermark WHERE schedule_id = $id AND row_version = $expectedVersion";
        command.Parameters.AddWithValue("$id", next.Id.ToString());
        command.Parameters.AddWithValue("$name", next.Name);
        command.Parameters.AddWithValue("$enabled", next.Enabled ? 1 : 0);
        command.Parameters.AddWithValue("$state", next.State.ToString());
        command.Parameters.AddWithValue("$armed", next.Armed ? 1 : 0);
        command.Parameters.AddWithValue("$nextDue", next.NextDueAt is null ? DBNull.Value : PersistenceJson.FormatInstant(next.NextDueAt.Value));
        command.Parameters.AddWithValue("$version", next.RowVersion);
        command.Parameters.AddWithValue("$expectedVersion", expected.RowVersion);
        command.Parameters.AddWithValue("$evalWatermark", next.EvaluationWatermarkSequence);
        if (await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
        {
            throw new PersistenceConcurrencyException($"Schedule '{next.Id}' was modified concurrently.");
        }
    }

    public async ValueTask<bool> TryAddOccurrenceAsync(ScheduleOccurrence occurrence, CancellationToken cancellationToken = default)
    {
        using var command = _connection.CreateCommand();
        command.Transaction = _transaction;
        command.CommandText = "INSERT OR IGNORE INTO schedule_occurrences (occurrence_id, schedule_id, scheduled_for, watermark_ingest_sequence, status, claimed_at, resolved_at, reason_code, refresh_observation_id, decision_ids_json) VALUES ($id, $scheduleId, $scheduledFor, $watermark, $status, $claimedAt, $resolvedAt, $reason, $refreshObservationId, $decisions)";
        command.Parameters.AddWithValue("$id", occurrence.Id.ToString());
        command.Parameters.AddWithValue("$scheduleId", occurrence.ScheduleId.ToString());
        command.Parameters.AddWithValue("$scheduledFor", PersistenceJson.FormatInstant(occurrence.ScheduledFor));
        command.Parameters.AddWithValue("$watermark", occurrence.WatermarkIngestSequence);
        command.Parameters.AddWithValue("$status", occurrence.Status.ToString());
        command.Parameters.AddWithValue("$claimedAt", PersistenceJson.FormatInstant(occurrence.ClaimedAt));
        command.Parameters.AddWithValue("$resolvedAt", occurrence.ResolvedAt is null ? DBNull.Value : PersistenceJson.FormatInstant(occurrence.ResolvedAt.Value));
        command.Parameters.AddWithValue("$reason", occurrence.ReasonCode is null ? DBNull.Value : occurrence.ReasonCode);
        command.Parameters.AddWithValue("$refreshObservationId", occurrence.RefreshObservationId is null ? DBNull.Value : occurrence.RefreshObservationId.Value.ToString());
        command.Parameters.AddWithValue("$decisions", PersistenceJson.ToDatabase(occurrence.DecisionIds));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    public async ValueTask<ScheduleOccurrence?> GetOccurrenceAsync(ScheduleId scheduleId, UtcInstant scheduledFor, CancellationToken cancellationToken = default)
    {
        using var command = _connection.CreateCommand();
        command.Transaction = _transaction;
        command.CommandText = "SELECT occurrence_id, schedule_id, scheduled_for, watermark_ingest_sequence, status, claimed_at, resolved_at, reason_code, refresh_observation_id, decision_ids_json FROM schedule_occurrences WHERE schedule_id = $scheduleId AND scheduled_for = $scheduledFor";
        command.Parameters.AddWithValue("$scheduleId", scheduleId.ToString());
        command.Parameters.AddWithValue("$scheduledFor", PersistenceJson.FormatInstant(scheduledFor));
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadOccurrence(reader) : null;
    }

    public async ValueTask SaveOccurrenceAsync(ScheduleOccurrence expected, ScheduleOccurrence next, CancellationToken cancellationToken = default)
    {
        using var command = _connection.CreateCommand();
        command.Transaction = _transaction;
        command.CommandText = "UPDATE schedule_occurrences SET status = $status, resolved_at = $resolvedAt, reason_code = $reason, refresh_observation_id = $refreshObservationId, decision_ids_json = $decisions WHERE occurrence_id = $id AND status = $expectedStatus";
        command.Parameters.AddWithValue("$id", next.Id.ToString());
        command.Parameters.AddWithValue("$status", next.Status.ToString());
        command.Parameters.AddWithValue("$resolvedAt", next.ResolvedAt is null ? DBNull.Value : PersistenceJson.FormatInstant(next.ResolvedAt.Value));
        command.Parameters.AddWithValue("$reason", next.ReasonCode is null ? DBNull.Value : next.ReasonCode);
        command.Parameters.AddWithValue("$refreshObservationId", next.RefreshObservationId is null ? DBNull.Value : next.RefreshObservationId.Value.ToString());
        command.Parameters.AddWithValue("$decisions", PersistenceJson.ToDatabase(next.DecisionIds));
        command.Parameters.AddWithValue("$expectedStatus", expected.Status.ToString());
        if (await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
        {
            throw new PersistenceConcurrencyException($"Occurrence '{next.Id}' was already resolved.");
        }
    }

    public async ValueTask<IReadOnlyList<ScheduleOccurrence>> ListUnresolvedOccurrencesAsync(CancellationToken cancellationToken = default)
    {
        var rows = new List<ScheduleOccurrence>();
        using var command = _connection.CreateCommand();
        command.Transaction = _transaction;
        command.CommandText = "SELECT occurrence_id, schedule_id, scheduled_for, watermark_ingest_sequence, status, claimed_at, resolved_at, reason_code, refresh_observation_id, decision_ids_json FROM schedule_occurrences WHERE status = 'Claimed' ORDER BY claimed_at, occurrence_id";
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) rows.Add(ReadOccurrence(reader));
        return rows;
    }

    public async ValueTask<IReadOnlyList<ScheduleOccurrence>> ListOccurrencesAsync(ScheduleId scheduleId, CancellationToken cancellationToken = default)
    {
        var rows = new List<ScheduleOccurrence>();
        using var command = _connection.CreateCommand();
        command.Transaction = _transaction;
        command.CommandText = "SELECT occurrence_id, schedule_id, scheduled_for, watermark_ingest_sequence, status, claimed_at, resolved_at, reason_code, refresh_observation_id, decision_ids_json FROM schedule_occurrences WHERE schedule_id = $scheduleId ORDER BY scheduled_for, claimed_at";
        command.Parameters.AddWithValue("$scheduleId", scheduleId.ToString());
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) rows.Add(ReadOccurrence(reader));
        return rows;
    }

    private static ScheduleDefinition ReadSchedule(SqliteDataReader reader) => new(
        new ScheduleId(Guid.Parse(reader.GetString(0), CultureInfo.InvariantCulture)),
        reader.GetString(1),
        Enum.Parse<ScheduleKind>(reader.GetString(2), false),
        PersistenceJson.ParseInstant(reader.GetString(3)),
        reader.IsDBNull(4) ? null : PersistenceJson.ParseInstant(reader.GetString(4)),
        reader.IsDBNull(5) ? null : TimeSpan.FromTicks(reader.GetInt64(5)),
        reader.IsDBNull(6) ? null : PersistenceJson.FromDatabase<TriggerCondition>(reader.GetString(6)),
        reader.GetInt64(7) != 0,
        Enum.Parse<ScheduleState>(reader.GetString(8), false),
        reader.GetInt64(9) != 0,
        reader.IsDBNull(10) ? null : PersistenceJson.ParseInstant(reader.GetString(10)),
        reader.GetInt64(11)) { EvaluationWatermarkSequence = reader.GetInt64(12) };

    private static ScheduleOccurrence ReadOccurrence(SqliteDataReader reader) => new(
        new OccurrenceId(Guid.Parse(reader.GetString(0), CultureInfo.InvariantCulture)),
        new ScheduleId(Guid.Parse(reader.GetString(1), CultureInfo.InvariantCulture)),
        PersistenceJson.ParseInstant(reader.GetString(2)),
        reader.GetInt64(3),
        Enum.Parse<ScheduleOccurrenceStatus>(reader.GetString(4), false),
        PersistenceJson.ParseInstant(reader.GetString(5)),
        reader.IsDBNull(6) ? null : PersistenceJson.ParseInstant(reader.GetString(6)),
        reader.IsDBNull(7) ? null : reader.GetString(7),
        reader.IsDBNull(8) ? null : new ObservationId(Guid.Parse(reader.GetString(8), CultureInfo.InvariantCulture)),
        PersistenceJson.FromDatabase<IReadOnlyList<DecisionId>>(reader.GetString(9)) is var ids ? ids.ToArray() : []);
}