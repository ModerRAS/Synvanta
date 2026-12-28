using System.Text;
using MyGardenWorld.Rules.PalaceOrders;

namespace MyGardenWorld.Game.PalaceOrders;

public enum MainTaskRewardRoundFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record MainTaskRewardRoundFileRead(MainTaskRewardRoundFileStatus Status, MainTaskRewardRoundState? State, string? Error);

/// <summary>Explicit-path atomic file storage for the main-task reward round budget. Read and Write never
/// reserve, settle, roll or dispatch claims.</summary>
public sealed class MainTaskRewardRoundFileStore
{
    private readonly string _path;
    private readonly object _gate = new();

    public MainTaskRewardRoundFileStore(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit round budget path is required.", nameof(path));
        _path = Path.GetFullPath(path);
    }

    public string FullPath => _path;

    public MainTaskRewardRoundFileRead Read()
    {
        lock (_gate)
        {
            try
            {
                var text = File.ReadAllText(_path, Encoding.UTF8);
                return MainTaskRewardRoundCodec.TryDeserialize(text, out var state, out var error)
                    ? new(MainTaskRewardRoundFileStatus.Valid, state, null)
                    : new(MainTaskRewardRoundFileStatus.Invalid, null, error ?? "main-task-round-file-invalid");
            }

            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            { return new(MainTaskRewardRoundFileStatus.Missing, null, null); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { return new(MainTaskRewardRoundFileStatus.Invalid, null, "main-task-round-file-read-failed"); }
        }
    }

    public void Write(MainTaskRewardRoundState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var json = MainTaskRewardRoundCodec.Serialize(state);
        lock (_gate)
        {
            if (Directory.Exists(_path)) throw new IOException("Write target path is a directory.");
            var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Round budget path has no parent directory.");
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

    public MainTaskRewardRoundFileLease? TryAcquireExclusiveLease(out string? error)
    {
        lock (_gate)
        {
            FileStream? stream = null;
            try
            {
                var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Round budget path has no parent directory.");
                Directory.CreateDirectory(directory);
                stream = new FileStream(_path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
                error = null;
                return new MainTaskRewardRoundFileLease(stream);
            }
            catch (IOException) { stream?.Dispose(); error = "main-task-round-ledger-lock-busy"; return null; }
            catch (UnauthorizedAccessException) { stream?.Dispose(); error = "main-task-round-ledger-lock-unavailable"; return null; }
        }
    }
}

/// <summary>One optional OS exclusive sibling lock handle. Dispose releases it; no waiting or stale takeover.</summary>
public sealed class MainTaskRewardRoundFileLease : IDisposable
{
    private FileStream? _stream;
    internal MainTaskRewardRoundFileLease(FileStream stream) => _stream = stream;
    public void Dispose() => Interlocked.Exchange(ref _stream, null)?.Dispose();
}