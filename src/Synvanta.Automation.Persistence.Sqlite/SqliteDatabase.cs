using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Synvanta.Automation.Persistence.Sqlite;

/// <summary>Owns SQLite connection strings, per-connection pragmas, and forward-only migrations.</summary>
public sealed class SqliteDatabase
{
    private const string ScopeId = "default";
    private readonly string _readConnectionString;
    private readonly string _writeConnectionString;

    public SqliteDatabase(string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        if (string.Equals(databasePath, ":memory:", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Use a real database file; in-memory SQLite is not a supported persistence mode.", nameof(databasePath));
        }

        DatabasePath = Path.GetFullPath(databasePath);
        _writeConnectionString = new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            ForeignKeys = true,
            DefaultTimeout = 5,
        }.ToString();
        _readConnectionString = new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Mode = SqliteOpenMode.ReadOnly,
            ForeignKeys = true,
            DefaultTimeout = 5,
        }.ToString();
    }

    public string DatabasePath { get; }

    public void EnsureCreated()
    {
        var directory = Path.GetDirectoryName(DatabasePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        using var connection = OpenWriteConnection();
        using (var wal = connection.CreateCommand())
        {
            wal.CommandText = "PRAGMA journal_mode = WAL;";
            _ = wal.ExecuteScalar();
        }

        // A forward migration may rebuild a table that other tables reference (Phase 5 rebuilds actions
        // to correct its dispatch CHECK). SQLite ignores foreign_keys changes inside a transaction, so
        // migration work runs with enforcement off and must pass foreign_key_check before COMMIT.
        using (var migrationPragmas = connection.CreateCommand())
        {
            migrationPragmas.CommandText = "PRAGMA foreign_keys = OFF;";
            _ = migrationPragmas.ExecuteNonQuery();
        }

        try
        {
        using var transaction = connection.BeginTransaction(deferred: false);
        using (var createMigrations = connection.CreateCommand())
        {
            createMigrations.Transaction = transaction;
            createMigrations.CommandText = """
                CREATE TABLE IF NOT EXISTS schema_migrations (
                    version INTEGER PRIMARY KEY,
                    name TEXT NOT NULL,
                    applied_at TEXT NOT NULL
                );
                """;
            _ = createMigrations.ExecuteNonQuery();
        }

        var appliedVersions = new HashSet<int>();
        using (var read = connection.CreateCommand())
        {
            read.Transaction = transaction;
            read.CommandText = "SELECT version FROM schema_migrations ORDER BY version;";
            using var reader = read.ExecuteReader();
            while (reader.Read())
            {
                appliedVersions.Add(reader.GetInt32(0));
            }
        }

        foreach (var migration in MigrationCatalog.All.OrderBy(static item => item.Version))
        {
            if (!appliedVersions.Contains(migration.Version))
            {
                using var apply = connection.CreateCommand();
                apply.Transaction = transaction;
                apply.CommandText = migration.Sql;
                _ = apply.ExecuteNonQuery();

                using var record = connection.CreateCommand();
                record.Transaction = transaction;
                record.CommandText = "INSERT INTO schema_migrations (version, name, applied_at) VALUES ($version, $name, $appliedAt);";
                record.Parameters.AddWithValue("$version", migration.Version);
                record.Parameters.AddWithValue("$name", migration.Name);
                record.Parameters.AddWithValue("$appliedAt", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
                _ = record.ExecuteNonQuery();
            }
        }

        using (var integrity = connection.CreateCommand())
        {
            integrity.Transaction = transaction;
            integrity.CommandText = "PRAGMA integrity_check;";
            var result = Convert.ToString(integrity.ExecuteScalar(), CultureInfo.InvariantCulture);
            if (!string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"SQLite integrity_check failed: {result}");
            }
        }

        using (var foreignKeys = connection.CreateCommand())
        {
            foreignKeys.Transaction = transaction;
            foreignKeys.CommandText = "PRAGMA foreign_key_check;";
            using var reader = foreignKeys.ExecuteReader();
            if (reader.Read())
            {
                throw new InvalidOperationException(
                    $"SQLite foreign_key_check failed after migration: {reader.GetString(0)} rowid={reader.GetValue(1)} parent={reader.GetString(2)}.");
            }
        }

        transaction.Commit();
        }
        finally
        {
            using var restore = connection.CreateCommand();
            restore.CommandText = "PRAGMA foreign_keys = ON;";
            _ = restore.ExecuteNonQuery();
        }
    }

    internal SqliteConnection OpenWriteConnection()
    {
        var connection = new SqliteConnection(_writeConnectionString);
        connection.Open();
        ConfigureConnection(connection, readOnly: false);
        return connection;
    }

    internal SqliteConnection OpenReadConnection()
    {
        var connection = new SqliteConnection(_readConnectionString);
        connection.Open();
        ConfigureConnection(connection, readOnly: true);
        return connection;
    }

    internal static string NormalizedScopeId => ScopeId;

    private static void ConfigureConnection(SqliteConnection connection, bool readOnly)
    {
        using var command = connection.CreateCommand();
        command.CommandText = readOnly
            ? "PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 5000;"
            : "PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 5000; PRAGMA synchronous = FULL;";
        _ = command.ExecuteNonQuery();
    }

    private static class MigrationCatalog
    {
        public static readonly Migration[] All = Load();

        private static Migration[] Load()
        {
            var assembly = typeof(SqliteDatabase).Assembly;
            var resources = assembly.GetManifestResourceNames()
                .Where(static name => name.EndsWith(".sql", StringComparison.Ordinal))
                .OrderBy(static name => name, StringComparer.Ordinal)
                .ToArray();
            var migrations = new List<Migration>(resources.Length);
            foreach (var resource in resources)
            {
                var markerIndex = resource.LastIndexOf(".Migrations.", StringComparison.Ordinal);
                if (markerIndex < 0)
                {
                    throw new InvalidOperationException($"Embedded migration '{resource}' is not under a Migrations namespace.");
                }

                var prefix = resource[(markerIndex + ".Migrations.".Length)..];
                var digits = new string(prefix.TakeWhile(char.IsDigit).ToArray());
                if (!int.TryParse(digits, out var version))
                {
                    throw new InvalidOperationException($"Embedded migration '{resource}' must start with a numeric version.");
                }

                using var stream = assembly.GetManifestResourceStream(resource)!;
                using var reader = new StreamReader(stream);
                migrations.Add(new Migration(version, prefix, reader.ReadToEnd()));
            }

            return migrations.OrderBy(static migration => migration.Version).ToArray();
        }
    }

    private sealed record Migration(int Version, string Name, string Sql);
}