using System.Text;
using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Game.CyclicStory;

public enum CyclicStoryAttemptFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record CyclicStoryAttemptFileRead(
    CyclicStoryAttemptFileStatus Status,
    CyclicStoryAttemptLedger? Ledger,
    string? Error);

/// <summary>
/// Explicit-path file storage for the pure cyclic-story attempt ledger. Never enters an activity, sends a request,
/// observes a receipt, advances a phase, changes a trusted period or removes terminal entries. Optional leases
/// are cooperative only; Read and Write never acquire one automatically.
/// </summary>
public sealed class CyclicStoryAttemptFileStore
{
    private readonly string _path;
    private readonly object _gate = new();

    public CyclicStoryAttemptFileStore(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit cyclic-story attempt path is required.", nameof(path));
        _path = Path.GetFullPath(path);
    }

    public string FullPath => _path;

    public CyclicStoryAttemptFileRead Read()
    {
        lock (_gate)
        {
            try
            {
                var text = File.ReadAllText(_path, Encoding.UTF8);
                return CyclicStoryAttemptCodec.TryDeserialize(text, out var ledger, out var error)
                    ? new(CyclicStoryAttemptFileStatus.Valid, ledger, null)
                    : new(CyclicStoryAttemptFileStatus.Invalid, null, error ?? "cyclic-story-attempt-file-invalid");
            }

            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            { return new(CyclicStoryAttemptFileStatus.Missing, null, null); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { return new(CyclicStoryAttemptFileStatus.Invalid, null, "cyclic-story-attempt-file-read-failed"); }
        }
    }

    public void Write(CyclicStoryAttemptLedger ledger)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        var json = CyclicStoryAttemptCodec.Serialize(ledger);
        lock (_gate)
        {
            if (Directory.Exists(_path)) throw new IOException("Write target path is a directory.");
            var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Cyclic-story attempt path has no parent directory.");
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

    public CyclicStoryAttemptFileLease? TryAcquireExclusiveLease(out string? error)
    {
        lock (_gate)
        {
            FileStream? stream = null;
            try
            {
                var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Cyclic-story attempt path has no parent directory.");
                Directory.CreateDirectory(directory);
                stream = new FileStream(_path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
                error = null; return new CyclicStoryAttemptFileLease(stream);
            }
            catch (IOException) { stream?.Dispose(); error = "cyclic-story-attempt-file-lock-busy"; return null; }
            catch (UnauthorizedAccessException) { stream?.Dispose(); error = "cyclic-story-attempt-file-lock-unavailable"; return null; }
        }
    }
}

/// <summary>One optional exclusive sibling lock for cooperating callers. Dispose releases it; no waiting or force.</summary>
public sealed class CyclicStoryAttemptFileLease : IDisposable
{
    private FileStream? _stream;
    internal CyclicStoryAttemptFileLease(FileStream stream) => _stream = stream;
    public void Dispose() => Interlocked.Exchange(ref _stream, null)?.Dispose();
}
