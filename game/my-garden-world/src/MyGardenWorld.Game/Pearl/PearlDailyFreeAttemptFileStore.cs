using System.Text;
using MyGardenWorld.Rules.Pearl;

namespace MyGardenWorld.Game.Pearl;

public enum PearlDailyFreeAttemptFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record PearlDailyFreeAttemptFileRead(PearlDailyFreeAttemptFileStatus Status, PearlDailyFreeAttemptLedger? Ledger, string? Error);

/// <summary>
/// Explicit-path atomic file storage for the pure pearl daily-free attempt ledger. Never sends a request,
/// observes a receipt or advances a phase on its own; Read and Write never acquire a lease automatically.
/// </summary>
public sealed class PearlDailyFreeAttemptFileStore
{
    private readonly string _path;
    private readonly object _gate = new();

    public PearlDailyFreeAttemptFileStore(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit pearl daily-free attempt path is required.", nameof(path));
        _path = Path.GetFullPath(path);
    }

    public string FullPath => _path;

    public PearlDailyFreeAttemptFileRead Read()
    {
        lock (_gate)
        {
            try
            {
                var json = File.ReadAllText(_path, Encoding.UTF8);
                if (!PearlDailyFreeAttemptCodec.TryDeserialize(json, out var ledger, out var error))
                    return new(PearlDailyFreeAttemptFileStatus.Invalid, null, error);
                return new(PearlDailyFreeAttemptFileStatus.Valid, ledger, null);
            }

            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            { return new(PearlDailyFreeAttemptFileStatus.Missing, null, null); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { return new(PearlDailyFreeAttemptFileStatus.Invalid, null, "pearl-daily-free-attempt-file-read-failed"); }
        }
    }

    public bool Write(PearlDailyFreeAttemptLedger? ledger)
    {
        lock (_gate)
        {
            if (Directory.Exists(_path)) return false;
            try
            {
                var json = PearlDailyFreeAttemptCodec.Serialize(ledger);
                var directory = Path.GetDirectoryName(_path);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                var tempPath = _path + ".tmp-" + Guid.NewGuid().ToString("N");
                using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
                {
                    stream.Write(new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(json));
                    stream.Flush(flushToDisk: true);
                }
                File.Move(tempPath, _path, overwrite: true);
                if (!string.Equals(File.ReadAllText(_path, Encoding.UTF8), json, StringComparison.Ordinal)) return false;
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
            { return false; }
        }
    }

    /// <summary>Cooperative exclusive lease via a sibling .lock file; null when another lease is held or unavailable.</summary>
    public PearlDailyFreeAttemptFileLease? TryAcquireExclusiveLease(out string? error)
    {
        error = null;
        lock (_gate)
        {
            try
            {
                var directory = Path.GetDirectoryName(_path);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                var stream = new FileStream(_path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                return new PearlDailyFreeAttemptFileLease(stream);
            }
            catch (IOException)
            { error = "pearl-daily-free-attempt-file-lock-busy"; return null; }
            catch (Exception ex) when (ex is UnauthorizedAccessException or ArgumentException)
            { error = "pearl-daily-free-attempt-file-lock-unavailable"; return null; }
        }
    }
}

public sealed class PearlDailyFreeAttemptFileLease : IDisposable
{
    private FileStream? _stream;
    internal PearlDailyFreeAttemptFileLease(FileStream stream) => _stream = stream;
    public void Dispose() => Interlocked.Exchange(ref _stream, null)?.Dispose();
}
