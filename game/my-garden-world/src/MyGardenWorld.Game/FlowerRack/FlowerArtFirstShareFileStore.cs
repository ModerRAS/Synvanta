using MyGardenWorld.Rules.FlowerRack;

using MyGardenWorld.Game.LedgerStorage;
using MyGardenWorld.Game.Persistence;



namespace MyGardenWorld.Game.FlowerRack;



public enum FlowerArtFirstShareFileStatus { Missing = 0, Valid = 1, Invalid = 2 }



public sealed record FlowerArtFirstShareFileRead(FlowerArtFirstShareFileStatus Status, FlowerArtFirstShareLedger? Ledger, string? Error);



/// <summary>

/// Explicit-path atomic file storage for the pure flower-art first-share ledger. Never sends a request,

/// observes a receipt or advances a phase on its own; Read and Write never acquire a lease automatically.

/// </summary>

public sealed class FlowerArtFirstShareFileStore : IFlowerArtFirstShareStore

{

    private readonly string _path;
    private readonly IAtomicLedgerStorage _storage;

    private readonly object _gate = new();



    public FlowerArtFirstShareFileStore(string path, IAtomicLedgerStorage storage)

    {

        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit flower-art first-share path is required.");

        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _path = _storage.NormalizePath(path);

    }



    public string FullPath => _path;



    public FlowerArtFirstShareFileRead Read()

    {

        lock (_gate)

        {

            switch (_storage.TryReadText(_path, out var text))

            {

                case LedgerFileReadKind.Missing: return new(FlowerArtFirstShareFileStatus.Missing, null, null);

                case LedgerFileReadKind.Invalid: return new(FlowerArtFirstShareFileStatus.Invalid, null, "flower-art-first-share-file-read-failed");

                default:

                    return FlowerArtFirstShareCodec.TryDeserialize(text!, out var Ledger, out var error)

                        ? new(FlowerArtFirstShareFileStatus.Valid, Ledger, null)

                        : new(FlowerArtFirstShareFileStatus.Invalid, null, error ?? "flower-art-first-share-file-invalid");

            }

        }

    }



    public void Write(FlowerArtFirstShareLedger ledger)

    {
        ArgumentNullException.ThrowIfNull(ledger);

        var json = FlowerArtFirstShareCodec.Serialize(ledger);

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

            var lease = _storage.TryAcquireExclusiveLock(_path, "flower-art-first-share-file", out errorMessage);

            return lease is null ? null : new FlowerArtFirstShareFileLease(lease);

        }

    }

}



/// <summary>One optional exclusive sibling lock for cooperating callers. Dispose releases it; no waiting or force.</summary>

public sealed class FlowerArtFirstShareFileLease : ILedgerLease

{

    private ILedgerLease? _lease;

    internal FlowerArtFirstShareFileLease(ILedgerLease lease) => _lease = lease;

    public void Dispose() => Interlocked.Exchange(ref _lease, null)?.Dispose();

}

