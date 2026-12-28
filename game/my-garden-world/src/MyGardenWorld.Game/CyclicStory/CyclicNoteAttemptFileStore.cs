using System.Text;
using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Game.CyclicStory;

public enum CyclicNoteAttemptFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record CyclicNoteAttemptFileRead(
    CyclicNoteAttemptFileStatus Status,
    CyclicNoteAttemptLedger? Ledger,
    string? Error);

/// <summary>
/// Explicit-path storage for the pure cyclic-note reward attempt ledger. Never enters an activity, interprets
/// recvMap, performs natural completion, advances a phase, changes a period or removes terminal entries.
/// Optional leases are cooperative only; Read and Write never acquire one automatically.
/// </summary>
public sealed class CyclicNoteAttemptFileStore
{
    private readonly string _path;
    private readonly object _gate = new();

    public CyclicNoteAttemptFileStore(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit cyclic-note attempt path is required.", nameof(path));
        _path = Path.GetFullPath(path);
    }

    public string FullPath => _path;

    public CyclicNoteAttemptFileRead Read()
    {
        lock (_gate)
        {
            try
            {
                var text = File.ReadAllText(_path, Encoding.UTF8);
                return CyclicNoteAttemptCodec.TryDeserialize(text, out var ledger, out var error)
                    ? new(CyclicNoteAttemptFileStatus.Valid, ledger, null)
                    : new(CyclicNoteAttemptFileStatus.Invalid, null, error ?? "cyclic-note-attempt-file-invalid");
            }

            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            { return new(CyclicNoteAttemptFileStatus.Missing, null, null); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { return new(CyclicNoteAttemptFileStatus.Invalid, null, "cyclic-note-attempt-file-read-failed"); }
        }
    }

    public void Write(CyclicNoteAttemptLedger ledger)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        var json = CyclicNoteAttemptCodec.Serialize(ledger);
        lock (_gate)
        {
            if (Directory.Exists(_path)) throw new IOException("Write target path is a directory.");
            var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Cyclic-note attempt path has no parent directory.");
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

    public CyclicNoteAttemptFileLease? TryAcquireExclusiveLease(out string? error)
    {
        lock (_gate)
        {
            FileStream? stream = null;
            try
            {
                var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Cyclic-note attempt path has no parent directory.");
                Directory.CreateDirectory(directory);
                stream = new FileStream(_path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
                error = null; return new CyclicNoteAttemptFileLease(stream);
            }
            catch (IOException) { stream?.Dispose(); error = "cyclic-note-attempt-file-lock-busy"; return null; }
            catch (UnauthorizedAccessException) { stream?.Dispose(); error = "cyclic-note-attempt-file-lock-unavailable"; return null; }
        }
    }
}

/// <summary>One optional exclusive sibling lock for cooperating callers. Dispose releases it; no waiting or force.</summary>
public sealed class CyclicNoteAttemptFileLease : IDisposable
{
    private FileStream? _stream;
    internal CyclicNoteAttemptFileLease(FileStream stream) => _stream = stream;
    public void Dispose() => Interlocked.Exchange(ref _stream, null)?.Dispose();
}
