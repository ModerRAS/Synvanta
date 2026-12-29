using MyGardenWorld.Rules.ExperienceGuard;

using MyGardenWorld.Game.LedgerStorage;
using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.ExperienceGuard;

public enum ExperienceGuardFollowStateFileStatus { Missing = 0, Valid = 1, Invalid = 2 }

public sealed record ExperienceGuardFollowStateFileRead(ExperienceGuardFollowStateFileStatus Status, ExperienceGuardFollowState? State, string? Error);

/// <summary>Explicit-path atomic file storage for the immutable follow-mode guard state. Read and Write never
/// observe levels, evaluate the safety valve or dispatch actions.</summary>
public sealed class ExperienceGuardFollowStateStore : IExperienceGuardFollowStateStore
{
    private readonly string _path;
    private readonly IAtomicLedgerStorage _storage;
    private readonly object _gate = new();

    public ExperienceGuardFollowStateStore(string path, IAtomicLedgerStorage storage)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit follow-state path is required.", nameof(path));
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _path = _storage.NormalizePath(path);
    }

    public string FullPath => _path;

    public ExperienceGuardFollowStateFileRead Read()
    {
        lock (_gate)
        {
            switch (_storage.TryReadText(_path, out var text))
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
            if (!_storage.TryWriteTextAtomic(_path, json)) throw new IOException("Write failed.");
        }
    }

public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage)
    {
        lock (_gate)
        {
            var lease = _storage.TryAcquireExclusiveLock(_path, "experience-guard-follow-file", out errorMessage);
            return lease is null ? null : new ExperienceGuardFollowStateFileLease(lease);
        }
    }
}

/// <summary>One optional exclusive sibling lock for cooperating callers. Dispose releases it; no waiting or force.</summary>
public sealed class ExperienceGuardFollowStateFileLease : ILedgerLease
{
    private ILedgerLease? _lease;
    internal ExperienceGuardFollowStateFileLease(ILedgerLease lease) => _lease = lease;
    public void Dispose() => Interlocked.Exchange(ref _lease, null)?.Dispose();
}
