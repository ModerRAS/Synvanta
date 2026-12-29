using MyGardenWorld.Rules.SpecialOrders;

using MyGardenWorld.Game.LedgerStorage;



namespace MyGardenWorld.Game.SpecialOrders;



public enum SpecialOrderHandinAttemptFileStatus { Missing = 0, Valid = 1, Invalid = 2 }



public sealed record SpecialOrderHandinAttemptFileRead(

    SpecialOrderHandinAttemptFileStatus Status,

    SpecialOrderHandinAttemptLedger? Ledger,

    string? Error);



/// <summary>

/// Explicit-path storage for the pure non-video hand-in attempt ledger. It never sends requests, never

/// advances a phase, never reconciles Unknown and never removes terminal entries. Leases are optional and

/// cooperative only; Read and Write do not acquire one automatically.

/// </summary>

public sealed class SpecialOrderHandinAttemptFileStore

{

    private readonly string _path;

    private readonly object _gate = new();



    public SpecialOrderHandinAttemptFileStore(string path)

    {

        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit special-order hand-in attempt path is required.");

        _path = Path.GetFullPath(path);

    }



    public string FullPath => _path;



    public SpecialOrderHandinAttemptFileRead Read()

    {

        lock (_gate)

        {

            switch (LedgerFileStoreEngine.TryReadText(_path, out var text))

            {

                case LedgerFileReadKind.Missing: return new(SpecialOrderHandinAttemptFileStatus.Missing, null, null);

                case LedgerFileReadKind.Invalid: return new(SpecialOrderHandinAttemptFileStatus.Invalid, null, "special-handin-attempt-file-read-failed");

                default:

                    return SpecialOrderHandinAttemptCodec.TryDeserialize(text!, out var Ledger, out var error)

                        ? new(SpecialOrderHandinAttemptFileStatus.Valid, Ledger, null)

                        : new(SpecialOrderHandinAttemptFileStatus.Invalid, null, error ?? "special-handin-attempt-file-invalid");

            }

        }

    }



    public void Write(SpecialOrderHandinAttemptLedger ledger)

    {
        ArgumentNullException.ThrowIfNull(ledger);

        var json = SpecialOrderHandinAttemptCodec.Serialize(ledger);

        lock (_gate)

        {

            if (Directory.Exists(_path)) throw new IOException("Write target path is a directory.");

            if (!LedgerFileStoreEngine.TryWriteTextAtomic(_path, json)) throw new IOException("Write failed.");

        }

    }



    public SpecialOrderHandinAttemptFileLease? TryAcquireExclusiveLease(out string? error)

    {

        lock (_gate)

        {

            var stream = LedgerFileStoreEngine.TryAcquireExclusiveLock(_path, "special-handin-attempt-file", out error);

            return stream is null ? null : new SpecialOrderHandinAttemptFileLease(stream);

        }

    }

}



/// <summary>One optional exclusive sibling lock for cooperating callers. Dispose releases it; no waiting or force.</summary>

public sealed class SpecialOrderHandinAttemptFileLease : IDisposable

{

    private FileStream? _stream;

    internal SpecialOrderHandinAttemptFileLease(FileStream stream) => _stream = stream;

    public void Dispose() => Interlocked.Exchange(ref _stream, null)?.Dispose();

}

