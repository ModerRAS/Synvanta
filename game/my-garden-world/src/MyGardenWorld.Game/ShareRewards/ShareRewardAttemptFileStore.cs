using System.Text;
using MyGardenWorld.Rules.ShareRewards;

namespace MyGardenWorld.Game.ShareRewards;

public enum ShareRewardAttemptFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record ShareRewardAttemptFileRead(ShareRewardAttemptFileStatus Status, ShareRewardAttemptLedger? State, string? Error);

/// <summary>
/// Explicit-path JSON storage for pure share-attempt state. It neither dispatches share requests nor calls SDKs.
/// Optional leases only protect cooperating callers; Write itself does not acquire one, but flushes to disk before replacing the target.
/// </summary>
public sealed class ShareRewardAttemptFileStore
{
    private readonly string _path;
    private readonly object _gate = new();

    public ShareRewardAttemptFileStore(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit attempt-ledger path is required.", nameof(path));
        _path = Path.GetFullPath(path);
    }

    public string FullPath => _path;

    public ShareRewardAttemptFileRead Read()
    {
        lock (_gate)
        {
            try
            {
                var text = File.ReadAllText(_path, Encoding.UTF8);
                return ShareRewardAttemptCodec.TryDeserialize(text, out var state, out var error)
                    ? new(ShareRewardAttemptFileStatus.Valid, state, null)
                    : new(ShareRewardAttemptFileStatus.Invalid, null, error ?? "share-attempt-file-invalid");
            }

            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            { return new(ShareRewardAttemptFileStatus.Missing, null, null); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new(ShareRewardAttemptFileStatus.Invalid, null, "share-attempt-file-read-failed");
            }
        }
    }

    public void Write(ShareRewardAttemptLedger state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var json = ShareRewardAttemptCodec.Serialize(state);
        lock (_gate)
        {
            if (Directory.Exists(_path)) throw new IOException("Write target path is a directory.");
            var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Attempt-ledger path has no parent directory.");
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

    public ShareRewardAttemptFileLease? TryAcquireExclusiveLease(out string? error)
    {
        lock (_gate)
        {
            FileStream? stream = null;
            try
            {
                var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Attempt-ledger path has no parent directory.");
                Directory.CreateDirectory(directory);
                stream = new FileStream(_path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
                error = null;
                return new ShareRewardAttemptFileLease(stream);
            }
            catch (IOException) { stream?.Dispose(); error = "share-attempt-ledger-lock-busy"; return null; }
            catch (UnauthorizedAccessException) { stream?.Dispose(); error = "share-attempt-ledger-lock-unavailable"; return null; }
        }
    }
}

/// <summary>One optional OS exclusive sibling lock handle. Dispose releases it; no waiting or stale takeover.</summary>
public sealed class ShareRewardAttemptFileLease : IDisposable
{
    private FileStream? _stream;
    internal ShareRewardAttemptFileLease(FileStream stream) => _stream = stream;
    public void Dispose() => Interlocked.Exchange(ref _stream, null)?.Dispose();
}
