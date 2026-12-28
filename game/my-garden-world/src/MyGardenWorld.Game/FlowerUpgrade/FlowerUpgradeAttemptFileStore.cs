using System.Text;
using MyGardenWorld.Rules.FlowerUpgrade;

namespace MyGardenWorld.Game.FlowerUpgrade;

public enum FlowerUpgradeAttemptFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record FlowerUpgradeAttemptFileRead(FlowerUpgradeAttemptFileStatus Status, FlowerUpgradeAttempt? Attempt, string? Error);

/// <summary>Explicit-path atomic file storage for the flower upgrade attempt. Read and Write never
/// create, dispatch or observe attempts.</summary>
public sealed class FlowerUpgradeAttemptFileStore
{
    private readonly string _path;
    private readonly object _gate = new();

    public FlowerUpgradeAttemptFileStore(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit flower upgrade attempt path is required.", nameof(path));
        _path = Path.GetFullPath(path);
    }

    public string FullPath => _path;

    public FlowerUpgradeAttemptFileRead Read()
    {
        lock (_gate)
        {
            try
            {
                var text = File.ReadAllText(_path, Encoding.UTF8);
                return FlowerUpgradeAttemptCodec.TryDeserialize(text, out var attempt, out var error)
                    ? new(FlowerUpgradeAttemptFileStatus.Valid, attempt, null)
                    : new(FlowerUpgradeAttemptFileStatus.Invalid, null, error ?? "flower-upgrade-attempt-file-invalid");
            }

            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            { return new(FlowerUpgradeAttemptFileStatus.Missing, null, null); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { return new(FlowerUpgradeAttemptFileStatus.Invalid, null, "flower-upgrade-attempt-file-read-failed"); }
        }
    }

    public void Write(FlowerUpgradeAttempt? attempt)
    {
        var json = FlowerUpgradeAttemptCodec.Serialize(attempt);
        lock (_gate)
        {
            if (Directory.Exists(_path)) throw new IOException("Write target path is a directory.");
            var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Flower upgrade attempt path has no parent directory.");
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

    public FlowerUpgradeAttemptFileLease? TryAcquireExclusiveLease(out string? error)
    {
        lock (_gate)
        {
            FileStream? stream = null;
            try
            {
                var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Flower upgrade attempt path has no parent directory.");
                Directory.CreateDirectory(directory);
                stream = new FileStream(_path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
                error = null;
                return new FlowerUpgradeAttemptFileLease(stream);
            }
            catch (IOException) { stream?.Dispose(); error = "flower-upgrade-attempt-ledger-lock-busy"; return null; }
            catch (UnauthorizedAccessException) { stream?.Dispose(); error = "flower-upgrade-attempt-ledger-lock-unavailable"; return null; }
        }
    }
}

/// <summary>One optional OS exclusive sibling lock handle. Dispose releases it; no waiting or stale takeover.</summary>
public sealed class FlowerUpgradeAttemptFileLease : IDisposable
{
    private FileStream? _stream;
    internal FlowerUpgradeAttemptFileLease(FileStream stream) => _stream = stream;
    public void Dispose() => Interlocked.Exchange(ref _stream, null)?.Dispose();
}