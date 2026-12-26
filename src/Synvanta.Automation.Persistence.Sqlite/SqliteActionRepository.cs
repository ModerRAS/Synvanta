using System.Globalization;
using Microsoft.Data.Sqlite;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Audit;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.Persistence;
using Synvanta.Automation.Contracts.Verification;

namespace Synvanta.Automation.Persistence.Sqlite;

internal sealed class SqliteActionRepository : IActionRepository
{
    private const string Columns = """
        action_id, decision_id, action_type, parameters_json, based_on_observation_id, based_on_revision,
        preconditions_json, expected_effects_json, baseline_json, status, final_status,
        created_at, updated_at, dispatch_time, verification_deadline, dispatch_attempt_count,
        latest_verification_id, dispatch_intent_json, row_version
        """;

    private readonly SqliteConnection _connection;
    private readonly SqliteTransaction _transaction;

    public SqliteActionRepository(SqliteConnection connection, SqliteTransaction transaction)
    {
        _connection = connection;
        _transaction = transaction;
    }

    public async ValueTask<ActionRecord?> GetAsync(ActionId actionId, CancellationToken cancellationToken = default)
    {
        using var command = CreateCommand($"SELECT {Columns} FROM actions WHERE action_id = $actionId;");
        command.Parameters.AddWithValue("$actionId", actionId.ToString());
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        var record = ReadAction(reader);
        await reader.DisposeAsync().ConfigureAwait(false);
        return await AttachEvidenceAsync(record, cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask<ActionId?> GetSlotHolderAsync(CancellationToken cancellationToken = default)
    {
        using var command = CreateCommand("SELECT holder_action_id FROM action_slot WHERE slot_id = 1;");
        var value = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return value is null or DBNull ? null : new ActionId(Guid.Parse(Convert.ToString(value, CultureInfo.InvariantCulture)!));
    }

    public async ValueTask<IReadOnlyList<ActionRecord>> ListAsync(CancellationToken cancellationToken = default)
    {
        using var command = CreateCommand($"SELECT {Columns} FROM actions ORDER BY created_at, action_id;");
        var records = new List<ActionRecord>();
        using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                records.Add(ReadAction(reader));
            }
        }

        var result = new List<ActionRecord>(records.Count);
        foreach (var record in records)
        {
            result.Add(await AttachEvidenceAsync(record, cancellationToken).ConfigureAwait(false));
        }

        return result;
    }

