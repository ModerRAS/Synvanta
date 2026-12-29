using MyGardenWorld.Rules.ResidentOrders;

using MyGardenWorld.Game.LedgerStorage;
using MyGardenWorld.Game.Persistence;



namespace MyGardenWorld.Game.ResidentOrders;



public enum ResidentMilestoneAttemptFileStatus { Missing = 0, Valid = 1, Invalid = 2 }



public sealed record ResidentMilestoneAttemptFileRead(ResidentMilestoneAttemptFileStatus Status, ResidentMilestoneAttemptLedger? Ledger, string? Error);



/// <summary>

/// Explicit-path atomic file storage for the pure resident-milestone attempt ledger. Never sends a request,

/// observes a receipt or advances a phase on its own; Read and Write never acquire a lease automatically.

/// </summary>

public sealed class ResidentMilestoneAttemptFileStore : IResidentMilestoneAttemptStore

{

    private readonly string _path;
    private readonly IAtomicLedgerStorage _storage;

    private readonly object _gate = new();



    public ResidentMilestoneAttemptFileStore(string path, IAtomicLedgerStorage storage)

    {

        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit resident-milestone attempt path is required.");

        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _path = _storage.NormalizePath(path);

    }



    public string FullPath => _path;



    public ResidentMilestoneAttemptFileRead Read()

    {

        lock (_gate)

        {

            switch (_storage.TryReadText(_path, out var text))

            {

                case LedgerFileReadKind.Missing: return new(ResidentMilestoneAttemptFileStatus.Missing, null, null);

                case LedgerFileReadKind.Invalid: return new(ResidentMilestoneAttemptFileStatus.Invalid, null, "resident-milestone-attempt-file-read-failed");

                default:

                    return ResidentMilestoneAttemptCodec.TryDeserialize(text!, out var Ledger, out var error)

                        ? new(ResidentMilestoneAttemptFileStatus.Valid, Ledger, null)

                        : new(ResidentMilestoneAttemptFileStatus.Invalid, null, error ?? "resident-milestone-attempt-file-invalid");

            }

        }

    }



    public void Write(ResidentMilestoneAttemptLedger ledger)

    {
        ArgumentNullException.ThrowIfNull(ledger);

        var json = ResidentMilestoneAttemptCodec.Serialize(ledger);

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

            var lease = _storage.TryAcquireExclusiveLock(_path, "resident-milestone-attempt-file", out errorMessage);

            return lease is null ? null : new ResidentMilestoneAttemptFileLease(lease);

        }

    }

}



/// <summary>One optional exclusive sibling lock for cooperating callers. Dispose releases it; no waiting or force.</summary>

public sealed class ResidentMilestoneAttemptFileLease : ILedgerLease

{

    private ILedgerLease? _lease;

    internal ResidentMilestoneAttemptFileLease(ILedgerLease lease) => _lease = lease;

    public void Dispose() => Interlocked.Exchange(ref _lease, null)?.Dispose();

}

