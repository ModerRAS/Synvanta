using System.Text;
using MyGardenWorld.Rules.SpecialOrders;

namespace MyGardenWorld.Game.SpecialOrders;

public enum SpecialOrderStockFreezeFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record SpecialOrderStockFreezeFileRead(SpecialOrderStockFreezeFileStatus Status, SpecialOrderStockFreeze? Freeze, string? Error);

/// <summary>Explicit-path atomic file storage for the special-order stock freeze. Read and Write never
/// record shortages, evaluate freezes or submit orders.</summary>
public sealed class SpecialOrderStockFreezeFileStore
{
    private readonly string _path;
    private readonly object _gate = new();

    public SpecialOrderStockFreezeFileStore(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit stock freeze path is required.", nameof(path));
        _path = Path.GetFullPath(path);
    }

    public string FullPath => _path;

    public SpecialOrderStockFreezeFileRead Read()
    {
        lock (_gate)
        {
            try
            {
                var text = File.ReadAllText(_path, Encoding.UTF8);
                return SpecialOrderStockFreezeCodec.TryDeserialize(text, out var freeze, out var error)
                    ? new(SpecialOrderStockFreezeFileStatus.Valid, freeze, null)
                    : new(SpecialOrderStockFreezeFileStatus.Invalid, null, error ?? "special-stock-freeze-file-invalid");
            }

            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            { return new(SpecialOrderStockFreezeFileStatus.Missing, null, null); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { return new(SpecialOrderStockFreezeFileStatus.Invalid, null, "special-stock-freeze-file-read-failed"); }
        }
    }

    public void Write(SpecialOrderStockFreeze? freeze)
    {
        var json = SpecialOrderStockFreezeCodec.Serialize(freeze);
        lock (_gate)
        {
            if (Directory.Exists(_path)) throw new IOException("Write target path is a directory.");
            var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Stock freeze path has no parent directory.");
            Directory.CreateDirectory(directory);
            var temporary = Path.Combine(directory, "." + Path.GetFileName(_path) + "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
                {
                    stream.Write(new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(json));
                    stream.Flush(flushToDisk: true);
                }
                File.Move(temporary, _path, overwrite: true);
                if (!string.Equals(File.ReadAllText(_path, Encoding.UTF8), json, StringComparison.Ordinal)) throw new InvalidOperationException("Write verification failed.");
            }
            finally
            {
                try { if (File.Exists(temporary)) File.Delete(temporary); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    public SpecialOrderStockFreezeFileLease? TryAcquireExclusiveLease(out string? error)
    {
        lock (_gate)
        {
            FileStream? stream = null;
            try
            {
                var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Stock freeze path has no parent directory.");
                Directory.CreateDirectory(directory);
                stream = new FileStream(_path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
                error = null;
                return new SpecialOrderStockFreezeFileLease(stream);
            }
            catch (IOException) { stream?.Dispose(); error = "special-stock-freeze-ledger-lock-busy"; return null; }
            catch (UnauthorizedAccessException) { stream?.Dispose(); error = "special-stock-freeze-ledger-lock-unavailable"; return null; }
        }
    }
}

/// <summary>One optional OS exclusive sibling lock handle. Dispose releases it; no waiting or stale takeover.</summary>
public sealed class SpecialOrderStockFreezeFileLease : IDisposable
{
    private FileStream? _stream;
    internal SpecialOrderStockFreezeFileLease(FileStream stream) => _stream = stream;
    public void Dispose() => Interlocked.Exchange(ref _stream, null)?.Dispose();
}