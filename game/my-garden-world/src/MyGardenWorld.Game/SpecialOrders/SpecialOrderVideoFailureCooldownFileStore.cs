using System.Collections.Immutable;
using System.Text;
using MyGardenWorld.Rules.SpecialOrders;

namespace MyGardenWorld.Game.SpecialOrders;

public enum SpecialOrderVideoFailureCooldownFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record SpecialOrderVideoFailureCooldownFileRead(
    SpecialOrderVideoFailureCooldownFileStatus Status,
    ImmutableDictionary<SpecialOrderVideoCooldownKey, long>? Failures,
    string? Error);

/// <summary>
/// Explicit-path storage for the pure video failure cooldown dictionary. It does not observe failures or
/// clear expired entries. Optional OS leases are cooperative only; Read/Write do not acquire one automatically.
/// No video action, reward or transport uses this store.
/// </summary>
public sealed class SpecialOrderVideoFailureCooldownFileStore
{
    private readonly string _path;
    private readonly object _gate = new();

    public SpecialOrderVideoFailureCooldownFileStore(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit special-order video cooldown path is required.", nameof(path));
        _path = Path.GetFullPath(path);
    }

    public string FullPath => _path;

    public SpecialOrderVideoFailureCooldownFileRead Read()
    {
        lock (_gate)
        {
            try
            {
                var text = File.ReadAllText(_path, Encoding.UTF8);
                return SpecialOrderVideoFailureCooldownCodec.TryDeserialize(text, out var failures, out var error)
                    ? new(SpecialOrderVideoFailureCooldownFileStatus.Valid, failures, null)
                    : new(SpecialOrderVideoFailureCooldownFileStatus.Invalid, null, error ?? "special-video-cooldown-file-invalid");
            }

            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            { return new(SpecialOrderVideoFailureCooldownFileStatus.Missing, null, null); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { return new(SpecialOrderVideoFailureCooldownFileStatus.Invalid, null, "special-video-cooldown-file-read-failed"); }
        }
    }

    public void Write(ImmutableDictionary<SpecialOrderVideoCooldownKey, long> failures)
    {
        ArgumentNullException.ThrowIfNull(failures);
        var json = SpecialOrderVideoFailureCooldownCodec.Serialize(failures);
        lock (_gate)
        {
            if (Directory.Exists(_path)) throw new IOException("Write target path is a directory.");
            var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Special-order video cooldown path has no parent directory.");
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

    public SpecialOrderVideoFailureCooldownFileLease? TryAcquireExclusiveLease(out string? error)
    {
        lock (_gate)
        {
            FileStream? stream = null;
            try
            {
                var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Special-order video cooldown path has no parent directory.");
                Directory.CreateDirectory(directory);
                stream = new FileStream(_path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
                error = null; return new SpecialOrderVideoFailureCooldownFileLease(stream);
            }
            catch (IOException) { stream?.Dispose(); error = "special-video-cooldown-file-lock-busy"; return null; }
            catch (UnauthorizedAccessException) { stream?.Dispose(); error = "special-video-cooldown-file-lock-unavailable"; return null; }
        }
    }
}

/// <summary>One optional exclusive sibling lock for cooperating callers. Dispose releases it; no waiting or force.</summary>
public sealed class SpecialOrderVideoFailureCooldownFileLease : IDisposable
{
    private FileStream? _stream;
    internal SpecialOrderVideoFailureCooldownFileLease(FileStream stream) => _stream = stream;
    public void Dispose() => Interlocked.Exchange(ref _stream, null)?.Dispose();
}
