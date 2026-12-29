using MyGardenWorld.Rules.VipTiming;

using MyGardenWorld.Game.LedgerStorage;
using MyGardenWorld.Game.Persistence;



namespace MyGardenWorld.Game.VipTiming;



public enum MonthFlowerAttemptFileStatus { Missing = 0, Valid = 1, Invalid = 2 }



public sealed record MonthFlowerAttemptFileRead(MonthFlowerAttemptFileStatus Status, MonthFlowerAttemptState? State, string? Error);



/// <summary>

/// Explicit-path JSON storage for pure month-flower attempt state. It does not send purchases, infer outcomes or

/// dispatch changes. Optional leases only protect cooperating callers; Write does not acquire one and there is no fsync.

/// </summary>

public sealed class MonthFlowerAttemptFileStore : IMonthFlowerAttemptStore

{

    private readonly string _path;
    private readonly IAtomicLedgerStorage _storage;

    private readonly object _gate = new();



    public MonthFlowerAttemptFileStore(string path, IAtomicLedgerStorage storage)

    {

        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit month-flower attempt path is required.");

        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _path = _storage.NormalizePath(path);

    }



    public string FullPath => _path;



    public MonthFlowerAttemptFileRead Read()

    {

        lock (_gate)

        {

            switch (_storage.TryReadText(_path, out var text))

            {

                case LedgerFileReadKind.Missing: return new(MonthFlowerAttemptFileStatus.Missing, null, null);

                case LedgerFileReadKind.Invalid: return new(MonthFlowerAttemptFileStatus.Invalid, null, "month-flower-attempt-file-read-failed");

                default:

                    return MonthFlowerAttemptCodec.TryDeserialize(text!, out var State, out var error)

                        ? new(MonthFlowerAttemptFileStatus.Valid, State, null)

                        : new(MonthFlowerAttemptFileStatus.Invalid, null, error ?? "month-flower-attempt-file-invalid");

            }

        }

    }



    public void Write(MonthFlowerAttemptState state)

    {
        ArgumentNullException.ThrowIfNull(state);

        var json = MonthFlowerAttemptCodec.Serialize(state);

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

            var lease = _storage.TryAcquireExclusiveLock(_path, "month-flower-attempt", out errorMessage);

            return lease is null ? null : new MonthFlowerAttemptFileLease(lease);

        }

    }

}



/// <summary>One optional OS exclusive sibling lock handle. Dispose releases it; no waiting or stale takeover.</summary>

public sealed class MonthFlowerAttemptFileLease : ILedgerLease

{

    private ILedgerLease? _lease;

    internal MonthFlowerAttemptFileLease(ILedgerLease lease) => _lease = lease;

    public void Dispose() => Interlocked.Exchange(ref _lease, null)?.Dispose();

}
