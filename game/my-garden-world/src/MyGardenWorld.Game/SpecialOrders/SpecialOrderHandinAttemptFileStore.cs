using System.Text;
using MyGardenWorld.Rules.SpecialOrders;

namespace MyGardenWorld.Game.SpecialOrders;

public enum SpecialOrderHandinAttemptFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record SpecialOrderHandinAttemptFileRead(
    SpecialOrderHandinAttemptFileStatus Status,
    SpecialOrderHandinAttemptLedger? Ledger,
    string? Error);

/// <summary>
/// Explicit-path storage for the pure non-video hand-in attempt ledger. It never sends requests, never
/// advances a phase, never reconciles Unknown and never removes terminal entries. Leases are optional and
/// cooperative only; Read and Write do not acquire one automatically.
/// </summary>
public sealed class SpecialOrderHandinAttemptFileStore
{
    private readonly string _path;
    private readonly object _gate = new();

    public SpecialOrderHandinAttemptFileStore(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit special-order hand-in attempt path is required.", nameof(path));
        _path = Path.GetFullPath(path);
    }

    public string FullPath => _path;

    public SpecialOrderHandinAttemptFileRead Read()
    {
        lock (_gate)
        {
            try
            {
                var text = File.ReadAllText(_path, Encoding.UTF8);
                return SpecialOrderHandinAttemptCodec.TryDeserialize(text, out var ledger, out var error)
                    ? new(SpecialOrderHandinAttemptFileStatus.Valid, ledger, null)
                    : new(SpecialOrderHandinAttemptFileStatus.Invalid, null, error ?? "special-handin-attempt-file-invalid");
            }

            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            { return new(SpecialOrderHandinAttemptFileStatus.Missing, null, null); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { return new(SpecialOrderHandinAttemptFileStatus.Invalid, null, "special-handin-attempt-file-read-failed"); }
        }
    }

    public void Write(SpecialOrderHandinAttemptLedger ledger)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        var json = SpecialOrderHandinAttemptCodec.Serialize(ledger);
        lock (_gate)
        {
            if (Directory.Exists(_path)) throw new IOException("Write target path is a directory.");
            var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Special-order hand-in attempt path has no parent directory.");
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

    public SpecialOrderHandinAttemptFileLease? TryAcquireExclusiveLease(out string? error)
    {
        lock (_gate)
        {
            FileStream? stream = null;
            try
            {
                var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Special-order hand-in attempt path has no parent directory.");
                Directory.CreateDirectory(directory);
                stream = new FileStream(_path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
                error = null; return new SpecialOrderHandinAttemptFileLease(stream);
            }
            catch (IOException) { stream?.Dispose(); error = "special-handin-attempt-file-lock-busy"; return null; }
            catch (UnauthorizedAccessException) { stream?.Dispose(); error = "special-handin-attempt-file-lock-unavailable"; return null; }
        }
    }
}

/// <summary>One optional exclusive sibling lock for cooperating callers. Dispose releases it; no waiting or force.</summary>
public sealed class SpecialOrderHandinAttemptFileLease : IDisposable
{
    private FileStream? _stream;
    internal SpecialOrderHandinAttemptFileLease(FileStream stream) => _stream = stream;
    public void Dispose() => Interlocked.Exchange(ref _stream, null)?.Dispose();
}
