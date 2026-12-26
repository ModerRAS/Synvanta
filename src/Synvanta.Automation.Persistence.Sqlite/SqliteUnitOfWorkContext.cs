using Microsoft.Data.Sqlite;
using Synvanta.Automation.Contracts.Persistence;

namespace Synvanta.Automation.Persistence.Sqlite;

internal sealed class SqliteUnitOfWorkContext : IUnitOfWorkContext
{
    public SqliteUnitOfWorkContext(SqliteConnection connection, SqliteTransaction transaction)
    {
        Observations = new SqliteObservationStore(connection, transaction);
        States = new SqliteStateRepository(connection, transaction);
        Audit = new SqliteAuditRepository(connection, transaction);
        Outbox = new SqliteOutboxRepository(connection, transaction);
        Actions = new SqliteActionRepository(connection, transaction);
        Decisions = new SqliteDecisionRepository(connection, transaction);
        Inbound = new SqliteInboundObservationStore(connection, transaction);
        Checkpoints = new SqliteStateCheckpointRepository(connection, transaction);
        Recovery = new SqliteRecoveryRepository(connection, transaction);
        Schedules = new SqliteScheduleRepository(connection, transaction);
    }

    public IObservationStore Observations { get; }

    public IStateRepository States { get; }

    public IAuditRepository Audit { get; }

    public IOutboxRepository Outbox { get; }

    public IActionRepository Actions { get; }

    public IDecisionRepository Decisions { get; }

    public IInboundObservationStore Inbound { get; }

    public Synvanta.Automation.Contracts.State.IStateCheckpointRepository Checkpoints { get; }

    public Synvanta.Automation.Contracts.Recovery.IRecoveryRepository Recovery { get; }

    public Synvanta.Automation.Contracts.Persistence.IScheduleRepository Schedules { get; }
}