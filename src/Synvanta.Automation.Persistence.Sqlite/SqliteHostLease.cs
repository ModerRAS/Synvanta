namespace Synvanta.Automation.Persistence.Sqlite;

/// <summary>Raised when another Synvanta host already owns the database lock file.</summary>
public sealed class HostLeaseUnavailableException : IOException
{
    public HostLeaseUnavailableException(string lockPath, Exception innerException)
        : base($"Another Synvanta host already holds the exclusive database lease '{lockPath}'.", innerException)
    {
        LockPath = lockPath;
    }

    public string LockPath { get; }
}

/// <summary>Process ownership guard: exclusive FileShare.None handle on &lt;db&gt;.host.lock, acquired before opening SQLite.</summary>
public sealed class SqliteHostLease : IDisposable
{
    private FileStream? _stream;

    private SqliteHostLease(string lockPath, FileStream stream)
    {
        LockPath = lockPath;
        _stream = stream;
    }

    public string LockPath { get; }

    public static SqliteHostLease Acquire(string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        var fullPath = Path.GetFullPath(databasePath);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var lockPath = fullPath + ".host.lock";
        try
        {
            var stream = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.WriteThrough);
            return new SqliteHostLease(lockPath, stream);
        }
        catch (IOException exception)
        {
            throw new HostLeaseUnavailableException(lockPath, exception);
        }
    }

    public void Dispose()
    {
        Interlocked.Exchange(ref _stream, null)?.Dispose();
    }
}
