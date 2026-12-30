using MyGardenWorld.Rules.Pearl;

namespace MyGardenWorld.Game.Pearl;

/// <summary>
/// Default-off local entry point for the pearl daily-free attempt ledger. The live store holds the
/// recent attempts; monthly archive shards hold terminal entries that have been archived out of it.
/// Registration alone never reads, writes or reserves anything: callers invoke
/// <see cref="Archive(string)"/> or <see cref="ReserveNext(string,long,out long)"/> explicitly.
/// </summary>
public sealed class PearlDailyFreeAttemptLocalEntry
{
    private readonly IPearlDailyFreeAttemptStore _liveStore;
    private readonly IPearlDailyFreeAttemptArchiveResolver _archiveResolver;

    public PearlDailyFreeAttemptLocalEntry(IPearlDailyFreeAttemptStore liveStore, IPearlDailyFreeAttemptArchiveResolver archiveResolver)
    {
        _liveStore = liveStore ?? throw new ArgumentNullException(nameof(liveStore));
        _archiveResolver = archiveResolver ?? throw new ArgumentNullException(nameof(archiveResolver));
    }

    public PearlDailyFreeAttemptArchiveCoordinator.ArchiveOutcome Archive(string currentDayKey)
        => PearlDailyFreeAttemptArchiveCoordinator.Archive(_liveStore, _archiveResolver, currentDayKey);

    /// <summary>Reserves the next attempt for a day key, holding the live lease first and then every
/// known monthly shard lease in ascending month order so no archive can change while the high-water
/// mark is computed. The next AttemptId is the maximum across the live ledger and every archive
/// shard plus one; a day key already recorded in the live ledger or any shard is rejected without
/// writing. The reservation itself is made through the existing live-ledger rules.</summary>
    public PearlDailyFreeAttemptCoordinator.CoordinatorOutcome ReserveNext(string dayKey, long sentUnixMs, out long attemptId)
    {
        attemptId = 0;
        try
        {
            using var liveLease = _liveStore.TryAcquireExclusiveLease(out _);
            if (liveLease is null) return PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.Unavailable;
            var read = _liveStore.Read();
            if (read.Status == PearlDailyFreeAttemptFileStatus.Invalid
                || (read.Status == PearlDailyFreeAttemptFileStatus.Valid && read.Ledger is null))
                return PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.Unavailable;
            var liveLedger = read.Ledger ?? PearlDailyFreeAttemptLedger.Empty;
            if (!PearlDailyFreeAttemptRules.IsValid(liveLedger))
                return PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.Unavailable;
            var maxAttemptId = 0L;
            foreach (var entry in liveLedger.Entries) maxAttemptId = Math.Max(maxAttemptId, entry.AttemptId);
            if (liveLedger.Entries.Any(e => string.Equals(e.DayKey, dayKey, StringComparison.Ordinal)))
                return PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.DayAlreadyAttempted;

            IReadOnlyList<string> monthKeys;
            try { monthKeys = _archiveResolver.KnownMonthKeys(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
            { return PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.Unavailable; }

            var leases = new List<IDisposable>();
            try
            {
                foreach (var monthKey in monthKeys.OrderBy(m => m, StringComparer.Ordinal))
                {
                    IPearlDailyFreeAttemptStore shard;
                    try { shard = _archiveResolver.ForMonth(monthKey); }
                    catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or InvalidOperationException)
                    { return PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.Unavailable; }
                    if (shard is null) return PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.Unavailable;
                    var lease = shard.TryAcquireExclusiveLease(out _);
                    if (lease is null) return PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.Unavailable;
                    leases.Add(lease);
                    var shardRead = shard.Read();
                    if (shardRead.Status == PearlDailyFreeAttemptFileStatus.Invalid
                        || (shardRead.Status == PearlDailyFreeAttemptFileStatus.Valid && shardRead.Ledger is null))
                        return PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.Unavailable;
                    if (shardRead.Ledger is not null)
                    {
                        if (!PearlDailyFreeAttemptRules.IsValid(shardRead.Ledger, PearlDailyFreeAttemptRules.MaxArchivedAttemptsPerMonth))
                            return PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.Unavailable;
                        if (shardRead.Ledger.Entries.Any(e => e.Phase is not (PearlDailyFreeAttemptPhase.Confirmed or PearlDailyFreeAttemptPhase.Rejected)))
                            return PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.Unavailable;
                        if (shardRead.Ledger.Entries.Any(e => string.Equals(e.DayKey, dayKey, StringComparison.Ordinal)))
                            return PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.DayAlreadyAttempted;
                        foreach (var entry in shardRead.Ledger.Entries) maxAttemptId = Math.Max(maxAttemptId, entry.AttemptId);
                    }
                }
            }
            finally
            {
                foreach (var lease in leases) lease.Dispose();
            }

            if (maxAttemptId == long.MaxValue) return PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.Unavailable;
            var nextAttemptId = maxAttemptId + 1;
            var transition = PearlDailyFreeAttemptRules.Reserve(liveLedger, nextAttemptId, dayKey, sentUnixMs);
            if (!transition.Accepted)
            {
                return transition.Reason switch
                {
                    "pearl-daily-free-attempt-attempt-id-already-recorded" => PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.AlreadyRecorded,
                    "pearl-daily-free-attempt-id-not-increasing" => PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.IdNotIncreasing,
                    "pearl-daily-free-attempt-day-already-attempted" => PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.DayAlreadyAttempted,
                    _ => PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.Unavailable,
                };
            }
            if (!TryWriteVerified(_liveStore, transition.State!))
                return PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.Unavailable;
            attemptId = nextAttemptId;
            return PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.Reserved;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        { return PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.Unavailable; }
    }

    private static bool TryWriteVerified(IPearlDailyFreeAttemptStore store, PearlDailyFreeAttemptLedger state)
    {
        try
        {
            if (!store.Write(state)) return false;
            var read = store.Read();
            return read.Status == PearlDailyFreeAttemptFileStatus.Valid && read.Ledger is not null
                && read.Ledger.Entries.SequenceEqual(state.Entries);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        { return false; }
    }
}
