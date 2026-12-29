using System.Text;
using MyGardenWorld.Rules.MaterialShop;

namespace MyGardenWorld.Game.MaterialShop;

/// <summary>Atomic file store for the material-shop refresh attempt ledger. Writes go through a temp file and a move; reads distinguish Missing from Invalid.</summary>
public sealed class MaterialShopRefreshAttemptFileStore
{
    private readonly string _path;
    private readonly object _gate = new();

    public MaterialShopRefreshAttemptFileStore(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Path must not be blank.", nameof(path));
        _path = path;
    }

    public MaterialShopRefreshAttemptFileStoreReadStatus TryRead(out MaterialShopRefreshAttemptLedger ledger)
    {
        lock (_gate)
        {
            ledger = MaterialShopRefreshAttemptLedger.Empty;
            string text;
            try
            {
                text = File.ReadAllText(_path);
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return MaterialShopRefreshAttemptFileStoreReadStatus.Missing;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return MaterialShopRefreshAttemptFileStoreReadStatus.Invalid;
            }
            return MaterialShopRefreshAttemptCodec.TryDeserialize(text, out ledger)
                ? MaterialShopRefreshAttemptFileStoreReadStatus.Ok
                : MaterialShopRefreshAttemptFileStoreReadStatus.Invalid;
        }
    }

    public bool TryWrite(MaterialShopRefreshAttemptLedger ledger)
    {
        lock (_gate)
        {
            if (Directory.Exists(_path)) return false;
            try
            {
                var json = MaterialShopRefreshAttemptCodec.Serialize(ledger);
                var directory = Path.GetDirectoryName(_path);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                var temp = _path + ".tmp-" + Guid.NewGuid().ToString("N");
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
                {
                    stream.Write(new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(json));
                    stream.Flush(flushToDisk: true);
                }
                File.Move(temp, _path, overwrite: true);
                if (!string.Equals(File.ReadAllText(_path), json, StringComparison.Ordinal)) return false;
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
            {
                return false;
            }
        }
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
