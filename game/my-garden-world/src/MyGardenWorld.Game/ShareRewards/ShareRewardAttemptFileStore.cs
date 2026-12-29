using MyGardenWorld.Rules.ShareRewards;

using MyGardenWorld.Game.LedgerStorage;



namespace MyGardenWorld.Game.ShareRewards;



public enum ShareRewardAttemptFileStatus { Missing = 0, Valid = 1, Invalid = 2 }



public sealed record ShareRewardAttemptFileRead(ShareRewardAttemptFileStatus Status, ShareRewardAttemptLedger? State, string? Error);



/// <summary>

/// Explicit-path JSON storage for pure share-attempt state. It neither dispatches share requests nor calls SDKs.

/// Optional leases only protect cooperating callers; Write itself does not acquire one, but flushes to disk before replacing the target.

/// </summary>

public sealed class ShareRewardAttemptFileStore

{

    private readonly string _path;

    private readonly object _gate = new();



    public ShareRewardAttemptFileStore(string path)

    {

        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit attempt-ledger path is required.");

        _path = Path.GetFullPath(path);

    }



    public string FullPath => _path;



    public ShareRewardAttemptFileRead Read()

    {

        lock (_gate)

        {

            switch (LedgerFileStoreEngine.TryReadText(_path, out var text))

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

            if (!LedgerFileStoreEngine.TryWriteTextAtomic(_path, json)) throw new IOException("Write failed.");

        }

    }



    public ShareRewardAttemptFileLease? TryAcquireExclusiveLease(out string? error)

    {

        lock (_gate)

        {

            var stream = LedgerFileStoreEngine.TryAcquireExclusiveLock(_path, "share-attempt-ledger", out error);

            return stream is null ? null : new ShareRewardAttemptFileLease(stream);

        }

    }

}



/// <summary>One optional OS exclusive sibling lock handle. Dispose releases it; no waiting or stale takeover.</summary>

public sealed class ShareRewardAttemptFileLease : IDisposable

{

    private FileStream? _stream;

    internal ShareRewardAttemptFileLease(FileStream stream) => _stream = stream;

    public void Dispose() => Interlocked.Exchange(ref _stream, null)?.Dispose();

}

