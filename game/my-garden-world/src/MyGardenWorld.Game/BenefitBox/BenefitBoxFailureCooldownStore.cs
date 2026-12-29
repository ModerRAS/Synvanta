using MyGardenWorld.Rules.BenefitBox;

using MyGardenWorld.Game.LedgerStorage;

namespace MyGardenWorld.Game.BenefitBox;

public enum BenefitBoxFailureCooldownFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record BenefitBoxFailureCooldownFileRead(BenefitBoxFailureCooldownFileStatus Status, BenefitBoxFailureCooldown? Cooldown, string? Error);

/// <summary>Explicit-path atomic file storage for the benefit-box failure cooldown. Read and Write never
/// classify failures, evaluate the planner or dispatch actions.</summary>
public sealed class BenefitBoxFailureCooldownStore
{
    private readonly string _path;
    private readonly object _gate = new();

    public BenefitBoxFailureCooldownStore(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit cooldown path is required.", nameof(path));
        _path = Path.GetFullPath(path);
    }

    public string FullPath => _path;

    public BenefitBoxFailureCooldownFileRead Read()
    {
        lock (_gate)
        {
            switch (LedgerFileStoreEngine.TryReadText(_path, out var text))
            {
                case LedgerFileReadKind.Missing:
                    return new(BenefitBoxFailureCooldownFileStatus.Missing, null, null);
                case LedgerFileReadKind.Invalid:
                    return new(BenefitBoxFailureCooldownFileStatus.Invalid, null, "benefit-box-cooldown-file-read-failed");
                default:
                    return BenefitBoxFailureCooldownCodec.TryDeserialize(text!, out var cooldown, out var error)
                        ? new(BenefitBoxFailureCooldownFileStatus.Valid, cooldown, null)
                        : new(BenefitBoxFailureCooldownFileStatus.Invalid, null, error ?? "benefit-box-cooldown-file-invalid");
            }
        }
    }

    public void Write(BenefitBoxFailureCooldown cooldown)
    {
        ArgumentNullException.ThrowIfNull(cooldown);
        var json = BenefitBoxFailureCooldownCodec.Serialize(cooldown);
        lock (_gate)
        {
            if (!LedgerFileStoreEngine.TryWriteTextAtomic(_path, json)) throw new IOException("Write failed.");
        }
    }

public BenefitBoxFailureCooldownFileLease? TryAcquireExclusiveLease(out string? error)
    {
        lock (_gate)
        {
            var stream = LedgerFileStoreEngine.TryAcquireExclusiveLock(_path, "benefit-box-cooldown-ledger", out error);
            return stream is null ? null : new BenefitBoxFailureCooldownFileLease(stream);
        }
    }
}

/// <summary>One optional OS exclusive sibling lock handle. Dispose releases it; no waiting or stale takeover.</summary>
public sealed class BenefitBoxFailureCooldownFileLease : IDisposable
{
    private FileStream? _stream;
    internal BenefitBoxFailureCooldownFileLease(FileStream stream) => _stream = stream;
    public void Dispose() => Interlocked.Exchange(ref _stream, null)?.Dispose();
}
