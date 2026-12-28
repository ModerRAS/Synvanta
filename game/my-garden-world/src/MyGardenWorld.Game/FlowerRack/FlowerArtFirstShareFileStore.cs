using System.Text;
using MyGardenWorld.Rules.FlowerRack;

namespace MyGardenWorld.Game.FlowerRack;

public enum FlowerArtFirstShareFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record FlowerArtFirstShareFileRead(FlowerArtFirstShareFileStatus Status, FlowerArtFirstShareLedger? Ledger, string? Error);

/// <summary>
/// Explicit-path atomic file storage for the pure flower-art first-share ledger. Never sends a request,
/// observes a receipt or advances a phase on its own; Read and Write never acquire a lease automatically.
/// </summary>
public sealed class FlowerArtFirstShareFileStore
{
    private readonly string _path;
    private readonly object _gate = new();

    public FlowerArtFirstShareFileStore(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit flower-art first-share path is required.", nameof(path));
        _path = Path.GetFullPath(path);
    }

    public string FullPath => _path;

    public FlowerArtFirstShareFileRead Read()
    {
        lock (_gate)
        {
            try
            {
                var text = File.ReadAllText(_path, Encoding.UTF8);
                return FlowerArtFirstShareCodec.TryDeserialize(text, out var ledger, out var error)
                    ? new(FlowerArtFirstShareFileStatus.Valid, ledger, null)
                    : new(FlowerArtFirstShareFileStatus.Invalid, null, error ?? "flower-art-first-share-file-invalid");
            }

            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            { return new(FlowerArtFirstShareFileStatus.Missing, null, null); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { return new(FlowerArtFirstShareFileStatus.Invalid, null, "flower-art-first-share-file-read-failed"); }
        }
    }

    public void Write(FlowerArtFirstShareLedger ledger)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        var json = FlowerArtFirstShareCodec.Serialize(ledger);
        lock (_gate)
        {
            if (Directory.Exists(_path)) throw new IOException("Write target path is a directory.");
            var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Flower-art first-share path has no parent directory.");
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

    public FlowerArtFirstShareFileLease? TryAcquireExclusiveLease(out string? error)
    {
        lock (_gate)
        {
            FileStream? stream = null;
            try
            {
                var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Flower-art first-share path has no parent directory.");
                Directory.CreateDirectory(directory);
                stream = new FileStream(_path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
                error = null; return new FlowerArtFirstShareFileLease(stream);
            }
            catch (IOException) { stream?.Dispose(); error = "flower-art-first-share-file-lock-busy"; return null; }
            catch (UnauthorizedAccessException) { stream?.Dispose(); error = "flower-art-first-share-file-lock-unavailable"; return null; }
        }
    }
}

/// <summary>One optional exclusive sibling lock for cooperating callers. Dispose releases it; no waiting or force.</summary>
public sealed class FlowerArtFirstShareFileLease : IDisposable
{
    private FileStream? _stream;
    internal FlowerArtFirstShareFileLease(FileStream stream) => _stream = stream;
    public void Dispose() => Interlocked.Exchange(ref _stream, null)?.Dispose();
}