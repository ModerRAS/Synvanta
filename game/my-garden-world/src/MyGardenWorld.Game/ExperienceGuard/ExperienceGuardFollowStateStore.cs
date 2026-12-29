using MyGardenWorld.Rules.ExperienceGuard;

using MyGardenWorld.Game.LedgerStorage;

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
            switch (LedgerFileStoreEngine.TryReadText(_path, out var text))
            {
                case LedgerFileReadKind.Missing:
                    return new(ExperienceGuardFollowStateFileStatus.Missing, null, null);
                case LedgerFileReadKind.Invalid:
                    return new(ExperienceGuardFollowStateFileStatus.Invalid, null, "experience-guard-follow-file-read-failed");
                default:
                    return ExperienceGuardFollowStateCodec.TryDeserialize(text!, out var state, out var error)
                        ? new(ExperienceGuardFollowStateFileStatus.Valid, state, null)
                        : new(ExperienceGuardFollowStateFileStatus.Invalid, null, error ?? "experience-guard-follow-file-invalid");
            }
        }
    }

    public void Write(ExperienceGuardFollowState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var json = ExperienceGuardFollowStateCodec.Serialize(state);
        lock (_gate)
        {
            if (!LedgerFileStoreEngine.TryWriteTextAtomic(_path, json)) throw new IOException("Write failed.");
        }
    }

public ExperienceGuardFollowStateFileLease? TryAcquireExclusiveLease(out string? error)
    {
        lock (_gate)
        {
            var stream = LedgerFileStoreEngine.TryAcquireExclusiveLock(_path, "experience-guard-follow-file", out error);
            return stream is null ? null : new ExperienceGuardFollowStateFileLease(stream);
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
