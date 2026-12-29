using MyGardenWorld.Rules.PalaceOrders;
using MyGardenWorld.Game.LedgerStorage;
using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.PalaceOrders;

public enum PalaceOrderReservationFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record PalaceOrderReservationFileRead(PalaceOrderReservationFileStatus Status, PalaceInventoryReservation? Reservation, string? Error);

/// <summary>Explicit-path atomic file storage for the palace inventory reservation. Read and Write never
/// reserve stock, deduct inventory or submit orders.</summary>
public sealed class PalaceOrderReservationFileStore : IPalaceOrderReservationStore
{
    private readonly string _path;
    private readonly IAtomicLedgerStorage _storage;
    private readonly object _gate = new();

    public PalaceOrderReservationFileStore(string path, IAtomicLedgerStorage storage)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit palace reservation path is required.");
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _path = _storage.NormalizePath(path);
    }

    public string FullPath => _path;

    public PalaceOrderReservationFileRead Read()
    {
        lock (_gate)
        {
            switch (_storage.TryReadText(_path, out var text))
            {
                case LedgerFileReadKind.Missing: return new(PalaceOrderReservationFileStatus.Missing, null, null);
                case LedgerFileReadKind.Invalid: return new(PalaceOrderReservationFileStatus.Invalid, null, "palace-reservation-file-read-failed");
                default:
                    return PalaceOrderReservationCodec.TryDeserialize(text!, out var Reservation, out var error)
                        ? new(PalaceOrderReservationFileStatus.Valid, Reservation, null)
                        : new(PalaceOrderReservationFileStatus.Invalid, null, error ?? "palace-reservation-file-invalid");
            }
        }
    }

    public void Write(PalaceInventoryReservation? reservation)
    {
        var json = PalaceOrderReservationCodec.Serialize(reservation);
        lock (_gate)
        {
            if (Directory.Exists(_path)) throw new IOException("Write target path is a directory.");
            if (!_storage.TryWriteTextAtomic(_path, json)) throw new IOException("Write failed.");
        }
    }

    public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage)
    {
        lock (_gate)
        {
            var lease = _storage.TryAcquireExclusiveLock(_path, "palace-reservation-ledger", out errorMessage);
            return lease is null ? null : new PalaceOrderReservationFileLease(lease);
        }
    }
}

/// <summary>One optional OS exclusive sibling lock handle. Dispose releases it; no waiting or stale takeover.</summary>
public sealed class PalaceOrderReservationFileLease : ILedgerLease
{
    private ILedgerLease? _lease;
    internal PalaceOrderReservationFileLease(ILedgerLease lease) => _lease = lease;
    public void Dispose() => Interlocked.Exchange(ref _lease, null)?.Dispose();
}
