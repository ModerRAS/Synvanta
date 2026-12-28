using System.Text;
using MyGardenWorld.Rules.PalaceOrders;

namespace MyGardenWorld.Game.PalaceOrders;

public enum PalaceOrderShortageFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record PalaceOrderShortageFileRead(PalaceOrderShortageFileStatus Status, PalaceOrderShortageRecord? Record, string? Error);

/// <summary>Explicit-path atomic file storage for the palace order shortage record. Read and Write never
/// record shortages, evaluate recovery or submit orders.</summary>
public sealed class PalaceOrderShortageFileStore
{
    private readonly string _path;
    private readonly object _gate = new();

    public PalaceOrderShortageFileStore(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit palace shortage path is required.", nameof(path));
        _path = Path.GetFullPath(path);
    }

    public string FullPath => _path;

    public PalaceOrderShortageFileRead Read()
    {
        lock (_gate)
        {
            try
            {
                var text = File.ReadAllText(_path, Encoding.UTF8);
                return PalaceOrderShortageCodec.TryDeserialize(text, out var record, out var error)
                    ? new(PalaceOrderShortageFileStatus.Valid, record, null)
                    : new(PalaceOrderShortageFileStatus.Invalid, null, error ?? "palace-shortage-file-invalid");
            }

            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            { return new(PalaceOrderShortageFileStatus.Missing, null, null); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { return new(PalaceOrderShortageFileStatus.Invalid, null, "palace-shortage-file-read-failed"); }
        }
    }

    public void Write(PalaceOrderShortageRecord? record)
    {
        var json = PalaceOrderShortageCodec.Serialize(record);
        lock (_gate)
        {
            if (Directory.Exists(_path)) throw new IOException("Write target path is a directory.");
            var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Palace shortage path has no parent directory.");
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

    public PalaceOrderShortageFileLease? TryAcquireExclusiveLease(out string? error)
    {
        lock (_gate)
        {
            FileStream? stream = null;
            try
            {
                var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Palace shortage path has no parent directory.");
                Directory.CreateDirectory(directory);
                stream = new FileStream(_path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
                error = null;
                return new PalaceOrderShortageFileLease(stream);
            }
            catch (IOException) { stream?.Dispose(); error = "palace-shortage-ledger-lock-busy"; return null; }
            catch (UnauthorizedAccessException) { stream?.Dispose(); error = "palace-shortage-ledger-lock-unavailable"; return null; }
        }
    }
}

/// <summary>One optional OS exclusive sibling lock handle. Dispose releases it; no waiting or stale takeover.</summary>
public sealed class PalaceOrderShortageFileLease : IDisposable
{
    private FileStream? _stream;
    internal PalaceOrderShortageFileLease(FileStream stream) => _stream = stream;
    public void Dispose() => Interlocked.Exchange(ref _stream, null)?.Dispose();
}