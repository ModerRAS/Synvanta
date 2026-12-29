using System.Text;
using MyGardenWorld.Rules.GardenWater;

namespace MyGardenWorld.Game.GardenWater;

public enum FreeWaterAttemptFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record FreeWaterAttemptFileRead(FreeWaterAttemptFileStatus Status, FreeWaterAttemptLedger? Ledger, string? Error);

/// <summary>
/// Explicit-path atomic file storage for the pure free-water attempt ledger. Never sends a request,
/// observes a receipt or advances a phase on its own; Read and Write never acquire a lease automatically.
/// </summary>
public sealed class FreeWaterAttemptFileStore
{
    private readonly string _path;
    private readonly object _gate = new();

    public FreeWaterAttemptFileStore(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit free-water attempt path is required.", nameof(path));
        _path = Path.GetFullPath(path);
    }

    public string FullPath => _path;

    public FreeWaterAttemptFileRead Read()
    {
        lock (_gate)
        {
            try
            {
                var json = File.ReadAllText(_path, Encoding.UTF8);
                return FreeWaterAttemptCodec.TryDeserialize(json, out var ledger, out var error)
                    ? new(FreeWaterAttemptFileStatus.Valid, ledger, null)
                    : new(FreeWaterAttemptFileStatus.Invalid, null, error ?? "free-water-attempt-file-read-failed");
            }

            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            { return new(FreeWaterAttemptFileStatus.Missing, null, null); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            { return new(FreeWaterAttemptFileStatus.Invalid, null, "free-water-attempt-file-read-failed"); }
        }
    }

    public bool Write(FreeWaterAttemptLedger? ledger)
    {
        lock (_gate)
        {
            if (Directory.Exists(_path)) return false;
            try
            {
                var json = FreeWaterAttemptCodec.Serialize(ledger);
                var directory = Path.GetDirectoryName(_path);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                var temp = _path + ".tmp-" + Guid.NewGuid().ToString("N");
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
                {
                    stream.Write(new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(json));
                    stream.Flush(flushToDisk: true);
                }
                File.Move(temp, _path, overwrite: true);
                if (!string.Equals(File.ReadAllText(_path, Encoding.UTF8), json, StringComparison.Ordinal)) return false;
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
            { return false; }
        }
    }

    public FreeWaterAttemptFileLease? TryAcquireExclusiveLease(out string? error)
    {
        error = null;
        try
        {
            var directory = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            var stream = new FileStream(_path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            return new FreeWaterAttemptFileLease(stream);
        }
        catch (IOException)
        { error = "free-water-attempt-file-lock-busy"; return null; }
        catch (Exception ex) when (ex is UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        { error = "free-water-attempt-file-lock-unavailable"; return null; }
    }
}

public sealed class FreeWaterAttemptFileLease : IDisposable
{
    private FileStream? _stream;
    internal FreeWaterAttemptFileLease(FileStream stream) => _stream = stream;
    public void Dispose() => Interlocked.Exchange(ref _stream, null)?.Dispose();
}
