using MyGardenWorld.Rules.CyclicStory;

using MyGardenWorld.Game.LedgerStorage;
using MyGardenWorld.Game.Persistence;



namespace MyGardenWorld.Game.CyclicStory;



public enum CyclicStoryAttemptFileStatus { Missing = 0, Valid = 1, Invalid = 2 }



public sealed record CyclicStoryAttemptFileRead(

    CyclicStoryAttemptFileStatus Status,

    CyclicStoryAttemptLedger? Ledger,

    string? Error);



/// <summary>

/// Explicit-path file storage for the pure cyclic-story attempt ledger. Never enters an activity, sends a request,

/// observes a receipt, advances a phase, changes a trusted period or removes terminal entries. Optional leases

/// are cooperative only; Read and Write never acquire one automatically.

/// </summary>

public sealed class CyclicStoryAttemptFileStore : ICyclicStoryAttemptStore

{

    private readonly string _path;
    private readonly IAtomicLedgerStorage _storage;

    private readonly object _gate = new();



    public CyclicStoryAttemptFileStore(string path, IAtomicLedgerStorage storage)

    {

        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit cyclic-story attempt path is required.");

        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _path = _storage.NormalizePath(path);

    }



    public string FullPath => _path;



    public CyclicStoryAttemptFileRead Read()

    {

        lock (_gate)

        {

            switch (_storage.TryReadText(_path, out var text))

            {

                case LedgerFileReadKind.Missing: return new(CyclicStoryAttemptFileStatus.Missing, null, null);

                case LedgerFileReadKind.Invalid: return new(CyclicStoryAttemptFileStatus.Invalid, null, "cyclic-story-attempt-file-read-failed");

                default:

                    return CyclicStoryAttemptCodec.TryDeserialize(text!, out var Ledger, out var error)

                        ? new(CyclicStoryAttemptFileStatus.Valid, Ledger, null)

                        : new(CyclicStoryAttemptFileStatus.Invalid, null, error ?? "cyclic-story-attempt-file-invalid");

            }

        }

    }



    public void Write(CyclicStoryAttemptLedger ledger)

    {
        ArgumentNullException.ThrowIfNull(ledger);

        var json = CyclicStoryAttemptCodec.Serialize(ledger);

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

            var lease = _storage.TryAcquireExclusiveLock(_path, "cyclic-story-attempt-file", out errorMessage);

            return lease is null ? null : new CyclicStoryAttemptFileLease(lease);

        }

    }

}



/// <summary>One optional exclusive sibling lock for cooperating callers. Dispose releases it; no waiting or force.</summary>

public sealed class CyclicStoryAttemptFileLease : ILedgerLease

{

    private ILedgerLease? _lease;

    internal CyclicStoryAttemptFileLease(ILedgerLease lease) => _lease = lease;

    public void Dispose() => Interlocked.Exchange(ref _lease, null)?.Dispose();

}

