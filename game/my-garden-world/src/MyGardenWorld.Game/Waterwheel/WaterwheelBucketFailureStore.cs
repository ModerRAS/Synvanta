using System.Collections.Immutable;
using System.Text;
using MyGardenWorld.Rules.GardenWater;

namespace MyGardenWorld.Game.Waterwheel;

public enum WaterwheelBucketFailureFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record WaterwheelBucketFailureFileRead(WaterwheelBucketFailureFileStatus Status, ImmutableArray<WaterwheelBucketFailureState> Entries, string? Error);

/// <summary>Explicit-path atomic file storage for waterwheel bucket failure states. Read and Write never
/// record failures, evaluate backoff or dispatch receives.</summary>
public sealed class WaterwheelBucketFailureStore
{
    private readonly string _path;
    private readonly object _gate = new();

    public WaterwheelBucketFailureStore(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit waterwheel failure path is required.", nameof(path));
        _path = Path.GetFullPath(path);
    }

    public string FullPath => _path;

    public WaterwheelBucketFailureFileRead Read()
    {
        lock (_gate)
        {
            if (Directory.Exists(_path)) return new(WaterwheelBucketFailureFileStatus.Invalid, default, "waterwheel-failure-file-read-failed");
            if (!File.Exists(_path)) return new(WaterwheelBucketFailureFileStatus.Missing, ImmutableArray<WaterwheelBucketFailureState>.Empty, null);
            try
            {
                var text = File.ReadAllText(_path, Encoding.UTF8);
                return WaterwheelBucketFailureCodec.TryDeserialize(text, out var entries, out var error)
                    ? new(WaterwheelBucketFailureFileStatus.Valid, entries, null)
                    : new(WaterwheelBucketFailureFileStatus.Invalid, default, error ?? "waterwheel-failure-file-invalid");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { return new(WaterwheelBucketFailureFileStatus.Invalid, default, "waterwheel-failure-file-read-failed"); }
        }
    }

    public void Write(ImmutableArray<WaterwheelBucketFailureState> entries)
    {
        if (entries.IsDefault) throw new ArgumentException("Entries array must be initialized.", nameof(entries));
        var json = WaterwheelBucketFailureCodec.Serialize(entries);
        lock (_gate)
        {
            var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Waterwheel failure path has no parent directory.");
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
            }
            finally
            {
                try { if (File.Exists(temporary)) File.Delete(temporary); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    public WaterwheelBucketFailureFileLease? TryAcquireExclusiveLease(out string? error)
    {
        lock (_gate)
        {
            FileStream? stream = null;
            try
            {
                var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Waterwheel failure path has no parent directory.");
                Directory.CreateDirectory(directory);
                stream = new FileStream(_path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
                error = null;
                return new WaterwheelBucketFailureFileLease(stream);
            }
            catch (IOException) { stream?.Dispose(); error = "waterwheel-failure-ledger-lock-busy"; return null; }
            catch (UnauthorizedAccessException) { stream?.Dispose(); error = "waterwheel-failure-ledger-lock-unavailable"; return null; }
        }
    }
}

/// <summary>One optional OS exclusive sibling lock handle. Dispose releases it; no waiting or stale takeover.</summary>
public sealed class WaterwheelBucketFailureFileLease : IDisposable
{
    private FileStream? _stream;
    internal WaterwheelBucketFailureFileLease(FileStream stream) => _stream = stream;
    public void Dispose() => Interlocked.Exchange(ref _stream, null)?.Dispose();
}