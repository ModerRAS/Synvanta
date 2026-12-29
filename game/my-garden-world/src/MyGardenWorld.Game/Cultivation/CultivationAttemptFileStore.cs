using MyGardenWorld.Rules.Cultivation;

using MyGardenWorld.Game.LedgerStorage;
using MyGardenWorld.Game.Persistence;



namespace MyGardenWorld.Game.Cultivation;



public enum CultivationAttemptFileStatus { Missing = 0, Valid = 1, Invalid = 2 }



public sealed record CultivationAttemptFileRead(CultivationAttemptFileStatus Status, CultivationAttemptState? State, string? Error);



/// <summary>

/// Explicit-path storage for one pure cultivation attempt state. It does not advance phases or send requests.

/// Optional cooperatively-held OS leases do not constrain Read/Write automatically; Write has no directory fsync.

/// </summary>

public sealed class CultivationAttemptFileStore : ICultivationAttemptStore

{

    private readonly string _path;
    private readonly IAtomicLedgerStorage _storage;

    private readonly object _gate = new();



    public CultivationAttemptFileStore(string path, IAtomicLedgerStorage storage)

    {

        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit cultivation attempt path is required.");

        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _path = _storage.NormalizePath(path);

    }



    public string FullPath => _path;



    public CultivationAttemptFileRead Read()

    {

        lock (_gate)

        {

            switch (_storage.TryReadText(_path, out var text))

            {

                case LedgerFileReadKind.Missing: return new(CultivationAttemptFileStatus.Missing, null, null);

                case LedgerFileReadKind.Invalid: return new(CultivationAttemptFileStatus.Invalid, null, "cultivation-attempt-file-read-failed");

                default:

                    return CultivationAttemptCodec.TryDeserialize(text!, out var State, out var error)

                        ? new(CultivationAttemptFileStatus.Valid, State, null)

                        : new(CultivationAttemptFileStatus.Invalid, null, error ?? "cultivation-attempt-file-invalid");

            }

        }

    }



    public void Write(CultivationAttemptState state)

    {
        ArgumentNullException.ThrowIfNull(state);

        var json = CultivationAttemptCodec.Serialize(state);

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

            var lease = _storage.TryAcquireExclusiveLock(_path, "cultivation-attempt", out errorMessage);

            return lease is null ? null : new CultivationAttemptFileLease(lease);

        }

    }

}



/// <summary>One optional exclusive sibling-lock handle. Dispose releases it; no waiting or stale takeover.</summary>

public sealed class CultivationAttemptFileLease : ILedgerLease

{

    private ILedgerLease? _lease;

    internal CultivationAttemptFileLease(ILedgerLease lease) => _lease = lease;

    public void Dispose() => Interlocked.Exchange(ref _lease, null)?.Dispose();

}

