using System.Reflection;
using Microsoft.Data.Sqlite;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.Persistence;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Persistence.Sqlite;
using Synvanta.Automation.TestSupport;
using Xunit;

namespace Synvanta.Automation.Persistence.Tests;

public sealed class Phase5MigrationTests
{
    [Fact]
    public async Task Phase3_database_with_predispatch_action_upgrades_in_place_and_accepts_cancellation()
    {
        using var temporary = new TemporaryDatabase();
        var resources = typeof(SqliteDatabase).Assembly.GetManifestResourceNames()
            .Where(static name => name.Contains(".Migrations.", StringComparison.Ordinal) && name.EndsWith(".sql", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(4, resources.Length);

        var database = new SqliteDatabase(temporary.Path);
        try
        {
            using (var raw = new SqliteConnection($"Data Source={temporary.Path};Pooling=False;Foreign Keys=True;"))
            {
                await raw.OpenAsync();
                using (var create = raw.CreateCommand())
                {
                    create.CommandText = "CREATE TABLE schema_migrations (version INTEGER PRIMARY KEY, name TEXT NOT NULL, applied_at TEXT NOT NULL);";
                    _ = await create.ExecuteNonQueryAsync();
                }

                for (var version = 1; version <= 3; version++)
                {
                    using var apply = raw.CreateCommand();
                    await using (var stream = typeof(SqliteDatabase).Assembly.GetManifestResourceStream(resources[version - 1])!)
                    using (var reader = new StreamReader(stream))
                    {
                        apply.CommandText = await reader.ReadToEndAsync();
                    }

                    _ = await apply.ExecuteNonQueryAsync();
                    using var record = raw.CreateCommand();
                    record.CommandText = "INSERT INTO schema_migrations (version, name, applied_at) VALUES ($version, $name, $at);";
                    record.Parameters.AddWithValue("$version", version);
                    record.Parameters.AddWithValue("$name", resources[version - 1]);
                    record.Parameters.AddWithValue("$at", "2026-04-05T06:07:08.0000000+00:00");
                    _ = await record.ExecuteNonQueryAsync();
                }
            }

            var unitOfWork = new SqliteUnitOfWork(database);
            ActionId actionId;
            try
            {
                var seed = await unitOfWork.ExecuteAsync(async (context, ct) =>
                {
                    var observation = await context.Observations.AddAsync(TestData.Observation(), ct);
                    var projection = TestData.Projection(1, 100, "P:1");
                    await context.States.SaveProjectionAsync(null, projection, ct);
                    var proposal = new ActionProposal(
                        new ActionType("Legacy.ExperimentalAction"),
                        new DomainObject(new DomainContractRef("legacy.parameters", 1), new ObjectValue([])),
                        observation.Id,
                        projection.Revision,
                        [],
                        new ExpectedEffects(new DomainContractRef("legacy.effects", 1), []));
                    var decision = new DecisionRecord(
                        DecisionId.New(), proposal, new PolicyRef("legacy.policy", 1), 7, DecisionGateOutcome.Rejected, [], TestData.FixedTime, null);
                    await context.Decisions.AddAsync(decision, ct);
                    var record = new ActionRecord(
                        ActionId.New(), decision.Id, proposal.ActionType, proposal.Parameters, observation.Id,
                        projection.Revision, [], proposal.ExpectedEffects,
                        new ActionBaseline(projection.Revision, null, null, observation.Id, projection.GameState!),
                        ActionStatus.Proposed, null, TestData.FixedTime, TestData.FixedTime, null, null, 0, null, [], null, 1);
                    await context.Actions.SaveAsync(new ActionSaveRequest(null, record, [], null, null, [], true, false), ct);
                    return (record.Id, ObservationId: observation.Id);
                });
                actionId = seed.Id;

                database.EnsureCreated();

                var beforeCancel = await unitOfWork.ReadAsync((context, ct) => context.Actions.GetAsync(actionId, ct));
                Assert.NotNull(beforeCancel);
                Assert.Equal(ActionStatus.Proposed, beforeCancel.Status);
                Assert.Equal(actionId, await unitOfWork.ReadAsync((context, ct) => context.Actions.GetSlotHolderAsync(ct)));
                Assert.NotNull(await unitOfWork.ReadAsync((context, ct) => context.Observations.GetAsync(seed.ObservationId, ct)));

                var cancelled = beforeCancel with
                {
                    Status = ActionStatus.Cancelled,
                    FinalStatus = ActionStatus.Cancelled,
                    UpdatedAt = new UtcInstant(TestData.FixedTime.Value.AddSeconds(1)),
                    RowVersion = beforeCancel.RowVersion + 1,
                };
                await unitOfWork.ExecuteAsync((context, ct) => context.Actions.SaveAsync(
                    new ActionSaveRequest(beforeCancel, cancelled, [], null, null, [], false, true), ct));
                var loaded = await unitOfWork.ReadAsync((context, ct) => context.Actions.GetAsync(actionId, ct));
                Assert.NotNull(loaded);
                Assert.Equal(ActionStatus.Cancelled, loaded.Status);
                Assert.Equal(ActionStatus.Cancelled, loaded.FinalStatus);
                Assert.Equal(0, loaded.DispatchAttemptCount);
                Assert.Null(loaded.DispatchTime);
                Assert.Null(loaded.DispatchIntent);
                Assert.Null(await unitOfWork.ReadAsync((context, ct) => context.Actions.GetSlotHolderAsync(ct)));
            }
            finally
            {
                unitOfWork.Dispose();
            }

            using (var raw = new SqliteConnection($"Data Source={temporary.Path};Pooling=False;Foreign Keys=True;"))
            {
                await raw.OpenAsync();
                using (var verify = raw.CreateCommand())
                {
                    verify.CommandText = """
                        SELECT (SELECT COUNT(*) FROM schema_migrations),
                               (SELECT COUNT(*) FROM actions WHERE action_id = $id AND status = 'Cancelled'),
                               (SELECT COUNT(*) FROM sqlite_master WHERE type = 'index' AND name IN ('ux_actions_one_active', 'ix_actions_final_status')),
                               (SELECT COUNT(*) FROM sqlite_master WHERE type = 'trigger' AND name = 'trg_actions_no_delete'),
                               (SELECT COUNT(*) FROM pragma_foreign_key_check);
                        """;
                    verify.Parameters.AddWithValue("$id", actionId.ToString());
                    await using var reader = await verify.ExecuteReaderAsync();
                    Assert.True(await reader.ReadAsync());
                    Assert.Equal(4L, reader.GetInt64(0));
                    Assert.Equal(1L, reader.GetInt64(1));
                    Assert.Equal(2L, reader.GetInt64(2));
                    Assert.Equal(1L, reader.GetInt64(3));
                    Assert.Equal(0L, reader.GetInt64(4));
                }

                using var delete = raw.CreateCommand();
                delete.CommandText = "DELETE FROM actions WHERE action_id = $id;";
                delete.Parameters.AddWithValue("$id", actionId.ToString());
                _ = await Assert.ThrowsAsync<SqliteException>(() => delete.ExecuteNonQueryAsync());
            }

            database.EnsureCreated();
        }
        finally
        {
            SqliteConnection.ClearAllPools();
        }
    }
}
