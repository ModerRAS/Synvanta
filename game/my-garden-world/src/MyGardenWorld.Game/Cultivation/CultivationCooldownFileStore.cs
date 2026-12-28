using System.Text;
using MyGardenWorld.Rules.Cultivation;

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
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit cultivation cooldown path is required.", nameof(path));
        _path = Path.GetFullPath(path);
    }

    public string FullPath => _path;

    public CultivationCooldownFileRead Read()
    {
        lock (_gate)
        {
            try
            {
                var text = File.ReadAllText(_path, Encoding.UTF8);
                return CultivationCooldownCodec.TryDeserialize(text, out var ledger, out var error)
                    ? new(CultivationCooldownFileStatus.Valid, ledger, null)
                    : new(CultivationCooldownFileStatus.Invalid, null, error ?? "cultivation-cooldown-file-invalid");
            }

            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            { return new(CultivationCooldownFileStatus.Missing, null, null); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { return new(CultivationCooldownFileStatus.Invalid, null, "cultivation-cooldown-file-read-failed"); }
        }
    }

    public void Write(CultivationCooldownLedger ledger)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        var json = CultivationCooldownCodec.Serialize(ledger);
        lock (_gate)
        {
            if (Directory.Exists(_path)) throw new IOException("Write target path is a directory.");
            var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Cultivation cooldown path has no parent directory.");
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

    public CultivationCooldownFileLease? TryAcquireExclusiveLease(out string? error)
    {
        lock (_gate)
        {
            FileStream? stream = null;
            try
            {
                var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Cultivation cooldown path has no parent directory.");
                Directory.CreateDirectory(directory);
                stream = new FileStream(_path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
                error = null; return new CultivationCooldownFileLease(stream);
            }
            catch (IOException) { stream?.Dispose(); error = "cultivation-cooldown-lock-busy"; return null; }
            catch (UnauthorizedAccessException) { stream?.Dispose(); error = "cultivation-cooldown-lock-unavailable"; return null; }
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
