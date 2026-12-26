using Microsoft.Data.Sqlite;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Persistence;

namespace Synvanta.Automation.Persistence.Sqlite;

internal sealed class SqliteDecisionRepository : IDecisionRepository
{
    private readonly SqliteConnection _connection;
    private readonly SqliteTransaction _transaction;

    public SqliteDecisionRepository(SqliteConnection connection, SqliteTransaction transaction)
    {
        _connection = connection;
        _transaction = transaction;
    }

    public async ValueTask AddAsync(DecisionRecord decision, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(decision);
        try
        {
            using var command = CreateCommand("""
                INSERT INTO decisions (decision_id, proposal_json, policy_id, policy_version, deterministic_seed, outcome, reasons_json, decided_at, action_id)
                VALUES ($id, $proposal, $policyId, $policyVersion, $seed, $outcome, $reasons, $decidedAt, $actionId);
""");
            command.Parameters.AddWithValue("$id", decision.Id.ToString());
            command.Parameters.AddWithValue("$proposal", PersistenceJson.Serialize(decision.Proposal));
            command.Parameters.AddWithValue("$policyId", decision.Policy.PolicyId);
            command.Parameters.AddWithValue("$policyVersion", decision.Policy.Version);
            command.Parameters.AddWithValue("$seed", decision.DeterministicSeed);
            command.Parameters.AddWithValue("$outcome", decision.Outcome.ToString());
            command.Parameters.AddWithValue("$reasons", PersistenceJson.Serialize(decision.Reasons));
            command.Parameters.AddWithValue("$decidedAt", PersistenceJson.ToDatabase(decision.DecidedAt));
            command.Parameters.AddWithValue("$actionId", decision.ActionId is null ? DBNull.Value : decision.ActionId.Value.ToString());
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (SqliteException exception)
        {
            throw new PersistenceException("The decision record violates a storage constraint: " + exception.Message, exception);
        }
    }

    public async ValueTask<DecisionRecord?> GetAsync(DecisionId decisionId, CancellationToken cancellationToken = default)
    {
        using var command = CreateCommand("""
            SELECT decision_id, proposal_json, policy_id, policy_version, deterministic_seed, outcome, reasons_json, decided_at, action_id
            FROM decisions WHERE decision_id = $id;
""");
        command.Parameters.AddWithValue("$id", decisionId.ToString());
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return new DecisionRecord(
            new DecisionId(Guid.Parse(reader.GetString(0))),
            PersistenceJson.Deserialize<ActionProposal>(reader.GetString(1)),
            new PolicyRef(reader.GetString(2), reader.GetInt32(3)),
            reader.GetInt32(4),
            Enum.Parse<DecisionGateOutcome>(reader.GetString(5)),
            PersistenceJson.Deserialize<List<DecisionReason>>(reader.GetString(6)),
            PersistenceJson.FromDatabase(reader.GetString(7)),
            reader.IsDBNull(8) ? null : new ActionId(Guid.Parse(reader.GetString(8))));
    }

    private SqliteCommand CreateCommand(string text)
    {
        var command = _connection.CreateCommand();
        command.Transaction = _transaction;
        command.CommandText = text;
        return command;
    }
}