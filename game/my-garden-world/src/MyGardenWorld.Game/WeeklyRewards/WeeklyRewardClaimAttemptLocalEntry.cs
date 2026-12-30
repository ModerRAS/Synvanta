using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.WeeklyRewards;

namespace MyGardenWorld.Game.WeeklyRewards;

/// <summary>
/// Default-off local entry point for the weekly-reward claim attempt ledger. The live
/// store holds recent attempts; per-week archive shards hold terminal entries archived
/// out of it under caller-declared closed week keys. Registration alone never reads,
/// writes or reserves anything: callers invoke <see cref="Archive(IReadOnlyCollection{string})"/>
/// or <see cref="ReserveNext(string, WeeklyRewardClaimFamily, string, long, out long)"/>
/// explicitly. No automatic call, timer or background worker exists.
/// </summary>
public sealed class WeeklyRewardClaimAttemptLocalEntry
{
    private readonly IWeeklyRewardClaimAttemptStore _liveStore;
    private readonly IWeeklyRewardClaimAttemptArchiveResolver _archiveResolver;

    public WeeklyRewardClaimAttemptLocalEntry(IWeeklyRewardClaimAttemptStore liveStore, IWeeklyRewardClaimAttemptArchiveResolver archiveResolver)
    {
        _liveStore = liveStore ?? throw new ArgumentNullException(nameof(liveStore));
        _archiveResolver = archiveResolver ?? throw new ArgumentNullException(nameof(archiveResolver));
    }

    public WeeklyRewardClaimAttemptArchiveCoordinator.ArchiveOutcome Archive(IReadOnlyCollection<string> closedWeekKeys)
        => WeeklyRewardClaimAttemptArchiveCoordinator.Archive(_liveStore, _archiveResolver, closedWeekKeys);

