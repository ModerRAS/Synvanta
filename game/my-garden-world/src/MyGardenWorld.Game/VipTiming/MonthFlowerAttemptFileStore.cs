using System.Text;
using MyGardenWorld.Rules.VipTiming;

namespace MyGardenWorld.Game.VipTiming;

public enum MonthFlowerAttemptFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record MonthFlowerAttemptFileRead(MonthFlowerAttemptFileStatus Status, MonthFlowerAttemptState? State, string? Error);

/// <summary>
/// Explicit-path JSON storage for pure month-flower attempt state. It does not send purchases, infer outcomes or
/// dispatch changes. Optional leases only protect cooperating callers; Write does not acquire one and there is no fsync.
/// </summary>
public sealed class MonthFlowerAttemptFileStore
{
    private readonly string _path;
    private readonly object _gate = new();

    public MonthFlowerAttemptFileStore(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit month-flower attempt path is required.", nameof(path));
        _path = Path.GetFullPath(path);
    }

    public string FullPath => _path;

    public MonthFlowerAttemptFileRead Read()
    {
        lock (_gate)
        {
            try
            {
                var text = File.ReadAllText(_path, Encoding.UTF8);
                return MonthFlowerAttemptCodec.TryDeserialize(text, out var state, out var error)
                    ? new(MonthFlowerAttemptFileStatus.Valid, state, null)
                    : new(MonthFlowerAttemptFileStatus.Invalid, null, error ?? "month-flower-attempt-file-invalid");
            }

            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            { return new(MonthFlowerAttemptFileStatus.Missing, null, null); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new(MonthFlowerAttemptFileStatus.Invalid, null, "month-flower-attempt-file-read-failed");
            }
        }
    }

    public void Write(MonthFlowerAttemptState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var json = MonthFlowerAttemptCodec.Serialize(state);
        lock (_gate)
        {
            if (Directory.Exists(_path)) throw new IOException("Write target path is a directory.");
            var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Month-flower attempt path has no parent directory.");
            Directory.CreateDirectory(directory);
            var temporary = Path.Combine(directory, "." + Path.GetFileName(_path) + "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
                {
                    stream.Write(new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(json));
                    stream.Flush(flushToDisk: true);
                }
                File.Move(temporary, _path, overwrite: true);
                if (!string.Equals(File.ReadAllText(_path, Encoding.UTF8), json, StringComparison.Ordinal)) throw new InvalidOperationException("Write verification failed.");
            }
            finally
            {
                try { if (File.Exists(temporary)) File.Delete(temporary); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    public MonthFlowerAttemptFileLease? TryAcquireExclusiveLease(out string? error)
    {
        lock (_gate)
        {
            FileStream? stream = null;
            try
            {
                var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Month-flower attempt path has no parent directory.");
                Directory.CreateDirectory(directory);
                stream = new FileStream(_path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
                error = null;
                return new MonthFlowerAttemptFileLease(stream);
            }
            catch (IOException) { stream?.Dispose(); error = "month-flower-attempt-lock-busy"; return null; }
            catch (UnauthorizedAccessException) { stream?.Dispose(); error = "month-flower-attempt-lock-unavailable"; return null; }
        }
    }
}

/// <summary>One optional OS exclusive sibling lock handle. Dispose releases it; no waiting or stale takeover.</summary>
public sealed class MonthFlowerAttemptFileLease : IDisposable
{
    private FileStream? _stream;
    internal MonthFlowerAttemptFileLease(FileStream stream) => _stream = stream;
    public void Dispose() => Interlocked.Exchange(ref _stream, null)?.Dispose();
}
