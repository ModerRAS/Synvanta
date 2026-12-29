using System.Text.Json;

using MyGardenWorld.Rules.FlowerUpgrade;

using MyGardenWorld.Game.LedgerStorage;



namespace MyGardenWorld.Game.FlowerUpgrade;



public enum FlowerUpgradeLedgerFileStatus { Missing = 0, Valid = 1, Invalid = 2 }



public sealed record FlowerUpgradeLedgerFileRead(

    FlowerUpgradeLedgerFileStatus Status,

    FlowerUpgradeGuardLedgerState? State,

    string? Error);



/// <summary>Explicit-path JSON file storage. Exclusive OS file leases are opt-in; there are no default paths, timers, or dispatch.</summary>

public sealed class FlowerUpgradeGuardLedgerFileStore

{

    private readonly string _path;

    private readonly object _gate = new();



    public FlowerUpgradeGuardLedgerFileStore(string path)

    {

        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit ledger path is required.");

        _path = Path.GetFullPath(path);

    }



    public string FullPath => _path;



    public FlowerUpgradeLedgerFileRead Read()

    {

        lock (_gate)

        {

            switch (LedgerFileStoreEngine.TryReadText(_path, out var text))

            {

                case LedgerFileReadKind.Missing: return new(FlowerUpgradeLedgerFileStatus.Missing, null, null);

                case LedgerFileReadKind.Invalid: return new(FlowerUpgradeLedgerFileStatus.Invalid, null, "flower-upgrade-ledger-file-read-failed");

                default:

                    return FlowerUpgradeGuardLedgerCodec.TryDeserialize(text!, out var State, out var error)

                        ? new(FlowerUpgradeLedgerFileStatus.Valid, State, null)

                        : new(FlowerUpgradeLedgerFileStatus.Invalid, null, error ?? "flower-upgrade-ledger-file-invalid");

            }

        }

    }



    public void Write(FlowerUpgradeGuardLedgerState state)

    {
        ArgumentNullException.ThrowIfNull(state);

        var json = FlowerUpgradeGuardLedgerCodec.Serialize(state);

        lock (_gate)

        {

            if (Directory.Exists(_path)) throw new IOException("Write target path is a directory.");

            if (!LedgerFileStoreEngine.TryWriteTextAtomic(_path, json)) throw new IOException("Write failed.");

        }

    }



    public FlowerUpgradeLedgerFileLease? TryAcquireExclusiveLease(out string? error)

    {

        lock (_gate)

        {

            var stream = LedgerFileStoreEngine.TryAcquireExclusiveLock(_path, "flower-upgrade-ledger", out error);

            return stream is null ? null : new FlowerUpgradeLedgerFileLease(stream);

        }

    }

}



/// <summary>Owns one exclusive sibling lock-file handle. Disposal releases it; the process OS reclaims it on crash.</summary>

public sealed class FlowerUpgradeLedgerFileLease : IDisposable

{

    private FileStream? _stream;



    internal FlowerUpgradeLedgerFileLease(FileStream stream) => _stream = stream;



    public void Dispose() => Interlocked.Exchange(ref _stream, null)?.Dispose();

}

