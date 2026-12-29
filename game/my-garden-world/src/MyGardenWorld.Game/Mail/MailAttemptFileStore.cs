using MyGardenWorld.Rules.Mail;

using MyGardenWorld.Game.LedgerStorage;



namespace MyGardenWorld.Game.Mail;



public enum MailAttemptFileStatus { Missing = 0, Valid = 1, Invalid = 2 }



public sealed record MailAttemptFileRead(MailAttemptFileStatus Status, MailAttemptLedger? Ledger, string? Error);



/// <summary>

/// Explicit-path atomic file storage for the pure mail attempt ledger. Never sends a request, observes a

/// receipt or advances a phase on its own; Read and Write never acquire a lease automatically.

/// </summary>

public sealed class MailAttemptFileStore

{

    private readonly string _path;

    private readonly object _gate = new();



    public MailAttemptFileStore(string path)

    {

        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit mail attempt path is required.");

        _path = Path.GetFullPath(path);

    }



    public string FullPath => _path;



    public MailAttemptFileRead Read()

    {

        lock (_gate)

        {

            switch (LedgerFileStoreEngine.TryReadText(_path, out var text))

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

            if (!LedgerFileStoreEngine.TryWriteTextAtomic(_path, json)) throw new IOException("Write failed.");

        }

    }



    public MailAttemptFileLease? TryAcquireExclusiveLease(out string? error)

    {

        lock (_gate)

        {

            var stream = LedgerFileStoreEngine.TryAcquireExclusiveLock(_path, "mail-attempt-file", out error);

            return stream is null ? null : new MailAttemptFileLease(stream);

        }

    }

}



/// <summary>One optional exclusive sibling lock for cooperating callers. Dispose releases it; no waiting or force.</summary>

public sealed class MailAttemptFileLease : IDisposable

{

    private FileStream? _stream;

    internal MailAttemptFileLease(FileStream stream) => _stream = stream;

    public void Dispose() => Interlocked.Exchange(ref _stream, null)?.Dispose();

}

