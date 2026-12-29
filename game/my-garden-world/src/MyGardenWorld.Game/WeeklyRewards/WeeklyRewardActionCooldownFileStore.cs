using MyGardenWorld.Rules.WeeklyRewards;

using MyGardenWorld.Game.LedgerStorage;
using MyGardenWorld.Game.Persistence;



namespace MyGardenWorld.Game.WeeklyRewards;



public enum WeeklyRewardActionCooldownFileStatus { Missing = 0, Valid = 1, Invalid = 2 }



public sealed record WeeklyRewardActionCooldownFileRead(WeeklyRewardActionCooldownFileStatus Status, WeeklyRewardActionCooldown? Cooldown, string? Error);



/// <summary>

/// Explicit-path storage for one identity-bound weekly/growth failure cooldown. It does not record rejections or

/// clear on expiry. Optional OS leases are cooperative only; Write does not acquire one automatically.

/// </summary>

public sealed class WeeklyRewardActionCooldownFileStore : IWeeklyRewardActionCooldownStore

{

    private readonly string _path;
    private readonly IAtomicLedgerStorage _storage;

    private readonly object _gate = new();



    public WeeklyRewardActionCooldownFileStore(string path, IAtomicLedgerStorage storage)

    {

        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A nonblank explicit weekly cooldown path is required.");

        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _path = _storage.NormalizePath(path);

    }



    public string FullPath => _path;



    public WeeklyRewardActionCooldownFileRead Read()

    {

        lock (_gate)

        {

            switch (_storage.TryReadText(_path, out var text))

            {

                case LedgerFileReadKind.Missing: return new(WeeklyRewardActionCooldownFileStatus.Missing, null, null);

                case LedgerFileReadKind.Invalid: return new(WeeklyRewardActionCooldownFileStatus.Invalid, null, "weekly-cooldown-file-read-failed");

                default:

                    return WeeklyRewardActionCooldownCodec.TryDeserialize(text!, out var Cooldown, out var error)

                        ? new(WeeklyRewardActionCooldownFileStatus.Valid, Cooldown, null)

                        : new(WeeklyRewardActionCooldownFileStatus.Invalid, null, error ?? "weekly-cooldown-file-invalid");

            }

        }

    }



    public void Write(WeeklyRewardActionCooldown cooldown)

    {
        ArgumentNullException.ThrowIfNull(cooldown);

        var json = WeeklyRewardActionCooldownCodec.Serialize(cooldown);

        lock (_gate)

        {

            if (Directory.Exists(_path)) throw new IOException("Write target path is a directory.");

            if (!_storage.TryWriteTextAtomic(_path, json)) throw new IOException("Write failed.");

        }

    }



    public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage)

    {

        lock (_gate)

        {

            var lease = _storage.TryAcquireExclusiveLock(_path, "weekly-cooldown-file", out errorMessage);

            return lease is null ? null : new WeeklyRewardActionCooldownFileLease(lease);

        }

    }

}



/// <summary>One optional exclusive sibling lock for cooperating callers. Dispose releases it; no waiting or force.</summary>

public sealed class WeeklyRewardActionCooldownFileLease : ILedgerLease

{

    private ILedgerLease? _lease;

    internal WeeklyRewardActionCooldownFileLease(ILedgerLease lease) => _lease = lease;

    public void Dispose() => Interlocked.Exchange(ref _lease, null)?.Dispose();

}

