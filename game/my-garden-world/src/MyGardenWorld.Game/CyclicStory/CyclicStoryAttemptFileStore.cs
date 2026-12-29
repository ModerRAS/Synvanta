using MyGardenWorld.Rules.CyclicStory;

using MyGardenWorld.Game.LedgerStorage;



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

public sealed class CyclicStoryAttemptFileStore

{

    private readonly string _path;

    private readonly object _gate = new();



    public CyclicStoryAttemptFileStore(string path)

    {

        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit cyclic-story attempt path is required.");

        _path = Path.GetFullPath(path);

    }



    public string FullPath => _path;



    public CyclicStoryAttemptFileRead Read()

    {

        lock (_gate)

        {

            switch (LedgerFileStoreEngine.TryReadText(_path, out var text))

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

            if (!LedgerFileStoreEngine.TryWriteTextAtomic(_path, json)) throw new IOException("Write failed.");

        }

    }



    public CyclicStoryAttemptFileLease? TryAcquireExclusiveLease(out string? error)

    {

        lock (_gate)

        {

            var stream = LedgerFileStoreEngine.TryAcquireExclusiveLock(_path, "cyclic-story-attempt-file", out error);

            return stream is null ? null : new CyclicStoryAttemptFileLease(stream);

        }

    }

}



/// <summary>One optional exclusive sibling lock for cooperating callers. Dispose releases it; no waiting or force.</summary>

public sealed class CyclicStoryAttemptFileLease : IDisposable

{

    private FileStream? _stream;

    internal CyclicStoryAttemptFileLease(FileStream stream) => _stream = stream;

    public void Dispose() => Interlocked.Exchange(ref _stream, null)?.Dispose();

}

