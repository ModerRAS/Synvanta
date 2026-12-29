using MyGardenWorld.Rules.CyclicStory;

using MyGardenWorld.Game.LedgerStorage;
using MyGardenWorld.Game.Persistence;



namespace MyGardenWorld.Game.CyclicStory;



public enum CyclicNoteAttemptFileStatus { Missing = 0, Valid = 1, Invalid = 2 }



public sealed record CyclicNoteAttemptFileRead(

    CyclicNoteAttemptFileStatus Status,

    CyclicNoteAttemptLedger? Ledger,

    string? Error);



/// <summary>

/// Explicit-path storage for the pure cyclic-note reward attempt ledger. Never enters an activity, interprets

/// recvMap, performs natural completion, advances a phase, changes a period or removes terminal entries.

/// Optional leases are cooperative only; Read and Write never acquire one automatically.

/// </summary>

public sealed class CyclicNoteAttemptFileStore : ICyclicNoteAttemptStore

{

    private readonly string _path;
    private readonly IAtomicLedgerStorage _storage;

    private readonly object _gate = new();



    public CyclicNoteAttemptFileStore(string path, IAtomicLedgerStorage storage)

    {

        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit cyclic-note attempt path is required.");

        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _path = _storage.NormalizePath(path);

    }



    public string FullPath => _path;



    public CyclicNoteAttemptFileRead Read()

    {

        lock (_gate)

        {

            switch (_storage.TryReadText(_path, out var text))

            {

                case LedgerFileReadKind.Missing: return new(CyclicNoteAttemptFileStatus.Missing, null, null);

                case LedgerFileReadKind.Invalid: return new(CyclicNoteAttemptFileStatus.Invalid, null, "cyclic-note-attempt-file-read-failed");

                default:

                    return CyclicNoteAttemptCodec.TryDeserialize(text!, out var Ledger, out var error)

                        ? new(CyclicNoteAttemptFileStatus.Valid, Ledger, null)

                        : new(CyclicNoteAttemptFileStatus.Invalid, null, error ?? "cyclic-note-attempt-file-invalid");

            }

        }

    }



    public void Write(CyclicNoteAttemptLedger ledger)

    {
        ArgumentNullException.ThrowIfNull(ledger);

        var json = CyclicNoteAttemptCodec.Serialize(ledger);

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

            var lease = _storage.TryAcquireExclusiveLock(_path, "cyclic-note-attempt-file", out errorMessage);

            return lease is null ? null : new CyclicNoteAttemptFileLease(lease);

        }

    }

}



/// <summary>One optional exclusive sibling lock for cooperating callers. Dispose releases it; no waiting or force.</summary>

public sealed class CyclicNoteAttemptFileLease : ILedgerLease

{

    private ILedgerLease? _lease;

    internal CyclicNoteAttemptFileLease(ILedgerLease lease) => _lease = lease;

    public void Dispose() => Interlocked.Exchange(ref _lease, null)?.Dispose();

}

