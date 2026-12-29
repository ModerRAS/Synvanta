using MyGardenWorld.Rules.TeamOrders;

using MyGardenWorld.Game.LedgerStorage;
using MyGardenWorld.Game.Persistence;



namespace MyGardenWorld.Game.TeamOrders;



public enum TeamOrderPaidRenewAttemptFileStatus { Missing = 0, Valid = 1, Invalid = 2 }



public sealed record TeamOrderPaidRenewAttemptFileRead(TeamOrderPaidRenewAttemptFileStatus Status, TeamOrderPaidRenewAttemptLedger? Ledger, string? Error);



/// <summary>

/// Explicit-path atomic file storage for the pure team-order paid-renew attempt ledger. Never sends a request,

/// observes a receipt or advances a phase on its own; Read and Write never acquire a lease automatically.

/// </summary>

public sealed class TeamOrderPaidRenewAttemptFileStore : ITeamOrderPaidRenewAttemptStore

{

    private readonly string _path;
    private readonly IAtomicLedgerStorage _storage;

    private readonly object _gate = new();



    public TeamOrderPaidRenewAttemptFileStore(string path, IAtomicLedgerStorage storage)

    {

        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit team-order paid-renew attempt path is required.");

        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _path = _storage.NormalizePath(path);

    }



    public string FullPath => _path;



    public TeamOrderPaidRenewAttemptFileRead Read()

    {

        lock (_gate)

        {

            switch (_storage.TryReadText(_path, out var text))

            {

                case LedgerFileReadKind.Missing: return new(TeamOrderPaidRenewAttemptFileStatus.Missing, null, null);

                case LedgerFileReadKind.Invalid: return new(TeamOrderPaidRenewAttemptFileStatus.Invalid, null, "team-order-paid-renew-attempt-file-read-failed");

                default:

                    return TeamOrderPaidRenewAttemptCodec.TryDeserialize(text!, out var Ledger, out var error)

                        ? new(TeamOrderPaidRenewAttemptFileStatus.Valid, Ledger, null)

                        : new(TeamOrderPaidRenewAttemptFileStatus.Invalid, null, error ?? "team-order-paid-renew-attempt-file-invalid");

            }

        }

    }



    public void Write(TeamOrderPaidRenewAttemptLedger ledger)

    {
        ArgumentNullException.ThrowIfNull(ledger);

        var json = TeamOrderPaidRenewAttemptCodec.Serialize(ledger);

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

            var lease = _storage.TryAcquireExclusiveLock(_path, "team-order-paid-renew-attempt-file", out errorMessage);

            return lease is null ? null : new TeamOrderPaidRenewAttemptFileLease(lease);

        }

    }

}



/// <summary>One optional exclusive sibling lock for cooperating callers. Dispose releases it; no waiting or force.</summary>

public sealed class TeamOrderPaidRenewAttemptFileLease : ILedgerLease

{

    private ILedgerLease? _lease;

    internal TeamOrderPaidRenewAttemptFileLease(ILedgerLease lease) => _lease = lease;

    public void Dispose() => Interlocked.Exchange(ref _lease, null)?.Dispose();

}
