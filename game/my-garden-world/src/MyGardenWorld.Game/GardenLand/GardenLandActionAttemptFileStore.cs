using System.Text;
using MyGardenWorld.Rules.GardenLand;

namespace MyGardenWorld.Game.GardenLand;

public enum GardenLandActionAttemptFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record GardenLandActionAttemptFileRead(GardenLandActionAttemptFileStatus Status, GardenLandActionAttemptLedger? Ledger, string? Error);

/// <summary>
/// Explicit-path atomic file storage for the pure garden-land action attempt ledger. Never sends a request,
/// observes a receipt or advances a phase on its own; Read and Write never acquire a lease automatically.
/// </summary>
public sealed class GardenLandActionAttemptFileStore
{
    private readonly string _path;
    private readonly object _gate = new();

    public GardenLandActionAttemptFileStore(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit garden-land action attempt path is required.", nameof(path));
        _path = Path.GetFullPath(path);
    }

    public string FullPath => _path;

    public GardenLandActionAttemptFileRead Read()
    {
        lock (_gate)
        {
            try
            {
                var text = File.ReadAllText(_path, Encoding.UTF8);
                return GardenLandActionAttemptCodec.TryDeserialize(text, out var ledger, out var error)
                    ? new(GardenLandActionAttemptFileStatus.Valid, ledger, null)
                    : new(GardenLandActionAttemptFileStatus.Invalid, null, error ?? "garden-land-action-attempt-file-invalid");
            }

            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            { return new(GardenLandActionAttemptFileStatus.Missing, null, null); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { return new(GardenLandActionAttemptFileStatus.Invalid, null, "garden-land-action-attempt-file-read-failed"); }
        }
    }

    public void Write(GardenLandActionAttemptLedger ledger)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        var json = GardenLandActionAttemptCodec.Serialize(ledger);
        lock (_gate)
        {
            if (Directory.Exists(_path)) throw new IOException("Write target path is a directory.");
            var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Garden-land action attempt path has no parent directory.");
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

    public GardenLandActionAttemptFileLease? TryAcquireExclusiveLease(out string? error)
    {
        lock (_gate)
        {
            FileStream? stream = null;
            try
            {
                var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Garden-land action attempt path has no parent directory.");
                Directory.CreateDirectory(directory);
                stream = new FileStream(_path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
                error = null; return new GardenLandActionAttemptFileLease(stream);
            }
            catch (IOException) { stream?.Dispose(); error = "garden-land-action-attempt-file-lock-busy"; return null; }
            catch (UnauthorizedAccessException) { stream?.Dispose(); error = "garden-land-action-attempt-file-lock-unavailable"; return null; }
        }
    }
}

/// <summary>One optional exclusive sibling lock for cooperating callers. Dispose releases it; no waiting or force.</summary>
public sealed class GardenLandActionAttemptFileLease : IDisposable
{
    private FileStream? _stream;
    internal GardenLandActionAttemptFileLease(FileStream stream) => _stream = stream;
    public void Dispose() => Interlocked.Exchange(ref _stream, null)?.Dispose();
}