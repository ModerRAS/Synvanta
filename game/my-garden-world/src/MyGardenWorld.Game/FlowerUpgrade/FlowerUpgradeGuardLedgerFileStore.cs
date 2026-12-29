using System.Text;
using System.Text.Json;
using MyGardenWorld.Rules.FlowerUpgrade;

namespace MyGardenWorld.Game.FlowerUpgrade;

public enum FlowerUpgradeLedgerFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record FlowerUpgradeLedgerFileRead(
    FlowerUpgradeLedgerFileStatus Status,
    FlowerUpgradeGuardLedgerState? State,
    string? Error);

/// <summary>Explicit-path JSON file storage. Exclusive OS file leases are opt-in; there are no default paths, timers, or dispatch.</summary>
public sealed class FlowerUpgradeGuardLedgerFileStore
{
    private readonly string _path;
    private readonly object _gate = new();

    public FlowerUpgradeGuardLedgerFileStore(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit ledger path is required.", nameof(path));
        _path = Path.GetFullPath(path);
    }

    public string FullPath => _path;

    /// <summary>Acquires an exclusive sibling .lock file held until the returned lease is disposed. No waiting or stale-lease takeover.</summary>
    public FlowerUpgradeLedgerFileLease? TryAcquireExclusiveLease(out string? error)
    {
        lock (_gate)
        {
            FileStream? stream = null;
            try
            {
                var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Ledger path has no parent directory.");
                Directory.CreateDirectory(directory);
                var lockPath = _path + ".lock";
                stream = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
                error = null;
                return new FlowerUpgradeLedgerFileLease(stream);
            }
            catch (IOException)
            {
                stream?.Dispose();
                error = "flower-upgrade-ledger-lock-busy";
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                stream?.Dispose();
                error = "flower-upgrade-ledger-lock-unavailable";
                return null;
            }
        }
    }

    public FlowerUpgradeLedgerFileRead Read()
    {
        lock (_gate)
        {
            try
            {
                var text = File.ReadAllText(_path, Encoding.UTF8);
                return FlowerUpgradeGuardLedgerCodec.TryDeserialize(text, out var state, out var error)
                    ? new(FlowerUpgradeLedgerFileStatus.Valid, state, null)
                    : new(FlowerUpgradeLedgerFileStatus.Invalid, null, error ?? "flower-upgrade-ledger-file-invalid");
            }

            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            { return new(FlowerUpgradeLedgerFileStatus.Missing, null, null); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DecoderFallbackException)
            {
                return new(FlowerUpgradeLedgerFileStatus.Invalid, null, "flower-upgrade-ledger-file-read-failed");
            }
        }
    }

    /// <summary>Writes a validated state to a sibling temporary file, flushes it to disk, and replaces the target.</summary>
    public void Write(FlowerUpgradeGuardLedgerState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var json = FlowerUpgradeGuardLedgerCodec.Serialize(state);
        lock (_gate)
        {
            if (Directory.Exists(_path)) throw new IOException("Write target path is a directory.");
            var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Ledger path has no parent directory.");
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
}

/// <summary>Owns one exclusive sibling lock-file handle. Disposal releases it; the process OS reclaims it on crash.</summary>
public sealed class FlowerUpgradeLedgerFileLease : IDisposable
{
    private FileStream? _stream;

    internal FlowerUpgradeLedgerFileLease(FileStream stream) => _stream = stream;

    public void Dispose() => Interlocked.Exchange(ref _stream, null)?.Dispose();
}
