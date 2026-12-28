using System.Text;
using MyGardenWorld.Rules.Cultivation;

namespace MyGardenWorld.Game.Cultivation;

public enum CultivationAttemptFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record CultivationAttemptFileRead(CultivationAttemptFileStatus Status, CultivationAttemptState? State, string? Error);

/// <summary>
/// Explicit-path storage for one pure cultivation attempt state. It does not advance phases or send requests.
/// Optional cooperatively-held OS leases do not constrain Read/Write automatically; Write has no directory fsync.
/// </summary>
public sealed class CultivationAttemptFileStore
{
    private readonly string _path;
    private readonly object _gate = new();

    public CultivationAttemptFileStore(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit cultivation attempt path is required.", nameof(path));
        _path = Path.GetFullPath(path);
    }

    public string FullPath => _path;

    public CultivationAttemptFileRead Read()
    {
        lock (_gate)
        {
            try
            {
                var text = File.ReadAllText(_path, Encoding.UTF8);
                return CultivationAttemptCodec.TryDeserialize(text, out var state, out var error)
                    ? new(CultivationAttemptFileStatus.Valid, state, null)
                    : new(CultivationAttemptFileStatus.Invalid, null, error ?? "cultivation-attempt-file-invalid");
            }

            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            { return new(CultivationAttemptFileStatus.Missing, null, null); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { return new(CultivationAttemptFileStatus.Invalid, null, "cultivation-attempt-file-read-failed"); }
        }
    }

    public void Write(CultivationAttemptState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var json = CultivationAttemptCodec.Serialize(state);
        lock (_gate)
        {
            if (Directory.Exists(_path)) throw new IOException("Write target path is a directory.");
            var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Cultivation attempt path has no parent directory.");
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

    public CultivationAttemptFileLease? TryAcquireExclusiveLease(out string? error)
    {
        lock (_gate)
        {
            FileStream? stream = null;
            try
            {
                var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Cultivation attempt path has no parent directory.");
                Directory.CreateDirectory(directory);
                stream = new FileStream(_path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
                error = null; return new CultivationAttemptFileLease(stream);
            }
            catch (IOException) { stream?.Dispose(); error = "cultivation-attempt-lock-busy"; return null; }
            catch (UnauthorizedAccessException) { stream?.Dispose(); error = "cultivation-attempt-lock-unavailable"; return null; }
        }
    }
}

/// <summary>One optional exclusive sibling-lock handle. Dispose releases it; no waiting or stale takeover.</summary>
public sealed class CultivationAttemptFileLease : IDisposable
{
    private FileStream? _stream;
    internal CultivationAttemptFileLease(FileStream stream) => _stream = stream;
    public void Dispose() => Interlocked.Exchange(ref _stream, null)?.Dispose();
}
