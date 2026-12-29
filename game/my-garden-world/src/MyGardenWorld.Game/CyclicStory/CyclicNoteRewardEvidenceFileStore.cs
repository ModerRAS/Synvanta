using MyGardenWorld.Rules.CyclicStory;

using MyGardenWorld.Game.LedgerStorage;
using MyGardenWorld.Game.Persistence;



namespace MyGardenWorld.Game.CyclicStory;



public enum CyclicNoteRewardEvidenceFileStatus { Missing = 0, Valid = 1, Invalid = 2 }



public sealed record CyclicNoteRewardEvidenceFileRead(

    CyclicNoteRewardEvidenceFileStatus Status,

    CyclicNoteRewardClaimEvidence? Evidence,

    string? Error);



/// <summary>

/// Explicit-path sidecar storage for an explicit normalized claim-evidence bundle. It does not decide an outcome,

/// validate truth, modify attempt ledgers, coordinate writes or acquire leases automatically. The sidecar is not

/// atomically committed with a ledger and is not an authoritative receipt. Optional leases are cooperative only.

/// </summary>

public sealed class CyclicNoteRewardEvidenceFileStore : ICyclicNoteRewardEvidenceStore

{

    private readonly string _path;
    private readonly IAtomicLedgerStorage _storage;

    private readonly object _gate = new();



    public CyclicNoteRewardEvidenceFileStore(string path, IAtomicLedgerStorage storage)

    {

        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit cyclic-note evidence path is required.");

        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _path = _storage.NormalizePath(path);

    }



    public string FullPath => _path;



    public bool ParentDirectoryExists()
    {
        var parent = Path.GetDirectoryName(_path);
        return !string.IsNullOrEmpty(parent) && Directory.Exists(parent);
    }



    public CyclicNoteRewardEvidenceFileRead Read()

    {

        lock (_gate)

        {

            switch (_storage.TryReadText(_path, out var text))

            {

                case LedgerFileReadKind.Missing: return new(CyclicNoteRewardEvidenceFileStatus.Missing, null, null);

                case LedgerFileReadKind.Invalid: return new(CyclicNoteRewardEvidenceFileStatus.Invalid, null, "cyclic-note-evidence-file-read-failed");

                default:

                    return CyclicNoteRewardClaimEvidenceCodec.TryDeserialize(text!, out var Evidence, out var error)

                        ? new(CyclicNoteRewardEvidenceFileStatus.Valid, Evidence, null)

                        : new(CyclicNoteRewardEvidenceFileStatus.Invalid, null, error ?? "cyclic-note-evidence-file-invalid");

            }

        }

    }



    public void Write(CyclicNoteRewardClaimEvidence evidence)

    {
        ArgumentNullException.ThrowIfNull(evidence);

        var json = CyclicNoteRewardClaimEvidenceCodec.Serialize(evidence);

        lock (_gate)

        {

            if (Directory.Exists(_path)) throw new IOException("Write target path is a directory.");

            if (!_storage.TryWriteTextAtomic(_path, json)) throw new IOException("Write failed.");

        }

    }




    /// <summary>
    /// Explicit maintenance operation for a corrupt sidecar whose content failed parsing. It moves the original bytes
    /// to a distinct explicit destination without overwriting anything, under the optional cooperative sibling lease.
    /// It never deletes evidence, accepts valid/missing/unreadable sources, or changes any attempt ledger.
    /// </summary>
    public CyclicNoteRewardEvidenceQuarantineResult QuarantineInvalid(string destinationPath)
    {
        if (string.IsNullOrWhiteSpace(destinationPath)) throw new ArgumentException("A nonblank quarantine destination path is required.", nameof(destinationPath));
        var destination = Path.GetFullPath(destinationPath);
        if (string.Equals(destination, _path, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("The quarantine destination must differ from the evidence path.", nameof(destinationPath));
        using var lease = TryAcquireExclusiveLease(out var leaseError);
        if (lease is null) return new(CyclicNoteRewardEvidenceQuarantineStatus.Unavailable, leaseError ?? "cyclic-note-evidence-file-lock-unavailable");
        lock (_gate)
        {
            var existing = Read();
            if (existing.Status != CyclicNoteRewardEvidenceFileStatus.Invalid || existing.Error == "cyclic-note-evidence-file-read-failed")
                return new(CyclicNoteRewardEvidenceQuarantineStatus.SourceNotInvalid, "cyclic-note-evidence-quarantine-source-not-invalid");
            if (File.Exists(destination) || Directory.Exists(destination))
                return new(CyclicNoteRewardEvidenceQuarantineStatus.DestinationOccupied, "cyclic-note-evidence-quarantine-destination-occupied");
            try
            {
                var parent = Path.GetDirectoryName(destination);
                if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                File.Move(_path, destination, overwrite: false);
                return new(CyclicNoteRewardEvidenceQuarantineStatus.Quarantined, "cyclic-note-evidence-quarantined");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            { return new(CyclicNoteRewardEvidenceQuarantineStatus.Failed, "cyclic-note-evidence-quarantine-failed"); }
        }
    }

    public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage)

    {

        lock (_gate)

        {

            var lease = _storage.TryAcquireExclusiveLock(_path, "cyclic-note-evidence-file", out errorMessage);

            return lease is null ? null : new CyclicNoteRewardEvidenceFileLease(lease);

        }

    }

}



/// <summary>One optional exclusive sibling lock for cooperating callers. Dispose releases it; no waiting or force.</summary>

public sealed class CyclicNoteRewardEvidenceFileLease : ILedgerLease

{

    private ILedgerLease? _lease;

    internal CyclicNoteRewardEvidenceFileLease(ILedgerLease lease) => _lease = lease;

    public void Dispose() => Interlocked.Exchange(ref _lease, null)?.Dispose();

}





public enum CyclicNoteRewardEvidenceQuarantineStatus { Quarantined = 0, SourceNotInvalid = 1, DestinationOccupied = 2, Unavailable = 3, Failed = 4 }



public sealed record CyclicNoteRewardEvidenceQuarantineResult(CyclicNoteRewardEvidenceQuarantineStatus Status, string Reason);

