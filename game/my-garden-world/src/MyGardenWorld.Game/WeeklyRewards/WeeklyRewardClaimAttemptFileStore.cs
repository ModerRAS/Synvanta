using System.Text;
using MyGardenWorld.Rules.WeeklyRewards;

namespace MyGardenWorld.Game.WeeklyRewards;

public enum WeeklyRewardClaimAttemptFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record WeeklyRewardClaimAttemptFileRead(WeeklyRewardClaimAttemptFileStatus Status, WeeklyRewardClaimAttemptLedger? Ledger, string? Error);

/// <summary>
/// Explicit-path atomic file storage for the pure weekly-reward claim attempt ledger. Never sends a request,
/// observes a receipt or advances a phase on its own; Read and Write never acquire a lease automatically.
/// </summary>
public sealed class WeeklyRewardClaimAttemptFileStore
{
    private readonly string _path;
    private readonly object _gate = new();

    public WeeklyRewardClaimAttemptFileStore(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit weekly-reward claim attempt path is required.", nameof(path));
        _path = Path.GetFullPath(path);
    }

    public string FullPath => _path;

    public WeeklyRewardClaimAttemptFileRead Read()
    {
        lock (_gate)
        {
            try
            {
                var text = File.ReadAllText(_path, Encoding.UTF8);
                return WeeklyRewardClaimAttemptCodec.TryDeserialize(text, out var ledger, out var error)
                    ? new(WeeklyRewardClaimAttemptFileStatus.Valid, ledger, null)
                    : new(WeeklyRewardClaimAttemptFileStatus.Invalid, null, error ?? "weekly-reward-claim-attempt-file-invalid");
            }

            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            { return new(WeeklyRewardClaimAttemptFileStatus.Missing, null, null); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { return new(WeeklyRewardClaimAttemptFileStatus.Invalid, null, "weekly-reward-claim-attempt-file-read-failed"); }
        }
    }

    public void Write(WeeklyRewardClaimAttemptLedger ledger)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        var json = WeeklyRewardClaimAttemptCodec.Serialize(ledger);
        lock (_gate)
        {
            if (Directory.Exists(_path)) throw new IOException("Write target path is a directory.");
            var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Weekly-reward claim attempt path has no parent directory.");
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

    public WeeklyRewardClaimAttemptFileLease? TryAcquireExclusiveLease(out string? error)
    {
        lock (_gate)
        {
            FileStream? stream = null;
            try
            {
                var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Weekly-reward claim attempt path has no parent directory.");
                Directory.CreateDirectory(directory);
                stream = new FileStream(_path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
                error = null; return new WeeklyRewardClaimAttemptFileLease(stream);
            }
            catch (IOException) { stream?.Dispose(); error = "weekly-reward-claim-attempt-file-lock-busy"; return null; }
            catch (UnauthorizedAccessException) { stream?.Dispose(); error = "weekly-reward-claim-attempt-file-lock-unavailable"; return null; }
        }
    }
}

/// <summary>One optional exclusive sibling lock for cooperating callers. Dispose releases it; no waiting or force.</summary>
public sealed class WeeklyRewardClaimAttemptFileLease : IDisposable
{
    private FileStream? _stream;
    internal WeeklyRewardClaimAttemptFileLease(FileStream stream) => _stream = stream;
    public void Dispose() => Interlocked.Exchange(ref _stream, null)?.Dispose();
}