    /// <summary>Reserves the next attempt for a (weekKey, claimKey) key, holding the live
    /// lease first and then every known per-week shard lease in ascending decoded
    /// week-key order, inside a single try, until the live write and its read-back
    /// complete. The next AttemptId is the maximum across the live ledger and every
    /// archive shard plus one; a key already recorded in the live ledger or any shard
    /// (including an archived terminal entry, which permanently blocks the key) is
    /// rejected without writing. The reservation itself is made through the existing
    /// live-ledger rules.</summary>
    public WeeklyRewardClaimAttemptCoordinator.CoordinatorOutcome ReserveNext(string weekKey, WeeklyRewardClaimFamily family, string claimKey, long sentUnixMs, out long attemptId)
    {
        attemptId = 0;
        var leases = new List<IDisposable>();
        try
        {
            var liveLease = _liveStore.TryAcquireExclusiveLease(out _);
            if (liveLease is null) return WeeklyRewardClaimAttemptCoordinator.CoordinatorOutcome.Unavailable;
            leases.Add(liveLease);
            var read = _liveStore.Read();
            if (read.Status == WeeklyRewardClaimAttemptFileStatus.Invalid
                || (read.Status == WeeklyRewardClaimAttemptFileStatus.Valid && read.Ledger is null))
                return WeeklyRewardClaimAttemptCoordinator.CoordinatorOutcome.Unavailable;
            var liveLedger = read.Ledger ?? WeeklyRewardClaimAttemptLedger.Empty;
            if (!WeeklyRewardClaimAttemptRules.IsValid(liveLedger))
                return WeeklyRewardClaimAttemptCoordinator.CoordinatorOutcome.Unavailable;
            var maxAttemptId = 0L;
            foreach (var entry in liveLedger.Entries) maxAttemptId = Math.Max(maxAttemptId, entry.AttemptId);
            if (liveLedger.Entries.Any(e => e.WeekKey == weekKey && e.ClaimKey == claimKey))
                return WeeklyRewardClaimAttemptCoordinator.CoordinatorOutcome.ClaimWeekAlreadyAttempted;

            IReadOnlyList<string> periodKeys;
            try { periodKeys = _archiveResolver.KnownPeriodKeys(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
            { return WeeklyRewardClaimAttemptCoordinator.CoordinatorOutcome.Unavailable; }

            foreach (var periodKey in periodKeys.OrderBy(k => k, StringComparer.Ordinal))
            {
                IWeeklyRewardClaimAttemptStore shard;
                try { shard = _archiveResolver.ForPeriod(periodKey); }
                catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or InvalidOperationException)
                { return WeeklyRewardClaimAttemptCoordinator.CoordinatorOutcome.Unavailable; }
                if (shard is null) return WeeklyRewardClaimAttemptCoordinator.CoordinatorOutcome.Unavailable;
                var lease = shard.TryAcquireExclusiveLease(out _);
                if (lease is null) return WeeklyRewardClaimAttemptCoordinator.CoordinatorOutcome.Unavailable;
                leases.Add(lease);
                var shardRead = shard.Read();
                if (shardRead.Status == WeeklyRewardClaimAttemptFileStatus.Invalid
                    || (shardRead.Status == WeeklyRewardClaimAttemptFileStatus.Valid && shardRead.Ledger is null))
                    return WeeklyRewardClaimAttemptCoordinator.CoordinatorOutcome.Unavailable;
                if (shardRead.Ledger is not null)
                {
                    if (!WeeklyRewardClaimAttemptRules.IsValid(shardRead.Ledger, WeeklyRewardClaimAttemptRules.MaxArchivedAttemptsPerPeriod))
                        return WeeklyRewardClaimAttemptCoordinator.CoordinatorOutcome.Unavailable;
                    if (shardRead.Ledger.Entries.Any(e => e.Phase is not (WeeklyRewardClaimAttemptPhase.Confirmed or WeeklyRewardClaimAttemptPhase.Rejected)))
                        return WeeklyRewardClaimAttemptCoordinator.CoordinatorOutcome.Unavailable;
                    if (shardRead.Ledger.Entries.Any(e => e.WeekKey == weekKey && e.ClaimKey == claimKey))
                        return WeeklyRewardClaimAttemptCoordinator.CoordinatorOutcome.ClaimWeekAlreadyAttempted;
                    foreach (var shardEntry in shardRead.Ledger.Entries)
                        maxAttemptId = Math.Max(maxAttemptId, shardEntry.AttemptId);
                }
            }

            if (maxAttemptId == long.MaxValue) return WeeklyRewardClaimAttemptCoordinator.CoordinatorOutcome.Unavailable;
            var nextAttemptId = maxAttemptId + 1;
            var transition = WeeklyRewardClaimAttemptRules.Reserve(liveLedger, nextAttemptId, weekKey, family, claimKey, sentUnixMs);
            if (!transition.Accepted)
            {
                return transition.Reason switch
                {
                    "weekly-reward-claim-attempt-id-already-recorded" => WeeklyRewardClaimAttemptCoordinator.CoordinatorOutcome.AlreadyRecorded,
                    "weekly-reward-claim-attempt-id-not-increasing" => WeeklyRewardClaimAttemptCoordinator.CoordinatorOutcome.IdNotIncreasing,
                    "weekly-reward-claim-attempt-claim-week-already-attempted" => WeeklyRewardClaimAttemptCoordinator.CoordinatorOutcome.ClaimWeekAlreadyAttempted,
                    _ => WeeklyRewardClaimAttemptCoordinator.CoordinatorOutcome.Unavailable,
                };
            }
            if (!TryWriteVerified(_liveStore, transition.State!))
                return WeeklyRewardClaimAttemptCoordinator.CoordinatorOutcome.Unavailable;
            attemptId = nextAttemptId;
            return WeeklyRewardClaimAttemptCoordinator.CoordinatorOutcome.Reserved;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        { return WeeklyRewardClaimAttemptCoordinator.CoordinatorOutcome.Unavailable; }
        finally
        {
            for (var i = leases.Count - 1; i >= 0; i--) leases[i].Dispose();
        }
    }

    private static bool TryWriteVerified(IWeeklyRewardClaimAttemptStore store, WeeklyRewardClaimAttemptLedger state)
    {
        try { store.Write(state); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException) { return false; }
        var read = store.Read();
        return read.Status == WeeklyRewardClaimAttemptFileStatus.Valid && read.Ledger is not null && read.Ledger.Equals(state);
    }
}