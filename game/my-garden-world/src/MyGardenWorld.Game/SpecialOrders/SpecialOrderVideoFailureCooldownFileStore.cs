using System.Collections.Immutable;
using MyGardenWorld.Rules.SpecialOrders;
using MyGardenWorld.Game.LedgerStorage;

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
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit special-order video cooldown path is required.");
        _path = Path.GetFullPath(path);
    }

    public string FullPath => _path;

    public SpecialOrderVideoFailureCooldownFileRead Read()
    {
        lock (_gate)
        {
            switch (LedgerFileStoreEngine.TryReadText(_path, out var text))
            {
                case LedgerFileReadKind.Missing: return new(SpecialOrderVideoFailureCooldownFileStatus.Missing, null, null);
                case LedgerFileReadKind.Invalid: return new(SpecialOrderVideoFailureCooldownFileStatus.Invalid, null, "special-video-cooldown-file-read-failed");
                default:
                    return SpecialOrderVideoFailureCooldownCodec.TryDeserialize(text!, out var Failures, out var error)
                        ? new(SpecialOrderVideoFailureCooldownFileStatus.Valid, Failures, null)
                        : new(SpecialOrderVideoFailureCooldownFileStatus.Invalid, null, error ?? "special-video-cooldown-file-invalid");
            }
        }
    }

    public void Write(ImmutableDictionary<SpecialOrderVideoCooldownKey, long> failures)
    {
        ArgumentNullException.ThrowIfNull(failures);
        var json = SpecialOrderVideoFailureCooldownCodec.Serialize(failures);
        lock (_gate)
        {
            if (Directory.Exists(_path)) throw new IOException("Write target path is a directory.");
            if (!LedgerFileStoreEngine.TryWriteTextAtomic(_path, json)) throw new IOException("Write failed.");
        }
    }

    public SpecialOrderVideoFailureCooldownFileLease? TryAcquireExclusiveLease(out string? error)
    {
        lock (_gate)
        {
            var stream = LedgerFileStoreEngine.TryAcquireExclusiveLock(_path, "special-video-cooldown-file", out error);
            return stream is null ? null : new SpecialOrderVideoFailureCooldownFileLease(stream);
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