    public async ValueTask<IReadOnlyList<ActionRecord>> ListNonTerminalAsync(CancellationToken cancellationToken = default)
    {
        using var command = CreateCommand($"SELECT {Columns} FROM actions WHERE final_status IS NULL ORDER BY created_at, action_id;");
        var records = new List<ActionRecord>();
        using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                records.Add(ReadAction(reader));
            }
        }

        var result = new List<ActionRecord>(records.Count);
        foreach (var record in records)
        {
            result.Add(await AttachEvidenceAsync(record, cancellationToken).ConfigureAwait(false));
        }

        return result;
    }

    public async ValueTask<IReadOnlyList<ActionTransition>> ListTransitionsAsync(ActionId actionId, CancellationToken cancellationToken = default)
    {
        using var command = CreateCommand("SELECT action_id, sequence, from_status, to_status, occurred_at, reason_code, evidence_json FROM action_transitions WHERE action_id = $actionId ORDER BY sequence;");
        command.Parameters.AddWithValue("$actionId", actionId.ToString());
        var result = new List<ActionTransition>();
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            result.Add(new ActionTransition(
                new ActionId(Guid.Parse(reader.GetString(0))),
                reader.GetInt64(1),
                Enum.Parse<ActionStatus>(reader.GetString(2)),
                Enum.Parse<ActionStatus>(reader.GetString(3)),
                PersistenceJson.FromDatabase(reader.GetString(4)),
                reader.GetString(5),
                PersistenceJson.Deserialize<DomainObject>(reader.GetString(6))));
        }

        return result;
    }

    public async ValueTask<IReadOnlyList<VerificationRecord>> ListVerificationsAsync(ActionId actionId, CancellationToken cancellationToken = default)
    {
        using var command = CreateCommand("SELECT verification_id, action_id, verifier_id, verifier_version, evaluated_at, result_json FROM verification_records WHERE action_id = $actionId ORDER BY rowid;");
        command.Parameters.AddWithValue("$actionId", actionId.ToString());
        var result = new List<VerificationRecord>();
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            result.Add(new VerificationRecord(
                new VerificationId(Guid.Parse(reader.GetString(0))),
                new ActionId(Guid.Parse(reader.GetString(1))),
                new PolicyRef(reader.GetString(2), reader.GetInt32(3)),
                PersistenceJson.Deserialize<VerificationResult>(reader.GetString(5)),
                PersistenceJson.FromDatabase(reader.GetString(4))));
        }

        return result;
    }

    public async ValueTask<DispatchReceiptRecord?> GetDispatchReceiptAsync(ActionId actionId, CancellationToken cancellationToken = default)
    {
        using var command = CreateCommand("SELECT dispatch_receipt_id, action_id, kind, reason_code, recorded_at FROM dispatch_receipts WHERE action_id = $actionId;");
        command.Parameters.AddWithValue("$actionId", actionId.ToString());
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return new DispatchReceiptRecord(
            new DispatchReceiptId(Guid.Parse(reader.GetString(0))),
            new ActionId(Guid.Parse(reader.GetString(1))),
            Enum.Parse<DispatchReceiptKind>(reader.GetString(2)),
            reader.GetString(3),
            PersistenceJson.FromDatabase(reader.GetString(4)));
    }

    public async ValueTask SaveAsync(ActionSaveRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var next = request.Next ?? throw new ArgumentException("Next action is required.", nameof(request));
        if (request.AcquireSlot != (request.Expected is null))
        {
            throw new ArgumentException("A slot is acquired exactly when inserting a new action.", nameof(request));
        }

        if (request.ReleaseSlot != (next.FinalStatus is not null))
        {
            throw new ArgumentException("A slot is released exactly when an action reaches a terminal final status.", nameof(request));
        }

        if (request.Expected is not null && request.Expected.Id != next.Id)
        {
            throw new ArgumentException("Expected and next action ids differ.", nameof(request));
        }

        try
        {
            if (request.Expected is null)
            {
                await InsertActionAsync(next, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await UpdateActionAsync(request.Expected, next, cancellationToken).ConfigureAwait(false);
            }

            foreach (var transition in request.Transitions ?? [])
            {
                if (transition.ActionId != next.Id)
                {
                    throw new ArgumentException("A transition belongs to another action.", nameof(request));
                }

                await InsertTransitionAsync(transition, cancellationToken).ConfigureAwait(false);
            }

            var previousEvidence = request.Expected?.VerificationObservationIds ?? [];
            if (previousEvidence.Any(id => !next.VerificationObservationIds.Contains(id)))
            {
                throw new ArgumentException("Recorded action evidence cannot be removed.", nameof(request));
            }

            foreach (var observationId in next.VerificationObservationIds)
            {
                if (!previousEvidence.Contains(observationId))
                {
                    await InsertEvidenceAsync(next.Id, observationId, next.UpdatedAt, cancellationToken).ConfigureAwait(false);
                }
            }

            if (request.AcquireSlot)
            {
                await AcquireSlotAsync(next.Id, cancellationToken).ConfigureAwait(false);
            }

            if (request.ReleaseSlot)
            {
                await ReleaseSlotAsync(next.Id, cancellationToken).ConfigureAwait(false);
            }

            if (request.Verification is not null)
            {
                if (request.Verification.ActionId != next.Id)
                {
                    throw new ArgumentException("A verification record belongs to another action.", nameof(request));
                }

                await InsertVerificationAsync(request.Verification, cancellationToken).ConfigureAwait(false);
            }

            if (request.DispatchReceipt is not null)
            {
                if (request.DispatchReceipt.ActionId != next.Id)
                {
                    throw new ArgumentException("A dispatch receipt belongs to another action.", nameof(request));
                }

                await InsertReceiptAsync(request.DispatchReceipt, cancellationToken).ConfigureAwait(false);
            }

            foreach (var inboundObservation in request.InboundObservations ?? [])
            {
                await InsertInboundAsync(next.Id, inboundObservation, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (SqliteException exception)
        {
            throw new PersistenceException("The action aggregate violates a storage constraint: " + exception.Message, exception);
        }
    }

    private async ValueTask InsertActionAsync(ActionRecord next, CancellationToken cancellationToken)
    {
        using var command = CreateCommand("""
            INSERT INTO actions (action_id, decision_id, action_type, parameters_json, based_on_observation_id, based_on_revision,
                preconditions_json, expected_effects_json, baseline_json, status, final_status, created_at, updated_at,
                dispatch_time, verification_deadline, dispatch_attempt_count, latest_verification_id, dispatch_intent_json, row_version)
            VALUES ($id, $decisionId, $actionType, $parameters, $basedOnObservationId, $basedOnRevision,
                $preconditions, $expectedEffects, $baseline, $status, $finalStatus, $createdAt, $updatedAt,
                $dispatchTime, $deadline, $attemptCount, $latestVerificationId, $dispatchIntent, $rowVersion);
            """);
        BindAction(command, next);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask UpdateActionAsync(ActionRecord expected, ActionRecord next, CancellationToken cancellationToken)
    {
        using var command = CreateCommand("""
            UPDATE actions SET
                action_type = $actionType, parameters_json = $parameters, preconditions_json = $preconditions,
                expected_effects_json = $expectedEffects, baseline_json = $baseline, status = $status,
                final_status = $finalStatus, updated_at = $updatedAt, dispatch_time = $dispatchTime,
                verification_deadline = $deadline, dispatch_attempt_count = $attemptCount,
                latest_verification_id = $latestVerificationId, dispatch_intent_json = $dispatchIntent, row_version = $rowVersion
            WHERE action_id = $id AND row_version = $expectedRowVersion;
""");
        BindAction(command, next);
        command.Parameters.AddWithValue("$expectedRowVersion", expected.RowVersion);
        var changed = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        if (changed != 1)
        {
            throw new PersistenceConcurrencyException($"Action '{next.Id}' changed concurrently or does not exist.");
        }
    }

    private static void BindAction(SqliteCommand command, ActionRecord action)
    {
        command.Parameters.AddWithValue("$id", action.Id.ToString());
        command.Parameters.AddWithValue("$decisionId", action.DecisionId.ToString());
        command.Parameters.AddWithValue("$actionType", action.ActionType.Value);
        command.Parameters.AddWithValue("$parameters", PersistenceJson.Serialize(action.Parameters));
        command.Parameters.AddWithValue("$basedOnObservationId", action.BasedOnObservationId.ToString());
        command.Parameters.AddWithValue("$basedOnRevision", action.BasedOnRevision.Value);
        command.Parameters.AddWithValue("$preconditions", PersistenceJson.Serialize(action.Preconditions));
        command.Parameters.AddWithValue("$expectedEffects", PersistenceJson.Serialize(action.ExpectedEffects));
        command.Parameters.AddWithValue("$baseline", PersistenceJson.Serialize(action.Baseline));
        command.Parameters.AddWithValue("$status", action.Status.ToString());
        command.Parameters.AddWithValue("$finalStatus", action.FinalStatus is null ? DBNull.Value : action.FinalStatus.Value.ToString());
        command.Parameters.AddWithValue("$createdAt", PersistenceJson.ToDatabase(action.CreatedAt));
        command.Parameters.AddWithValue("$updatedAt", PersistenceJson.ToDatabase(action.UpdatedAt));
        command.Parameters.AddWithValue("$dispatchTime", action.DispatchTime is null ? DBNull.Value : PersistenceJson.ToDatabase(action.DispatchTime.Value));
        command.Parameters.AddWithValue("$deadline", action.VerificationDeadline is null ? DBNull.Value : PersistenceJson.ToDatabase(action.VerificationDeadline.Value));
        command.Parameters.AddWithValue("$attemptCount", action.DispatchAttemptCount);
        command.Parameters.AddWithValue("$latestVerificationId", action.LatestVerificationId is null ? DBNull.Value : action.LatestVerificationId.Value.ToString());
        command.Parameters.AddWithValue("$dispatchIntent", action.DispatchIntent is null ? DBNull.Value : PersistenceJson.Serialize(action.DispatchIntent));
        command.Parameters.AddWithValue("$rowVersion", action.RowVersion);
    }

    private async ValueTask InsertTransitionAsync(ActionTransition transition, CancellationToken cancellationToken)
    {
        using var command = CreateCommand("""
            INSERT INTO action_transitions (action_id, sequence, from_status, to_status, occurred_at, reason_code, evidence_json)
            VALUES ($actionId, $sequence, $from, $to, $occurredAt, $reason, $evidence);
""");
        command.Parameters.AddWithValue("$actionId", transition.ActionId.ToString());
        command.Parameters.AddWithValue("$sequence", transition.Sequence);
        command.Parameters.AddWithValue("$from", transition.From.ToString());
        command.Parameters.AddWithValue("$to", transition.To.ToString());
        command.Parameters.AddWithValue("$occurredAt", PersistenceJson.ToDatabase(transition.OccurredAt));
        command.Parameters.AddWithValue("$reason", transition.ReasonCode);
        command.Parameters.AddWithValue("$evidence", PersistenceJson.Serialize(transition.Evidence));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask InsertEvidenceAsync(ActionId actionId, ObservationId observationId, UtcInstant linkedAt, CancellationToken cancellationToken)
    {
        using var command = CreateCommand("INSERT INTO action_evidence (action_id, observation_id, linked_at) VALUES ($actionId, $observationId, $linkedAt);");
        command.Parameters.AddWithValue("$actionId", actionId.ToString());
        command.Parameters.AddWithValue("$observationId", observationId.ToString());
        command.Parameters.AddWithValue("$linkedAt", PersistenceJson.ToDatabase(linkedAt));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask AcquireSlotAsync(ActionId actionId, CancellationToken cancellationToken)
    {
        using var command = CreateCommand("UPDATE action_slot SET holder_action_id = $actionId WHERE slot_id = 1 AND holder_action_id IS NULL;");
        command.Parameters.AddWithValue("$actionId", actionId.ToString());
        var changed = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        if (changed != 1)
        {
            throw new PersistenceConcurrencyException("The single action slot is already occupied.");
        }
    }

    private async ValueTask ReleaseSlotAsync(ActionId actionId, CancellationToken cancellationToken)
    {
        using var command = CreateCommand("UPDATE action_slot SET holder_action_id = NULL WHERE slot_id = 1 AND holder_action_id = $actionId;");
        command.Parameters.AddWithValue("$actionId", actionId.ToString());
        var changed = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        if (changed != 1)
        {
            throw new PersistenceConcurrencyException($"Action '{actionId}' did not hold the action slot.");
        }
    }

    private async ValueTask InsertVerificationAsync(VerificationRecord verification, CancellationToken cancellationToken)
    {
        using var command = CreateCommand("""
            INSERT INTO verification_records (verification_id, action_id, verifier_id, verifier_version, evaluated_at, result_json)
            VALUES ($id, $actionId, $verifierId, $verifierVersion, $evaluatedAt, $result);
""");
        command.Parameters.AddWithValue("$id", verification.Id.ToString());
        command.Parameters.AddWithValue("$actionId", verification.ActionId.ToString());
        command.Parameters.AddWithValue("$verifierId", verification.Verifier.PolicyId);
        command.Parameters.AddWithValue("$verifierVersion", verification.Verifier.Version);
        command.Parameters.AddWithValue("$evaluatedAt", PersistenceJson.ToDatabase(verification.EvaluatedAt));
        command.Parameters.AddWithValue("$result", PersistenceJson.Serialize(verification.Result));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask InsertReceiptAsync(DispatchReceiptRecord receipt, CancellationToken cancellationToken)
    {
        using var command = CreateCommand("INSERT INTO dispatch_receipts (dispatch_receipt_id, action_id, kind, reason_code, recorded_at) VALUES ($id, $actionId, $kind, $reason, $recordedAt);");
        command.Parameters.AddWithValue("$id", receipt.Id.ToString());
        command.Parameters.AddWithValue("$actionId", receipt.ActionId.ToString());
        command.Parameters.AddWithValue("$kind", receipt.Kind.ToString());
        command.Parameters.AddWithValue("$reason", receipt.ReasonCode);
        command.Parameters.AddWithValue("$recordedAt", PersistenceJson.ToDatabase(receipt.RecordedAt));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask InsertInboundAsync(ActionId actionId, InboundObservation inbound, CancellationToken cancellationToken)
    {
        using var command = CreateCommand("INSERT INTO inbound_observations (inbound_id, action_id, stored_at, envelope_json) VALUES ($id, $actionId, $storedAt, $envelope);");
        command.Parameters.AddWithValue("$id", inbound.Id.ToString());
        command.Parameters.AddWithValue("$actionId", actionId.ToString());
        command.Parameters.AddWithValue("$storedAt", PersistenceJson.ToDatabase(inbound.StoredAt));
        command.Parameters.AddWithValue("$envelope", PersistenceJson.Serialize(inbound.Envelope));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask<ActionRecord> AttachEvidenceAsync(ActionRecord record, CancellationToken cancellationToken)
    {
        using var command = CreateCommand("SELECT observation_id FROM action_evidence WHERE action_id = $actionId ORDER BY observation_id;");
        command.Parameters.AddWithValue("$actionId", record.Id.ToString());
        var evidence = new List<ObservationId>();
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            evidence.Add(new ObservationId(Guid.Parse(reader.GetString(0))));
        }

        return evidence.Count == 0 ? record : record with { VerificationObservationIds = evidence };
    }

    private static ActionRecord ReadAction(SqliteDataReader reader)
    {
        return new ActionRecord(
            new ActionId(Guid.Parse(reader.GetString(0))),
            new DecisionId(Guid.Parse(reader.GetString(1))),
            new ActionType(reader.GetString(2)),
            PersistenceJson.Deserialize<DomainObject>(reader.GetString(3)),
            new ObservationId(Guid.Parse(reader.GetString(4))),
            new ProjectionRevision(reader.GetInt64(5)),
            PersistenceJson.Deserialize<List<Precondition>>(reader.GetString(6)),
            PersistenceJson.Deserialize<ExpectedEffects>(reader.GetString(7)),
            PersistenceJson.Deserialize<ActionBaseline>(reader.GetString(8)),
            Enum.Parse<ActionStatus>(reader.GetString(9)),
            reader.IsDBNull(10) ? null : Enum.Parse<ActionStatus>(reader.GetString(10)),
            PersistenceJson.FromDatabase(reader.GetString(11)),
            PersistenceJson.FromDatabase(reader.GetString(12)),
            reader.IsDBNull(13) ? null : PersistenceJson.FromDatabase(reader.GetString(13)),
            reader.IsDBNull(14) ? null : PersistenceJson.FromDatabase(reader.GetString(14)),
            reader.GetInt32(15),
            reader.IsDBNull(16) ? null : new VerificationId(Guid.Parse(reader.GetString(16))),
            [],
            reader.IsDBNull(17) ? null : PersistenceJson.Deserialize<DispatchIntent>(reader.GetString(17)),
            reader.GetInt64(18));
    }

    public async ValueTask RepairSlotAsync(ActionId? holderActionId, CancellationToken cancellationToken = default)
    {
        using var command = CreateCommand("UPDATE action_slot SET holder_action_id = $holder WHERE slot_id = 1;");
        command.Parameters.AddWithValue("$holder", holderActionId is null ? DBNull.Value : holderActionId.Value.ToString());
        if (await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
        {
            throw new PersistenceException("The action slot row is missing.");
        }
    }

    private SqliteCommand CreateCommand(string text)
    {
        var command = _connection.CreateCommand();
        command.Transaction = _transaction;
        command.CommandText = text;
        return command;
    }
}