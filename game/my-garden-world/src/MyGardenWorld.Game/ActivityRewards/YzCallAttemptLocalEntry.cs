using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.ActivityRewards;

namespace MyGardenWorld.Game.ActivityRewards;

/// <summary>
/// Default-off local entry point for the YzCall attempt ledger. The live store holds recent
/// attempts; monthly archive shards hold Attempted entries archived out of it. Registration
/// alone never reads, writes or reserves anything: callers invoke <see cref="Archive(DateOnly)"/>
/// or <see cref="ReserveNext(long, DateOnly, out long)"/> explicitly. No automatic call,
/// timer or background worker exists.
/// </summary>
public sealed class YzCallAttemptLocalEntry
{
    private readonly IYzCallAttemptStore _liveStore;
    private readonly IYzCallAttemptArchiveResolver _archiveResolver;

    public YzCallAttemptLocalEntry(IYzCallAttemptStore liveStore, IYzCallAttemptArchiveResolver archiveResolver)
    {
        _liveStore = liveStore ?? throw new ArgumentNullException(nameof(liveStore));
        _archiveResolver = archiveResolver ?? throw new ArgumentNullException(nameof(archiveResolver));
    }

    public YzCallAttemptArchiveCoordinator.ArchiveOutcome Archive(DateOnly currentDay)
        => YzCallAttemptArchiveCoordinator.Archive(_liveStore, _archiveResolver, currentDay);

    /// <summary>Reserves the next attempt for a (batchId, period) key, holding the live lease
    /// first and then every known monthly shard lease in ascending month order, inside a single
    /// try, until the live write and its read-back complete. The next AttemptId is the maximum
    /// across the live ledger and every archive shard plus one; a key already recorded in the
    /// live ledger or any shard (including an archived Attempted entry, which permanently
    /// blocks the key) is rejected without writing. The reservation itself is made through the
    /// existing live-ledger rules.</summary>
    public YzCallAttemptCoordinator.CoordinatorOutcome ReserveNext(long batchId, DateOnly period, out long attemptId)
    {
        attemptId = 0;
        var leases = new List<IDisposable>();
        try
        {
            var liveLease = _liveStore.TryAcquireExclusiveLease(out _);
            if (liveLease is null) return YzCallAttemptCoordinator.CoordinatorOutcome.Unavailable;
            leases.Add(liveLease);
            var read = _liveStore.Read();
            if (read.Status == YzCallAttemptFileStatus.Invalid
                || (read.Status == YzCallAttemptFileStatus.Valid && read.Ledger is null))
                return YzCallAttemptCoordinator.CoordinatorOutcome.Unavailable;
            var liveLedger = read.Ledger ?? YzCallAttemptLedger.Empty;
            if (!YzCallAttemptRules.IsValid(liveLedger))
                return YzCallAttemptCoordinator.CoordinatorOutcome.Unavailable;
            var maxAttemptId = 0L;
            foreach (var entry in liveLedger.Entries) maxAttemptId = Math.Max(maxAttemptId, entry.AttemptId);
            if (liveLedger.Entries.Any(e => e.Key.BatchId == batchId && e.Key.Period.Equals(period)))
                return YzCallAttemptCoordinator.CoordinatorOutcome.AlreadyRecorded;

            IReadOnlyList<string> monthKeys;
            try { monthKeys = _archiveResolver.KnownMonthKeys(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
            { return YzCallAttemptCoordinator.CoordinatorOutcome.Unavailable; }

            foreach (var monthKey in monthKeys.OrderBy(m => m, StringComparer.Ordinal))
            {
                IYzCallAttemptStore shard;
                try { shard = _archiveResolver.ForMonth(monthKey); }
                catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or InvalidOperationException)
                { return YzCallAttemptCoordinator.CoordinatorOutcome.Unavailable; }
                if (shard is null) return YzCallAttemptCoordinator.CoordinatorOutcome.Unavailable;
                var lease = shard.TryAcquireExclusiveLease(out _);
                if (lease is null) return YzCallAttemptCoordinator.CoordinatorOutcome.Unavailable;
                leases.Add(lease);
                var shardRead = shard.Read();
                if (shardRead.Status == YzCallAttemptFileStatus.Invalid
                    || (shardRead.Status == YzCallAttemptFileStatus.Valid && shardRead.Ledger is null))
                    return YzCallAttemptCoordinator.CoordinatorOutcome.Unavailable;
                if (shardRead.Ledger is not null)
                {
                    if (!YzCallAttemptRules.IsValid(shardRead.Ledger, YzCallAttemptRules.MaxArchivedAttemptsPerMonth))
                        return YzCallAttemptCoordinator.CoordinatorOutcome.Unavailable;
                    if (shardRead.Ledger.Entries.Any(e => e.Phase != YzCallAttemptPhase.Attempted))
                        return YzCallAttemptCoordinator.CoordinatorOutcome.Unavailable;
                    if (shardRead.Ledger.Entries.Any(e => e.Key.BatchId == batchId && e.Key.Period.Equals(period)))
                        return YzCallAttemptCoordinator.CoordinatorOutcome.AlreadyRecorded;
                    foreach (var shardEntry in shardRead.Ledger.Entries)
                        maxAttemptId = Math.Max(maxAttemptId, shardEntry.AttemptId);
                }
            }

            if (maxAttemptId == long.MaxValue) return YzCallAttemptCoordinator.CoordinatorOutcome.Unavailable;
            var nextAttemptId = maxAttemptId + 1;
            var transition = YzCallAttemptRules.Reserve(liveLedger, nextAttemptId, new YzCallAttemptKey(batchId, period));
            if (!transition.Accepted)
            {
                return transition.Reason switch
                {
                    "yzcall-attempt-id-already-recorded" or "yzcall-attempt-target-already-recorded" => YzCallAttemptCoordinator.CoordinatorOutcome.AlreadyRecorded,
                    "yzcall-attempt-id-not-increasing" => YzCallAttemptCoordinator.CoordinatorOutcome.IdNotIncreasing,
                    _ => YzCallAttemptCoordinator.CoordinatorOutcome.Unavailable,
                };
            }
            if (!TryWriteVerified(_liveStore, transition.State!))
                return YzCallAttemptCoordinator.CoordinatorOutcome.Unavailable;
            attemptId = nextAttemptId;
            return YzCallAttemptCoordinator.CoordinatorOutcome.Reserved;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        { return YzCallAttemptCoordinator.CoordinatorOutcome.Unavailable; }
        finally
        {
            for (var i = leases.Count - 1; i >= 0; i--) leases[i].Dispose();
        }
    }

    private static bool TryWriteVerified(IYzCallAttemptStore store, YzCallAttemptLedger state)
    {
        try { store.Write(state); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException) { return false; }
        var read = store.Read();
        return read.Status == YzCallAttemptFileStatus.Valid && read.Ledger is not null && read.Ledger.Equals(state);
    }
}
