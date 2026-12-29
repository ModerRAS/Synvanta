using MyGardenWorld.Rules.FlowerRack;

using MyGardenWorld.Game.LedgerStorage;



namespace MyGardenWorld.Game.FlowerRack;



public enum FlowerRackGoldCollectAttemptFileStatus { Missing = 0, Valid = 1, Invalid = 2 }



public sealed record FlowerRackGoldCollectAttemptFileRead(FlowerRackGoldCollectAttemptFileStatus Status, FlowerRackGoldCollectAttemptLedger? Ledger, string? Error);



/// <summary>

/// Explicit-path atomic file storage for the pure flower-rack gold-collect attempt ledger. Never sends a request,

/// observes a receipt or advances a phase on its own; Read and Write never acquire a lease automatically.

/// </summary>

public sealed class FlowerRackGoldCollectAttemptFileStore

{

    private readonly string _path;

    private readonly object _gate = new();



    public FlowerRackGoldCollectAttemptFileStore(string path)

    {

        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit flower-rack gold-collect attempt path is required.");

        _path = Path.GetFullPath(path);

    }



    public string FullPath => _path;



    public FlowerRackGoldCollectAttemptFileRead Read()

    {

        lock (_gate)

        {

            switch (LedgerFileStoreEngine.TryReadText(_path, out var text))

            {

                case LedgerFileReadKind.Missing: return new(FlowerRackGoldCollectAttemptFileStatus.Missing, null, null);

                case LedgerFileReadKind.Invalid: return new(FlowerRackGoldCollectAttemptFileStatus.Invalid, null, "flower-rack-gold-collect-attempt-file-read-failed");

                default:

                    return FlowerRackGoldCollectAttemptCodec.TryDeserialize(text!, out var Ledger, out var error)

                        ? new(FlowerRackGoldCollectAttemptFileStatus.Valid, Ledger, null)

                        : new(FlowerRackGoldCollectAttemptFileStatus.Invalid, null, error ?? "flower-rack-gold-collect-attempt-file-invalid");

            }

        }

    }



    public void Write(FlowerRackGoldCollectAttemptLedger ledger)

    {
        ArgumentNullException.ThrowIfNull(ledger);

        var json = FlowerRackGoldCollectAttemptCodec.Serialize(ledger);

        lock (_gate)

        {

            if (Directory.Exists(_path)) throw new IOException("Write target path is a directory.");

            if (!LedgerFileStoreEngine.TryWriteTextAtomic(_path, json)) throw new IOException("Write failed.");

        }

    }



    public FlowerRackGoldCollectAttemptFileLease? TryAcquireExclusiveLease(out string? error)

    {

        lock (_gate)

        {

            var stream = LedgerFileStoreEngine.TryAcquireExclusiveLock(_path, "flower-rack-gold-collect-attempt-file", out error);

            return stream is null ? null : new FlowerRackGoldCollectAttemptFileLease(stream);

        }

    }

}



/// <summary>One optional exclusive sibling lock for cooperating callers. Dispose releases it; no waiting or force.</summary>

public sealed class FlowerRackGoldCollectAttemptFileLease : IDisposable

{

    private FileStream? _stream;

    internal FlowerRackGoldCollectAttemptFileLease(FileStream stream) => _stream = stream;

    public void Dispose() => Interlocked.Exchange(ref _stream, null)?.Dispose();

}

