using System.Text;
using MyGardenWorld.Rules.PalaceOrders;

namespace MyGardenWorld.Game.PalaceOrders;

public enum MainTaskAttemptLedgerFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record MainTaskAttemptLedgerFileRead(MainTaskAttemptLedgerFileStatus Status, MainTaskRewardAttemptLedgerState? State, string? Error);

/// <summary>
/// Explicit-path storage for the pure ordered per-task reward attempt ledger. No attempt is added, no task is
/// rewarded and no evidence is confirmed here. Optional OS leases are cooperative; Write never acquires one.
/// </summary>
public sealed class MainTaskRewardAttemptFileStore
{
    private readonly string _path;
    private readonly object _gate = new();

    public MainTaskRewardAttemptFileStore(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit main-task attempt path is required.", nameof(path));
        _path = Path.GetFullPath(path);
    }

    public string FullPath => _path;

    public MainTaskAttemptLedgerFileRead Read()
    {
        lock (_gate)
        {
            try
            {
                var text = File.ReadAllText(_path, Encoding.UTF8);
                return MainTaskRewardAttemptCodec.TryDeserialize(text, out var state, out var error)
                    ? new(MainTaskAttemptLedgerFileStatus.Valid, state, null)
                    : new(MainTaskAttemptLedgerFileStatus.Invalid, null, error ?? "main-task-attempt-file-invalid");
            }

            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            { return new(MainTaskAttemptLedgerFileStatus.Missing, null, null); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { return new(MainTaskAttemptLedgerFileStatus.Invalid, null, "main-task-attempt-file-read-failed"); }
        }
    }

    public void Write(MainTaskRewardAttemptLedgerState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var json = MainTaskRewardAttemptCodec.Serialize(state);
        lock (_gate)
        {
            if (Directory.Exists(_path)) throw new IOException("Write target path is a directory.");
            var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Main-task attempt path has no parent directory.");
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

    public MainTaskAttemptLedgerFileLease? TryAcquireExclusiveLease(out string? error)
    {
        lock (_gate)
        {
            FileStream? stream = null;
            try
            {
                var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Main-task attempt path has no parent directory.");
                Directory.CreateDirectory(directory);
                stream = new FileStream(_path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
                error = null; return new MainTaskAttemptLedgerFileLease(stream);
            }
            catch (IOException) { stream?.Dispose(); error = "main-task-attempt-file-lock-busy"; return null; }
            catch (UnauthorizedAccessException) { stream?.Dispose(); error = "main-task-attempt-file-lock-unavailable"; return null; }
        }
    }
}

/// <summary>One optional exclusive sibling-lock handle. Dispose releases it; no waiting or stale takeover.</summary>
public sealed class MainTaskAttemptLedgerFileLease : IDisposable
{
    private FileStream? _stream;
    internal MainTaskAttemptLedgerFileLease(FileStream stream) => _stream = stream;
    public void Dispose() => Interlocked.Exchange(ref _stream, null)?.Dispose();
}
