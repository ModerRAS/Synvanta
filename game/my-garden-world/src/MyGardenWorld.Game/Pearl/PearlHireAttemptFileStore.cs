using MyGardenWorld.Rules.Pearl;

using MyGardenWorld.Game.LedgerStorage;
using MyGardenWorld.Game.Persistence;



namespace MyGardenWorld.Game.Pearl;



public enum PearlHireAttemptFileStatus { Missing = 0, Valid = 1, Invalid = 2 }



public sealed record PearlHireAttemptFileRead(PearlHireAttemptFileStatus Status, PearlHireAttemptLedger? Ledger, string? Error);



/// <summary>

/// Explicit-path atomic file storage for the pure pearl hire attempt ledger. Never sends a request, observes a

/// receipt or advances a phase on its own; Read and Write never acquire a lease automatically.

/// </summary>

public sealed class PearlHireAttemptFileStore : IPearlHireAttemptStore

{

    private readonly string _path;
    private readonly IAtomicLedgerStorage _storage;

    private readonly object _gate = new();



    public PearlHireAttemptFileStore(string path, IAtomicLedgerStorage storage)

    {

        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit pearl hire attempt path is required.");

        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _path = _storage.NormalizePath(path);

    }



    public string FullPath => _path;



    public PearlHireAttemptFileRead Read()

    {

        lock (_gate)

        {

            switch (_storage.TryReadText(_path, out var text))

            {

                case LedgerFileReadKind.Missing: return new(PearlHireAttemptFileStatus.Missing, null, null);

                case LedgerFileReadKind.Invalid: return new(PearlHireAttemptFileStatus.Invalid, null, "pearl-hire-attempt-file-read-failed");

                default:

                    return PearlHireAttemptCodec.TryDeserialize(text!, out var Ledger, out var error)

                        ? new(PearlHireAttemptFileStatus.Valid, Ledger, null)

                        : new(PearlHireAttemptFileStatus.Invalid, null, error ?? "pearl-hire-attempt-file-invalid");

            }

        }

    }



    public void Write(PearlHireAttemptLedger ledger)

    {
        ArgumentNullException.ThrowIfNull(ledger);

        var json = PearlHireAttemptCodec.Serialize(ledger);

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

            var lease = _storage.TryAcquireExclusiveLock(_path, "pearl-hire-attempt-file", out errorMessage);

            return lease is null ? null : new PearlHireAttemptFileLease(lease);

        }

    }

}



/// <summary>One optional exclusive sibling lock for cooperating callers. Dispose releases it; no waiting or force.</summary>

public sealed class PearlHireAttemptFileLease : ILedgerLease

{

    private ILedgerLease? _lease;

    internal PearlHireAttemptFileLease(ILedgerLease lease) => _lease = lease;

    public void Dispose() => Interlocked.Exchange(ref _lease, null)?.Dispose();

}

