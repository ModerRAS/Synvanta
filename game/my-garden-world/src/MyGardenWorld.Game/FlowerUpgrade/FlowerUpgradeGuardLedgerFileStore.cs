using System.Text.Json;

using MyGardenWorld.Rules.FlowerUpgrade;

using MyGardenWorld.Game.LedgerStorage;
using MyGardenWorld.Game.Persistence;



namespace MyGardenWorld.Game.FlowerUpgrade;



public enum FlowerUpgradeLedgerFileStatus { Missing = 0, Valid = 1, Invalid = 2 }



public sealed record FlowerUpgradeLedgerFileRead(

    FlowerUpgradeLedgerFileStatus Status,

    FlowerUpgradeGuardLedgerState? State,

    string? Error);



/// <summary>Explicit-path JSON file storage. Exclusive OS file leases are opt-in; there are no default paths, timers, or dispatch.</summary>

public sealed class FlowerUpgradeGuardLedgerFileStore : IFlowerUpgradeGuardLedgerStore

{

    private readonly string _path;
    private readonly IAtomicLedgerStorage _storage;

    private readonly object _gate = new();



    public FlowerUpgradeGuardLedgerFileStore(string path, IAtomicLedgerStorage storage)

    {

        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit ledger path is required.");

        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _path = _storage.NormalizePath(path);

    }



    public string FullPath => _path;



    public FlowerUpgradeLedgerFileRead Read()

    {

        lock (_gate)

        {

            switch (_storage.TryReadText(_path, out var text))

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

            if (!_storage.TryWriteTextAtomic(_path, json)) throw new IOException("Write failed.");

        }

    }



    public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage)

    {

        lock (_gate)

        {

            var lease = _storage.TryAcquireExclusiveLock(_path, "flower-upgrade-ledger", out errorMessage);

            return lease is null ? null : new FlowerUpgradeLedgerFileLease(lease);

        }

    }

}



/// <summary>Owns one exclusive sibling lock-file handle. Disposal releases it; the process OS reclaims it on crash.</summary>

public sealed class FlowerUpgradeLedgerFileLease : ILedgerLease

{

    private ILedgerLease? _lease;



    internal FlowerUpgradeLedgerFileLease(ILedgerLease lease) => _lease = lease;



    public void Dispose() => Interlocked.Exchange(ref _lease, null)?.Dispose();

}

