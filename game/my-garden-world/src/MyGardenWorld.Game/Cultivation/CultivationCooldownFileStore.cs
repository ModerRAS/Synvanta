using MyGardenWorld.Rules.Cultivation;

using MyGardenWorld.Game.LedgerStorage;



namespace MyGardenWorld.Game.Cultivation;



public enum CultivationCooldownFileStatus { Missing = 0, Valid = 1, Invalid = 2 }



public sealed record CultivationCooldownFileRead(CultivationCooldownFileStatus Status, CultivationCooldownLedger? Ledger, string? Error);



/// <summary>

/// Explicit-path storage for the two pure cultivation failure-cooldown values. It neither sends requests nor

/// classifies outcomes. The optional OS lease is only for cooperating callers; Write does not acquire it.

/// </summary>

public sealed class CultivationCooldownFileStore

{

    private readonly string _path;

    private readonly object _gate = new();



    public CultivationCooldownFileStore(string path)

    {

        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit cultivation cooldown path is required.");

        _path = Path.GetFullPath(path);

    }



    public string FullPath => _path;



    public CultivationCooldownFileRead Read()

    {

        lock (_gate)

        {

            switch (LedgerFileStoreEngine.TryReadText(_path, out var text))

            {

                case LedgerFileReadKind.Missing: return new(CultivationCooldownFileStatus.Missing, null, null);

                case LedgerFileReadKind.Invalid: return new(CultivationCooldownFileStatus.Invalid, null, "cultivation-cooldown-file-read-failed");

                default:

                    return CultivationCooldownCodec.TryDeserialize(text!, out var Ledger, out var error)

                        ? new(CultivationCooldownFileStatus.Valid, Ledger, null)

                        : new(CultivationCooldownFileStatus.Invalid, null, error ?? "cultivation-cooldown-file-invalid");

            }

        }

    }



    public void Write(CultivationCooldownLedger ledger)

    {
        ArgumentNullException.ThrowIfNull(ledger);

        var json = CultivationCooldownCodec.Serialize(ledger);

        lock (_gate)

        {

            if (Directory.Exists(_path)) throw new IOException("Write target path is a directory.");

            if (!LedgerFileStoreEngine.TryWriteTextAtomic(_path, json)) throw new IOException("Write failed.");

        }

    }



    public CultivationCooldownFileLease? TryAcquireExclusiveLease(out string? error)

    {

        lock (_gate)

        {

            var stream = LedgerFileStoreEngine.TryAcquireExclusiveLock(_path, "cultivation-cooldown", out error);

            return stream is null ? null : new CultivationCooldownFileLease(stream);

        }

    }

}



/// <summary>One optional OS exclusive sibling-lock handle. Dispose releases it; there is no waiting or stale takeover.</summary>

public sealed class CultivationCooldownFileLease : IDisposable

{

    private FileStream? _stream;

    internal CultivationCooldownFileLease(FileStream stream) => _stream = stream;

    public void Dispose() => Interlocked.Exchange(ref _stream, null)?.Dispose();

}

