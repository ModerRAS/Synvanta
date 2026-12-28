using System.Text;
using MyGardenWorld.Rules.FlowerRack;

namespace MyGardenWorld.Game.FlowerRack;

public enum FlowerRackMakeAttemptFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record FlowerRackMakeAttemptFileRead(FlowerRackMakeAttemptFileStatus Status, FlowerRackMakeAttemptLedger? Ledger, string? Error);

/// <summary>
/// Explicit-path atomic file storage for the pure flower-rack make attempt ledger. Never sends a request,
/// observes a receipt or advances a phase on its own; Read and Write never acquire a lease automatically.
/// </summary>
public sealed class FlowerRackMakeAttemptFileStore
{
    private readonly string _path;
    private readonly object _gate = new();

    public FlowerRackMakeAttemptFileStore(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit flower-rack make attempt path is required.", nameof(path));
        _path = Path.GetFullPath(path);
    }

    public string FullPath => _path;

    public FlowerRackMakeAttemptFileRead Read()
    {
        lock (_gate)
        {
            try
            {
                var text = File.ReadAllText(_path, Encoding.UTF8);
                return FlowerRackMakeAttemptCodec.TryDeserialize(text, out var ledger, out var error)
                    ? new(FlowerRackMakeAttemptFileStatus.Valid, ledger, null)
                    : new(FlowerRackMakeAttemptFileStatus.Invalid, null, error ?? "flower-rack-make-attempt-file-invalid");
            }

            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            { return new(FlowerRackMakeAttemptFileStatus.Missing, null, null); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { return new(FlowerRackMakeAttemptFileStatus.Invalid, null, "flower-rack-make-attempt-file-read-failed"); }
        }
    }

    public void Write(FlowerRackMakeAttemptLedger ledger)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        var json = FlowerRackMakeAttemptCodec.Serialize(ledger);
        lock (_gate)
        {
            if (Directory.Exists(_path)) throw new IOException("Write target path is a directory.");
            var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Flower-rack make attempt path has no parent directory.");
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

    public FlowerRackMakeAttemptFileLease? TryAcquireExclusiveLease(out string? error)
    {
        lock (_gate)
        {
            FileStream? stream = null;
            try
            {
                var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Flower-rack make attempt path has no parent directory.");
                Directory.CreateDirectory(directory);
                stream = new FileStream(_path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
                error = null; return new FlowerRackMakeAttemptFileLease(stream);
            }
            catch (IOException) { stream?.Dispose(); error = "flower-rack-make-attempt-file-lock-busy"; return null; }
            catch (UnauthorizedAccessException) { stream?.Dispose(); error = "flower-rack-make-attempt-file-lock-unavailable"; return null; }
        }
    }
}

/// <summary>One optional exclusive sibling lock for cooperating callers. Dispose releases it; no waiting or force.</summary>
public sealed class FlowerRackMakeAttemptFileLease : IDisposable
{
    private FileStream? _stream;
    internal FlowerRackMakeAttemptFileLease(FileStream stream) => _stream = stream;
    public void Dispose() => Interlocked.Exchange(ref _stream, null)?.Dispose();
}