using System.Text;
using MyGardenWorld.Rules.GardenWater;

namespace MyGardenWorld.Game.Waterwheel;

public enum WaterwheelBucketGenerationFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record WaterwheelBucketGenerationFileRead(WaterwheelBucketGenerationFileStatus Status, WaterwheelBucketGenerationState? State, string? Error);

/// <summary>Explicit-path atomic file storage for the waterwheel bucket generation timer state. Read and
/// Write never plan generations, claim buckets or select rewards.</summary>
public sealed class WaterwheelBucketGenerationFileStore
{
    private readonly string _path;
    private readonly object _gate = new();

    public WaterwheelBucketGenerationFileStore(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit bucket generation path is required.", nameof(path));
        _path = Path.GetFullPath(path);
    }

    public string FullPath => _path;

    public WaterwheelBucketGenerationFileRead Read()
    {
        lock (_gate)
        {
            try
            {
                var text = File.ReadAllText(_path, Encoding.UTF8);
                return WaterwheelBucketGenerationCodec.TryDeserialize(text, out var state, out var error)
                    ? new(WaterwheelBucketGenerationFileStatus.Valid, state, null)
                    : new(WaterwheelBucketGenerationFileStatus.Invalid, null, error ?? "waterwheel-generation-file-invalid");
            }

            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            { return new(WaterwheelBucketGenerationFileStatus.Missing, null, null); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { return new(WaterwheelBucketGenerationFileStatus.Invalid, null, "waterwheel-generation-file-read-failed"); }
        }
    }

    public void Write(WaterwheelBucketGenerationState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var json = WaterwheelBucketGenerationCodec.Serialize(state);
        lock (_gate)
        {
            if (Directory.Exists(_path)) throw new IOException("Write target path is a directory.");
            var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Bucket generation path has no parent directory.");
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

    public WaterwheelBucketGenerationFileLease? TryAcquireExclusiveLease(out string? error)
    {
        lock (_gate)
        {
            FileStream? stream = null;
            try
            {
                var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Bucket generation path has no parent directory.");
                Directory.CreateDirectory(directory);
                stream = new FileStream(_path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
                error = null;
                return new WaterwheelBucketGenerationFileLease(stream);
            }
            catch (IOException) { stream?.Dispose(); error = "waterwheel-generation-ledger-lock-busy"; return null; }
            catch (UnauthorizedAccessException) { stream?.Dispose(); error = "waterwheel-generation-ledger-lock-unavailable"; return null; }
        }
    }
}

/// <summary>One optional OS exclusive sibling lock handle. Dispose releases it; no waiting or stale takeover.</summary>
public sealed class WaterwheelBucketGenerationFileLease : IDisposable
{
    private FileStream? _stream;
    internal WaterwheelBucketGenerationFileLease(FileStream stream) => _stream = stream;
    public void Dispose() => Interlocked.Exchange(ref _stream, null)?.Dispose();
}