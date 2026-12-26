using Microsoft.Data.Sqlite;
using Synvanta.Automation.Contracts.Persistence;

namespace Synvanta.Automation.Persistence.Sqlite;

/// <summary>Single-writer SQLite unit of work. Network and other I/O must stay outside its callbacks.</summary>
public sealed class SqliteUnitOfWork : IUnitOfWork, IDisposable
{
    private readonly SqliteDatabase _database;
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private bool _disposed;

    public SqliteUnitOfWork(SqliteDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);
        _database = database;
    }

    public async ValueTask ExecuteAsync(
        Func<IUnitOfWorkContext, CancellationToken, ValueTask> work,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(work);

        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var connection = _database.OpenWriteConnection();
            using var transaction = connection.BeginTransaction(deferred: false);
            var context = new SqliteUnitOfWorkContext(connection, transaction);
            try
            {
                await work(context, cancellationToken).ConfigureAwait(false);
                transaction.Commit();
            }
            catch (SqliteException exception)
            {
                TryRollback(transaction);
                throw new PersistenceException("SQLite write transaction failed and was rolled back.", exception);
            }
            catch
            {
                TryRollback(transaction);
                throw;
            }
        }
        finally
        {
            _writeGate.Release();
        }
    }

    public async ValueTask<T> ExecuteAsync<T>(
        Func<IUnitOfWorkContext, CancellationToken, ValueTask<T>> work,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(work);

        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var connection = _database.OpenWriteConnection();
            using var transaction = connection.BeginTransaction(deferred: false);
            var context = new SqliteUnitOfWorkContext(connection, transaction);
            try
            {
                var result = await work(context, cancellationToken).ConfigureAwait(false);
                transaction.Commit();
                return result;
            }
            catch (SqliteException exception)
            {
                TryRollback(transaction);
                throw new PersistenceException("SQLite write transaction failed and was rolled back.", exception);
            }
            catch
            {
                TryRollback(transaction);
                throw;
            }
        }
        finally
        {
            _writeGate.Release();
        }
    }

    public async ValueTask<T> ReadAsync<T>(
        Func<IUnitOfWorkContext, CancellationToken, ValueTask<T>> work,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(work);

        try
        {
            using var connection = _database.OpenReadConnection();
            using var transaction = connection.BeginTransaction(deferred: true);
            var context = new SqliteUnitOfWorkContext(connection, transaction);
            return await work(context, cancellationToken).ConfigureAwait(false);
        }
        catch (SqliteException exception)
        {
            throw new PersistenceException("SQLite read transaction failed.", exception);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _writeGate.Dispose();
    }

    private static void TryRollback(SqliteTransaction transaction)
    {
        try
        {
            transaction.Rollback();
        }
        catch (InvalidOperationException)
        {
            // The transaction was already completed by SQLite; disposal still releases resources.
        }
    }
}
