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
    }

    public IObservationStore Observations { get; }

    public IStateRepository States { get; }

    public IAuditRepository Audit { get; }

    public IOutboxRepository Outbox { get; }
}
