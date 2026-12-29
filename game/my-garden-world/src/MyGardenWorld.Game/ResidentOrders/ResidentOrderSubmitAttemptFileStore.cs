using MyGardenWorld.Rules.ResidentOrders;

using MyGardenWorld.Game.LedgerStorage;
using MyGardenWorld.Game.Persistence;



namespace MyGardenWorld.Game.ResidentOrders;



public enum ResidentOrderSubmitAttemptFileStatus { Missing = 0, Valid = 1, Invalid = 2 }



public sealed record ResidentOrderSubmitAttemptFileRead(ResidentOrderSubmitAttemptFileStatus Status, ResidentOrderSubmitAttemptLedger? Ledger, string? Error);



/// <summary>

/// Explicit-path atomic file storage for the pure resident-order submit attempt ledger. Never sends a request,

/// observes a receipt or advances a phase on its own; Read and Write never acquire a lease automatically.

/// </summary>

public sealed class ResidentOrderSubmitAttemptFileStore : IResidentOrderSubmitAttemptStore

{

    private readonly string _path;
    private readonly IAtomicLedgerStorage _storage;

    private readonly object _gate = new();



    public ResidentOrderSubmitAttemptFileStore(string path, IAtomicLedgerStorage storage)

    {

        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit resident-order submit attempt path is required.");

        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _path = _storage.NormalizePath(path);

    }



    public string FullPath => _path;



    public ResidentOrderSubmitAttemptFileRead Read()

    {

        lock (_gate)

        {

            switch (_storage.TryReadText(_path, out var text))

            {

                case LedgerFileReadKind.Missing: return new(ResidentOrderSubmitAttemptFileStatus.Missing, null, null);

                case LedgerFileReadKind.Invalid: return new(ResidentOrderSubmitAttemptFileStatus.Invalid, null, "resident-order-submit-attempt-file-read-failed");

                default:

                    return ResidentOrderSubmitAttemptCodec.TryDeserialize(text!, out var Ledger, out var error)

                        ? new(ResidentOrderSubmitAttemptFileStatus.Valid, Ledger, null)

                        : new(ResidentOrderSubmitAttemptFileStatus.Invalid, null, error ?? "resident-order-submit-attempt-file-invalid");

            }

        }

    }



    public void Write(ResidentOrderSubmitAttemptLedger ledger)

    {
        ArgumentNullException.ThrowIfNull(ledger);

        var json = ResidentOrderSubmitAttemptCodec.Serialize(ledger);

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

            var lease = _storage.TryAcquireExclusiveLock(_path, "resident-order-submit-attempt-file", out errorMessage);

            return lease is null ? null : new ResidentOrderSubmitAttemptFileLease(lease);

        }

    }

}



/// <summary>One optional exclusive sibling lock for cooperating callers. Dispose releases it; no waiting or force.</summary>

public sealed class ResidentOrderSubmitAttemptFileLease : ILedgerLease

{

    private ILedgerLease? _lease;

    internal ResidentOrderSubmitAttemptFileLease(ILedgerLease lease) => _lease = lease;

    public void Dispose() => Interlocked.Exchange(ref _lease, null)?.Dispose();

}

