using System.Text;
using MyGardenWorld.Rules.WeeklyRewards;

namespace MyGardenWorld.Game.WeeklyRewards;

public enum WeeklyRewardActionCooldownFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record WeeklyRewardActionCooldownFileRead(WeeklyRewardActionCooldownFileStatus Status, WeeklyRewardActionCooldown? Cooldown, string? Error);

/// <summary>
/// Explicit-path storage for one identity-bound weekly/growth failure cooldown. It does not record rejections or
/// clear on expiry. Optional OS leases are cooperative only; Write does not acquire one automatically.
/// </summary>
public sealed class WeeklyRewardActionCooldownFileStore
{
    private readonly string _path;
    private readonly object _gate = new();

    public WeeklyRewardActionCooldownFileStore(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit weekly cooldown path is required.", nameof(path));
        _path = Path.GetFullPath(path);
    }

    public string FullPath => _path;

    public WeeklyRewardActionCooldownFileRead Read()
    {
        lock (_gate)
        {
            try
            {
                var text = File.ReadAllText(_path, Encoding.UTF8);
                return WeeklyRewardActionCooldownCodec.TryDeserialize(text, out var cooldown, out var error)
                    ? new(WeeklyRewardActionCooldownFileStatus.Valid, cooldown, null)
                    : new(WeeklyRewardActionCooldownFileStatus.Invalid, null, error ?? "weekly-cooldown-file-invalid");
            }

            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            { return new(WeeklyRewardActionCooldownFileStatus.Missing, null, null); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { return new(WeeklyRewardActionCooldownFileStatus.Invalid, null, "weekly-cooldown-file-read-failed"); }
        }
    }

    public void Write(WeeklyRewardActionCooldown cooldown)
    {
        ArgumentNullException.ThrowIfNull(cooldown);
        var json = WeeklyRewardActionCooldownCodec.Serialize(cooldown);
        lock (_gate)
        {
            if (Directory.Exists(_path)) throw new IOException("Write target path is a directory.");
            var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Weekly cooldown path has no parent directory.");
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

    public WeeklyRewardActionCooldownFileLease? TryAcquireExclusiveLease(out string? error)
    {
        lock (_gate)
        {
            FileStream? stream = null;
            try
            {
                var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Weekly cooldown path has no parent directory.");
                Directory.CreateDirectory(directory);
                stream = new FileStream(_path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
                error = null; return new WeeklyRewardActionCooldownFileLease(stream);
            }
            catch (IOException) { stream?.Dispose(); error = "weekly-cooldown-file-lock-busy"; return null; }
            catch (UnauthorizedAccessException) { stream?.Dispose(); error = "weekly-cooldown-file-lock-unavailable"; return null; }
        }
    }
}

/// <summary>One optional exclusive sibling lock for cooperating callers. Dispose releases it; no waiting or force.</summary>
public sealed class WeeklyRewardActionCooldownFileLease : IDisposable
{
    private FileStream? _stream;
    internal WeeklyRewardActionCooldownFileLease(FileStream stream) => _stream = stream;
    public void Dispose() => Interlocked.Exchange(ref _stream, null)?.Dispose();
}
