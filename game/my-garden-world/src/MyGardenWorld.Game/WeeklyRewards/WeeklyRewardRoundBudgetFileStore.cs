using System.Text;
using MyGardenWorld.Rules.WeeklyRewards;

namespace MyGardenWorld.Game.WeeklyRewards;

public enum WeeklyRewardRoundBudgetFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record WeeklyRewardRoundBudgetFileRead(WeeklyRewardRoundBudgetFileStatus Status, WeeklyRewardRoundState? State, string? Error);

/// <summary>
/// Explicit-path JSON storage for one pure weekly/growth round budget. No phase is advanced, no claim is dispatched
/// and no evidence is verified here. Optional OS leases only constrain cooperating callers; Write does not take one.
/// </summary>
public sealed class WeeklyRewardRoundBudgetFileStore
{
    private readonly string _path;
    private readonly object _gate = new();

    public WeeklyRewardRoundBudgetFileStore(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit weekly round budget path is required.", nameof(path));
        _path = Path.GetFullPath(path);
    }

    public string FullPath => _path;

    public WeeklyRewardRoundBudgetFileRead Read()
    {
        lock (_gate)
        {
            try
            {
                var text = File.ReadAllText(_path, Encoding.UTF8);
                return WeeklyRewardRoundBudgetCodec.TryDeserialize(text, out var state, out var error)
                    ? new(WeeklyRewardRoundBudgetFileStatus.Valid, state, null)
                    : new(WeeklyRewardRoundBudgetFileStatus.Invalid, null, error ?? "weekly-round-file-invalid");
            }

            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            { return new(WeeklyRewardRoundBudgetFileStatus.Missing, null, null); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { return new(WeeklyRewardRoundBudgetFileStatus.Invalid, null, "weekly-round-file-read-failed"); }
        }
    }

    public void Write(WeeklyRewardRoundState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var json = WeeklyRewardRoundBudgetCodec.Serialize(state);
        lock (_gate)
        {
            if (Directory.Exists(_path)) throw new IOException("Write target path is a directory.");
            var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Weekly round budget path has no parent directory.");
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

    public WeeklyRewardRoundBudgetFileLease? TryAcquireExclusiveLease(out string? error)
    {
        lock (_gate)
        {
            FileStream? stream = null;
            try
            {
                var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Weekly round budget path has no parent directory.");
                Directory.CreateDirectory(directory);
                stream = new FileStream(_path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
                error = null; return new WeeklyRewardRoundBudgetFileLease(stream);
            }
            catch (IOException) { stream?.Dispose(); error = "weekly-round-file-lock-busy"; return null; }
            catch (UnauthorizedAccessException) { stream?.Dispose(); error = "weekly-round-file-lock-unavailable"; return null; }
        }
    }
}

/// <summary>One optional exclusive sibling-file lock. Dispose releases it; no waiting or stale takeover.</summary>
public sealed class WeeklyRewardRoundBudgetFileLease : IDisposable
{
    private FileStream? _stream;
    internal WeeklyRewardRoundBudgetFileLease(FileStream stream) => _stream = stream;
    public void Dispose() => Interlocked.Exchange(ref _stream, null)?.Dispose();
}
