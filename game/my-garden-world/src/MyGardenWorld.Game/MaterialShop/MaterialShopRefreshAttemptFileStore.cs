using MyGardenWorld.Rules.MaterialShop;

namespace MyGardenWorld.Game.MaterialShop;

/// <summary>Atomic file store for the material-shop refresh attempt ledger. Writes go through a temp file and a move; reads distinguish Missing from Invalid.</summary>
public sealed class MaterialShopRefreshAttemptFileStore
{
    private readonly string _path;

    public MaterialShopRefreshAttemptFileStore(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Path must not be blank.", nameof(path));
        _path = path;
    }

    public MaterialShopRefreshAttemptFileStoreReadStatus TryRead(out MaterialShopRefreshAttemptLedger ledger)
    {
        ledger = MaterialShopRefreshAttemptLedger.Empty;
        if (!File.Exists(_path)) return MaterialShopRefreshAttemptFileStoreReadStatus.Missing;
        string text;
        try
        {
            text = File.ReadAllText(_path);
        }
        catch (IOException)
        {
            return MaterialShopRefreshAttemptFileStoreReadStatus.Invalid;
        }
        return MaterialShopRefreshAttemptCodec.TryDeserialize(text, out ledger)
            ? MaterialShopRefreshAttemptFileStoreReadStatus.Ok
            : MaterialShopRefreshAttemptFileStoreReadStatus.Invalid;
    }

    public bool TryWrite(MaterialShopRefreshAttemptLedger ledger)
    {
        var directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        var temp = _path + ".tmp";
        File.WriteAllText(temp, MaterialShopRefreshAttemptCodec.Serialize(ledger));
        File.Move(temp, _path, overwrite: true);
        return true;
    }

    public bool TryAcquireExclusiveLease(out MaterialShopRefreshAttemptFileLease lease)
    {
        var directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        try
        {
            lease = new MaterialShopRefreshAttemptFileLease(new FileStream(_path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None));
            return true;
        }
        catch (IOException)
        {
            lease = null!;
            return false;
        }
    }
}

public enum MaterialShopRefreshAttemptFileStoreReadStatus
{
    Ok,
    Missing,
    Invalid,
}

public sealed class MaterialShopRefreshAttemptFileLease : IDisposable
{
    private readonly FileStream _stream;
    private bool _disposed;

    internal MaterialShopRefreshAttemptFileLease(FileStream stream) => _stream = stream;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _stream.Dispose();
    }
}
