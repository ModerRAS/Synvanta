using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Game.CyclicStory;

/// <summary>
/// Default-off local entry point for the cyclic-story attempt ledger. The live store holds
/// recent attempts; per-period archive shards hold terminal entries archived out of it
/// under caller-declared closed period keys. Registration alone never reads, writes or
/// reserves anything: callers invoke <see cref="Archive(IReadOnlyCollection{string})"/>
/// or <see cref="ReserveNext(long, string, long, out long)"/> explicitly. No automatic
/// call, timer or background worker exists.
/// </summary>
public sealed class CyclicStoryAttemptLocalEntry
{
    private readonly ICyclicStoryAttemptStore _liveStore;
    private readonly ICyclicStoryAttemptArchiveResolver _archiveResolver;

    public CyclicStoryAttemptLocalEntry(ICyclicStoryAttemptStore liveStore, ICyclicStoryAttemptArchiveResolver archiveResolver)
    {
        _liveStore = liveStore ?? throw new ArgumentNullException(nameof(liveStore));
        _archiveResolver = archiveResolver ?? throw new ArgumentNullException(nameof(archiveResolver));
    }

    public CyclicStoryAttemptArchiveCoordinator.ArchiveOutcome Archive(IReadOnlyCollection<string> closedPeriodKeys)
        => CyclicStoryAttemptArchiveCoordinator.Archive(_liveStore, _archiveResolver, closedPeriodKeys);

    /// <summary>Reserves the next attempt for a (batchId, periodKey, orderIdx) key, holding
    /// the live lease first and then every known per-period shard lease in ascending
    /// decoded period-key order, inside a single try, until the live write and its
    /// read-back complete. The next AttemptId is the maximum across the live ledger and
    /// every archive shard plus one; a key already recorded in the live ledger or any
    /// shard (including an archived terminal entry, which permanently blocks the key)
    /// is rejected without writing. The reservation itself is made through the existing
    /// live-ledger rules.</summary>
    public CyclicStoryAttemptCoordinatorResult ReserveNext(long batchId, string? periodKey, long orderIdx, out long attemptId)
    {
        attemptId = 0;
        var leases = new List<IDisposable>();
        try
        {
            var liveLease = _liveStore.TryAcquireExclusiveLease(out _);
            if (liveLease is null) return Unavailable("cyclic-story-attempt-file-lock-unavailable");
            leases.Add(liveLease);
            var read = _liveStore.Read();
            if (read.Status == CyclicStoryAttemptFileStatus.Invalid
                || (read.Status == CyclicStoryAttemptFileStatus.Valid && read.Ledger is null))
                return Unavailable("cyclic-story-attempt-file-invalid");
            var liveLedger = read.Ledger ?? CyclicStoryAttemptLedger.Empty;
            if (!CyclicStoryAttemptRules.IsValid(liveLedger))
                return Unavailable("cyclic-story-attempt-state-invalid");
            var maxAttemptId = 0L;
            foreach (var entry in liveLedger.Entries) maxAttemptId = Math.Max(maxAttemptId, entry.AttemptId);
            if (liveLedger.Entries.Any(e => e.Key.BatchId == batchId && e.Key.PeriodKey == periodKey && e.Key.OrderIdx == orderIdx))
                return new(CyclicStoryAttemptCoordinatorStatus.Rejected, "cyclic-story-attempt-target-already-recorded", liveLedger);

            IReadOnlyList<string> periodKeys;
            try { periodKeys = _archiveResolver.KnownPeriodKeys(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
            { return Unavailable("cyclic-story-attempt-archive-unavailable"); }

            foreach (var knownPeriodKey in periodKeys.OrderBy(k => k, StringComparer.Ordinal))
            {
                ICyclicStoryAttemptStore shard;
                try { shard = _archiveResolver.ForPeriod(knownPeriodKey); }
                catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or InvalidOperationException)
                { return Unavailable("cyclic-story-attempt-archive-unavailable"); }
                if (shard is null) return Unavailable("cyclic-story-attempt-archive-unavailable");
                var lease = shard.TryAcquireExclusiveLease(out _);
                if (lease is null) return Unavailable("cyclic-story-attempt-file-lock-unavailable");
                leases.Add(lease);
                var shardRead = shard.Read();
                if (shardRead.Status == CyclicStoryAttemptFileStatus.Invalid
                    || (shardRead.Status == CyclicStoryAttemptFileStatus.Valid && shardRead.Ledger is null))
                    return Unavailable("cyclic-story-attempt-file-invalid");
                if (shardRead.Ledger is not null)
                {
                    if (!CyclicStoryAttemptRules.IsValid(shardRead.Ledger, CyclicStoryAttemptRules.MaxArchivedAttemptsPerPeriod))
                        return Unavailable("cyclic-story-attempt-state-invalid");
                    if (shardRead.Ledger.Entries.Any(e => e.Phase is not (CyclicStoryAttemptPhase.Confirmed
                            or CyclicStoryAttemptPhase.BusinessRejected)))
                        return Unavailable("cyclic-story-attempt-state-invalid");
                    if (shardRead.Ledger.Entries.Any(e => e.Key.BatchId == batchId && e.Key.PeriodKey == periodKey && e.Key.OrderIdx == orderIdx))
                        return new(CyclicStoryAttemptCoordinatorStatus.Rejected, "cyclic-story-attempt-target-already-recorded", liveLedger);
                    foreach (var shardEntry in shardRead.Ledger.Entries)
                        maxAttemptId = Math.Max(maxAttemptId, shardEntry.AttemptId);
                }
            }

            if (maxAttemptId == long.MaxValue) return Unavailable("cyclic-story-attempt-id-overflow");
            var nextAttemptId = maxAttemptId + 1;
            var transition = CyclicStoryAttemptRules.Reserve(liveLedger, nextAttemptId, new CyclicStoryAttemptKey(batchId, periodKey!, orderIdx));
            if (!transition.Accepted)
                return new(CyclicStoryAttemptCoordinatorStatus.Rejected, transition.Reason, liveLedger);
            if (!TryWriteVerified(_liveStore, transition.State!))
                return Unavailable("cyclic-story-attempt-persist-unverified");
            attemptId = nextAttemptId;
            return new(CyclicStoryAttemptCoordinatorStatus.Applied, transition.Reason, transition.State);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        { return Unavailable("cyclic-story-attempt-persist-failed"); }
        finally
        {
            for (var i = leases.Count - 1; i >= 0; i--) leases[i].Dispose();
        }
    }

    private static bool TryWriteVerified(ICyclicStoryAttemptStore store, CyclicStoryAttemptLedger state)
    {
        try { store.Write(state); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException) { return false; }
        var read = store.Read();
        return read.Status == CyclicStoryAttemptFileStatus.Valid && read.Ledger is not null && read.Ledger.Equals(state);
    }

    private static CyclicStoryAttemptCoordinatorResult Unavailable(string reason)
        => new(CyclicStoryAttemptCoordinatorStatus.Unavailable, reason, null);
}
