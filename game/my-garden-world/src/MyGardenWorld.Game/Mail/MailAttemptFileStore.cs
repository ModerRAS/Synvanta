using MyGardenWorld.Rules.Mail;

using MyGardenWorld.Game.LedgerStorage;
using MyGardenWorld.Game.Persistence;



namespace MyGardenWorld.Game.Mail;



public enum MailAttemptFileStatus { Missing = 0, Valid = 1, Invalid = 2 }



public sealed record MailAttemptFileRead(MailAttemptFileStatus Status, MailAttemptLedger? Ledger, string? Error);



/// <summary>

/// Explicit-path atomic file storage for the pure mail attempt ledger. Never sends a request, observes a

/// receipt or advances a phase on its own; Read and Write never acquire a lease automatically.

/// </summary>

public sealed class MailAttemptFileStore : IMailAttemptStore

{

    private readonly string _path;
    private readonly IAtomicLedgerStorage _storage;

    private readonly object _gate = new();



    public MailAttemptFileStore(string path, IAtomicLedgerStorage storage)

    {

        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit mail attempt path is required.");

        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _path = _storage.NormalizePath(path);

    }



    public string FullPath => _path;



    public MailAttemptFileRead Read()

    {

        lock (_gate)

        {

            switch (_storage.TryReadText(_path, out var text))

            {

                case LedgerFileReadKind.Missing: return new(MailAttemptFileStatus.Missing, null, null);

                case LedgerFileReadKind.Invalid: return new(MailAttemptFileStatus.Invalid, null, "mail-attempt-file-read-failed");

                default:

                    return MailAttemptCodec.TryDeserialize(text!, out var Ledger, out var error)

                        ? new(MailAttemptFileStatus.Valid, Ledger, null)

                        : new(MailAttemptFileStatus.Invalid, null, error ?? "mail-attempt-file-invalid");

            }

        }

    }



    public void Write(MailAttemptLedger ledger)

    {
        ArgumentNullException.ThrowIfNull(ledger);

        var json = MailAttemptCodec.Serialize(ledger);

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

            var lease = _storage.TryAcquireExclusiveLock(_path, "mail-attempt-file", out errorMessage);

            return lease is null ? null : new MailAttemptFileLease(lease);

        }

    }

}



/// <summary>One optional exclusive sibling lock for cooperating callers. Dispose releases it; no waiting or force.</summary>

public sealed class MailAttemptFileLease : ILedgerLease

{

    private ILedgerLease? _lease;

    internal MailAttemptFileLease(ILedgerLease lease) => _lease = lease;

    public void Dispose() => Interlocked.Exchange(ref _lease, null)?.Dispose();

}

