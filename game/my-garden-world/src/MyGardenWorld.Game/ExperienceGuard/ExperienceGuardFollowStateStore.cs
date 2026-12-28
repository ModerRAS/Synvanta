using System.Text;
using MyGardenWorld.Rules.ExperienceGuard;

namespace MyGardenWorld.Game.ExperienceGuard;

public enum ExperienceGuardFollowStateFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record ExperienceGuardFollowStateFileRead(ExperienceGuardFollowStateFileStatus Status, ExperienceGuardFollowState? State, string? Error);

/// <summary>Explicit-path atomic file storage for the immutable follow-mode guard state. Read and Write never
/// observe levels, evaluate the safety valve or dispatch actions.</summary>
public sealed class ExperienceGuardFollowStateStore
{
    private readonly string _path;
    private readonly object _gate = new();

    public ExperienceGuardFollowStateStore(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit follow-state path is required.", nameof(path));
        _path = Path.GetFullPath(path);
    }

    public string FullPath => _path;

    public ExperienceGuardFollowStateFileRead Read()
    {
        lock (_gate)
        {
            if (Directory.Exists(_path)) return new(ExperienceGuardFollowStateFileStatus.Invalid, null, "experience-guard-follow-file-read-failed");
            if (!File.Exists(_path)) return new(ExperienceGuardFollowStateFileStatus.Missing, null, null);
            try
            {
                var text = File.ReadAllText(_path, Encoding.UTF8);
                return ExperienceGuardFollowStateCodec.TryDeserialize(text, out var state, out var error)
                    ? new(ExperienceGuardFollowStateFileStatus.Valid, state, null)
                    : new(ExperienceGuardFollowStateFileStatus.Invalid, null, error ?? "experience-guard-follow-file-invalid");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { return new(ExperienceGuardFollowStateFileStatus.Invalid, null, "experience-guard-follow-file-read-failed"); }
        }
    }

    public void Write(ExperienceGuardFollowState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var json = ExperienceGuardFollowStateCodec.Serialize(state);
        lock (_gate)
        {
            var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("Follow-state path has no parent directory.");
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
            }
            finally
            {
                try { if (File.Exists(temporary)) File.Delete(temporary); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    public ExperienceGuardFollowStateFileLease? TryAcquireExclusiveLease(out string? error)
    {
        lock (_gate)
        {
            FileStream? stream = null;
            try
            {
                var directory = Path.GetDirectoryName(_path) ?? throw new InvalidOperationException("ExperienceGuard follow state path has no parent directory.");
                Directory.CreateDirectory(directory);
                stream = new FileStream(_path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
                error = null; return new ExperienceGuardFollowStateFileLease(stream);
            }
            catch (IOException) { stream?.Dispose(); error = "experience-guard-follow-file-lock-busy"; return null; }
            catch (UnauthorizedAccessException) { stream?.Dispose(); error = "experience-guard-follow-file-lock-unavailable"; return null; }
        }
    }
}

/// <summary>One optional exclusive sibling lock for cooperating callers. Dispose releases it; no waiting or force.</summary>
public sealed class ExperienceGuardFollowStateFileLease : IDisposable
{
    private FileStream? _stream;
    internal ExperienceGuardFollowStateFileLease(FileStream stream) => _stream = stream;
    public void Dispose() => Interlocked.Exchange(ref _stream, null)?.Dispose();
}
