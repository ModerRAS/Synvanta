using MyGardenWorld.Rules.GardenLand;
using MyGardenWorld.Game.LedgerStorage;
using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.GardenLand;

public enum GardenLandHarvestAttemptFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record GardenLandHarvestAttemptFileRead(GardenLandHarvestAttemptFileStatus Status, GardenLandHarvestAttemptLedger? Ledger, string? Error);

/// <summary>
/// Explicit-path atomic file storage for the pure garden-land harvest attempt ledger. Never sends a request,
/// observes a receipt or advances a phase on its own; Read and Write never acquire a lease automatically.
/// </summary>
public sealed class GardenLandHarvestAttemptFileStore
{
    private readonly string _path;
    private readonly IAtomicLedgerStorage _storage;
    private readonly object _gate = new();

    public GardenLandHarvestAttemptFileStore(string path, IAtomicLedgerStorage storage)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit garden-land harvest attempt path is required.");
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _path = _storage.NormalizePath(path);
    }

    public string FullPath => _path;

    public GardenLandHarvestAttemptFileRead Read()
    {
        lock (_gate)
        {
            switch (_storage.TryReadText(_path, out var text))
            {
                case LedgerFileReadKind.Missing: return new(GardenLandHarvestAttemptFileStatus.Missing, null, null);
                case LedgerFileReadKind.Invalid: return new(GardenLandHarvestAttemptFileStatus.Invalid, null, "garden-land-harvest-attempt-file-read-failed");
                default:
                    return GardenLandHarvestAttemptCodec.TryDeserialize(text!, out var Ledger, out var error)
                        ? new(GardenLandHarvestAttemptFileStatus.Valid, Ledger, null)
                        : new(GardenLandHarvestAttemptFileStatus.Invalid, null, error ?? "garden-land-harvest-attempt-file-invalid");
            }
        }
    }

    public void Write(GardenLandHarvestAttemptLedger ledger)
    {
        var json = GardenLandHarvestAttemptCodec.Serialize(ledger);
        lock (_gate)
        {
            if (Directory.Exists(_path)) throw new IOException("Write target path is a directory.");
            if (!_storage.TryWriteTextAtomic(_path, json)) throw new IOException("Write failed.");
        }
    }

    public GardenLandHarvestAttemptFileLease? TryAcquireExclusiveLease(out string? error)
    {
        lock (_gate)
        {
            var lease = _storage.TryAcquireExclusiveLock(_path, "garden-land-harvest-attempt-file", out error);
            return lease is null ? null : new GardenLandHarvestAttemptFileLease(lease);
        }
    }
}

/// <summary>One optional exclusive sibling lock for cooperating callers. Dispose releases it; no waiting or force.</summary>
public sealed class GardenLandHarvestAttemptFileLease : ILedgerLease
{
    private ILedgerLease? _lease;
    internal GardenLandHarvestAttemptFileLease(ILedgerLease lease) => _lease = lease;
    public void Dispose() => Interlocked.Exchange(ref _lease, null)?.Dispose();
}
