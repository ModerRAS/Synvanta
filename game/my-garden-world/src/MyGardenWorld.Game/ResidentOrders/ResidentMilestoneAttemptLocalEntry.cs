using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.ResidentOrders;

namespace MyGardenWorld.Game.ResidentOrders;

/// <summary>
/// Default-off local entry point for the resident-milestone attempt ledger. The live store holds the
/// recent attempts; monthly archive shards hold terminal entries that have been archived out of it.
/// Registration alone never reads, writes or reserves anything: callers invoke
/// <see cref="Archive(string)"/> or <see cref="ReserveNext(string,int,long,out long)"/> explicitly.
/// </summary>
public sealed class ResidentMilestoneAttemptLocalEntry
{
    private readonly IResidentMilestoneAttemptStore _liveStore;
    private readonly IResidentMilestoneAttemptArchiveResolver _archiveResolver;

    public ResidentMilestoneAttemptLocalEntry(IResidentMilestoneAttemptStore liveStore, IResidentMilestoneAttemptArchiveResolver archiveResolver)
    {
        _liveStore = liveStore ?? throw new ArgumentNullException(nameof(liveStore));
        _archiveResolver = archiveResolver ?? throw new ArgumentNullException(nameof(archiveResolver));
    }

    public ResidentMilestoneAttemptArchiveCoordinator.ArchiveOutcome Archive(string currentDayKey)
        => ResidentMilestoneAttemptArchiveCoordinator.Archive(_liveStore, _archiveResolver, currentDayKey);

    /// <summary>Reserves the next attempt for a day key and tier, holding the live lease first and
    /// then every known monthly shard lease in ascending month order so no archive can change while
    /// the high-water mark is computed. The next AttemptId is the maximum across the live ledger and
    /// every archive shard plus one; a Confirmed entry for the same (DayKey, Target) in the live
    /// ledger or any shard is rejected without writing, while archived Rejected entries do not block
    /// a retry. The reservation itself is made through the existing live-ledger rules.</summary>
    public ResidentMilestoneAttemptCoordinator.CoordinatorOutcome ReserveNext(string dayKey, int target, long sentUnixMs, out long attemptId)
    {
        attemptId = 0;
        ILedgerLease? liveLease = null;
        var shardLeases = new List<IDisposable>();
        try
        {
            liveLease = _liveStore.TryAcquireExclusiveLease(out _);
            if (liveLease is null) return ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.Unavailable;
            var read = _liveStore.Read();
            if (read.Status == ResidentMilestoneAttemptFileStatus.Invalid
                || (read.Status == ResidentMilestoneAttemptFileStatus.Valid && read.Ledger is null))
                return ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.Unavailable;
            var liveLedger = read.Ledger ?? ResidentMilestoneAttemptLedger.Empty;
            if (!ResidentMilestoneAttemptRules.IsValid(liveLedger))
                return ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.Unavailable;
            var maxAttemptId = 0L;
            foreach (var entry in liveLedger.Entries) maxAttemptId = Math.Max(maxAttemptId, entry.AttemptId);
            if (liveLedger.Entries.Any(e => e.Phase == ResidentMilestoneAttemptPhase.Confirmed
                    && string.Equals(e.DayKey, dayKey, StringComparison.Ordinal) && e.Target == target))
                return ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.TierAlreadyAttempted;

            IReadOnlyList<string> monthKeys;
            try { monthKeys = _archiveResolver.KnownMonthKeys(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
            { return ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.Unavailable; }

            foreach (var monthKey in monthKeys.OrderBy(m => m, StringComparer.Ordinal))
            {
                IResidentMilestoneAttemptStore shard;
                try { shard = _archiveResolver.ForMonth(monthKey); }
                catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or InvalidOperationException)
                { return ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.Unavailable; }
                if (shard is null) return ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.Unavailable;
                var lease = shard.TryAcquireExclusiveLease(out _);
                if (lease is null) return ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.Unavailable;
                shardLeases.Add(lease);
                var shardRead = shard.Read();
                if (shardRead.Status == ResidentMilestoneAttemptFileStatus.Invalid
                    || (shardRead.Status == ResidentMilestoneAttemptFileStatus.Valid && shardRead.Ledger is null))
                    return ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.Unavailable;
                if (shardRead.Ledger is not null)
                {
                    if (!ResidentMilestoneAttemptRules.IsValid(shardRead.Ledger, ResidentMilestoneAttemptRules.MaxArchivedAttemptsPerMonth))
                        return ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.Unavailable;
                    if (shardRead.Ledger.Entries.Any(e => e.Phase is not (ResidentMilestoneAttemptPhase.Confirmed or ResidentMilestoneAttemptPhase.Rejected)))
                        return ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.Unavailable;
                    if (shardRead.Ledger.Entries.Any(e => e.Phase == ResidentMilestoneAttemptPhase.Confirmed
                            && string.Equals(e.DayKey, dayKey, StringComparison.Ordinal) && e.Target == target))
                        return ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.TierAlreadyAttempted;
                    foreach (var entry in shardRead.Ledger.Entries) maxAttemptId = Math.Max(maxAttemptId, entry.AttemptId);
                }
            }

            if (maxAttemptId == long.MaxValue) return ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.Unavailable;
            var nextAttemptId = maxAttemptId + 1;
            var transition = ResidentMilestoneAttemptRules.Reserve(liveLedger, nextAttemptId, dayKey, target, sentUnixMs);
            if (!transition.Accepted)
            {
                return transition.Reason switch
                {
                    "resident-milestone-attempt-id-already-recorded" => ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.AlreadyRecorded,
                    "resident-milestone-attempt-id-not-increasing" => ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.IdNotIncreasing,
                    "resident-milestone-attempt-tier-already-attempted" => ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.TierAlreadyAttempted,
                    "resident-milestone-attempt-cycle-limit" => ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.CycleLimit,
                    _ => ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.Unavailable,
                };
            }
            if (!TryWriteVerified(_liveStore, transition.State!))
                return ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.Unavailable;
            attemptId = nextAttemptId;
            return ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.Reserved;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        { return ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.Unavailable; }
        finally
        {
            for (var i = shardLeases.Count - 1; i >= 0; i--) shardLeases[i].Dispose();
            liveLease?.Dispose();
        }
    }

    private static bool TryWriteVerified(IResidentMilestoneAttemptStore store, ResidentMilestoneAttemptLedger state)
    {
        try
        {
            store.Write(state);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        { return false; }
        var read = store.Read();
        return read.Status == ResidentMilestoneAttemptFileStatus.Valid && read.Ledger is not null && read.Ledger.Equals(state);
    }
}