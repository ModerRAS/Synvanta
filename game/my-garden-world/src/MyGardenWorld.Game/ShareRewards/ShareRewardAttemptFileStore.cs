using MyGardenWorld.Rules.ShareRewards;

using MyGardenWorld.Game.LedgerStorage;
using MyGardenWorld.Game.Persistence;



namespace MyGardenWorld.Game.ShareRewards;



public enum ShareRewardAttemptFileStatus { Missing = 0, Valid = 1, Invalid = 2 }



public sealed record ShareRewardAttemptFileRead(ShareRewardAttemptFileStatus Status, ShareRewardAttemptLedger? State, string? Error);



/// <summary>

/// Explicit-path JSON storage for pure share-attempt state. It neither dispatches share requests nor calls SDKs.

/// Optional leases only protect cooperating callers; Write itself does not acquire one, but flushes to disk before replacing the target.

/// </summary>

public sealed class ShareRewardAttemptFileStore : IShareRewardAttemptStore

{

    private readonly string _path;
    private readonly IAtomicLedgerStorage _storage;

    private readonly object _gate = new();



    public ShareRewardAttemptFileStore(string path, IAtomicLedgerStorage storage)

    {

        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit attempt-ledger path is required.");

        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _path = _storage.NormalizePath(path);

    }



    public string FullPath => _path;



    public ShareRewardAttemptFileRead Read()

    {

        lock (_gate)

        {

            switch (_storage.TryReadText(_path, out var text))

            {

                case LedgerFileReadKind.Missing: return new(ShareRewardAttemptFileStatus.Missing, null, null);

                case LedgerFileReadKind.Invalid: return new(ShareRewardAttemptFileStatus.Invalid, null, "share-attempt-file-read-failed");

                default:

                    return ShareRewardAttemptCodec.TryDeserialize(text!, out var State, out var error)

                        ? new(ShareRewardAttemptFileStatus.Valid, State, null)

                        : new(ShareRewardAttemptFileStatus.Invalid, null, error ?? "share-attempt-file-invalid");

            }

        }

    }



    public void Write(ShareRewardAttemptLedger state)

    {
        ArgumentNullException.ThrowIfNull(state);

        var json = ShareRewardAttemptCodec.Serialize(state);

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

            var lease = _storage.TryAcquireExclusiveLock(_path, "share-attempt-ledger", out errorMessage);

            return lease is null ? null : new ShareRewardAttemptFileLease(lease);

        }

    }

}



/// <summary>One optional OS exclusive sibling lock handle. Dispose releases it; no waiting or stale takeover.</summary>

public sealed class ShareRewardAttemptFileLease : ILedgerLease

{

    private ILedgerLease? _lease;

    internal ShareRewardAttemptFileLease(ILedgerLease lease) => _lease = lease;

    public void Dispose() => Interlocked.Exchange(ref _lease, null)?.Dispose();

}

