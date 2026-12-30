using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Game.CyclicStory;

/// <summary>
/// Default-off local entry point for the cyclic-note attempt ledger. The live store holds
/// recent attempts; per-period archive shards hold terminal entries archived out of it
/// under caller-declared closed period keys. Registration alone never reads, writes or
/// reserves anything: callers invoke <see cref="Archive(IReadOnlyCollection{string})"/>
/// or <see cref="ReserveNext(long, string, long, out long)"/> explicitly. No automatic
/// call, timer or background worker exists.
/// </summary>
public sealed class CyclicNoteAttemptLocalEntry
{
    private readonly ICyclicNoteAttemptStore _liveStore;
    private readonly ICyclicNoteAttemptArchiveResolver _archiveResolver;

    public CyclicNoteAttemptLocalEntry(ICyclicNoteAttemptStore liveStore, ICyclicNoteAttemptArchiveResolver archiveResolver)
    {
        _liveStore = liveStore ?? throw new ArgumentNullException(nameof(liveStore));
        _archiveResolver = archiveResolver ?? throw new ArgumentNullException(nameof(archiveResolver));
    }

    public CyclicNoteAttemptArchiveCoordinator.ArchiveOutcome Archive(IReadOnlyCollection<string> closedPeriodKeys)
        => CyclicNoteAttemptArchiveCoordinator.Archive(_liveStore, _archiveResolver, closedPeriodKeys);

    /// <summary>Reserves the next attempt for a (batchId, periodKey, taskId) key, holding
    /// the live lease first and then every known per-period shard lease in ascending
    /// decoded period-key order, inside a single try, until the live write and its
    /// read-back complete. The next AttemptId is the maximum across the live ledger and
    /// every archive shard plus one; a key already recorded in the live ledger or any
    /// shard (including an archived terminal entry, which permanently blocks the key)
    /// is rejected without writing. The reservation itself is made through the existing
    /// live-ledger rules.</summary>
    public CyclicNoteAttemptCoordinatorResult ReserveNext(long batchId, string? periodKey, long taskId, out long attemptId)
    {
        attemptId = 0;
        var leases = new List<IDisposable>();
        try
        {
            var liveLease = _liveStore.TryAcquireExclusiveLease(out _);
            if (liveLease is null) return Unavailable("cyclic-note-attempt-file-lock-unavailable");
            leases.Add(liveLease);
            var read = _liveStore.Read();
            if (read.Status == CyclicNoteAttemptFileStatus.Invalid
                || (read.Status == CyclicNoteAttemptFileStatus.Valid && read.Ledger is null))
                return Unavailable("cyclic-note-attempt-file-invalid");
            var liveLedger = read.Ledger ?? CyclicNoteAttemptLedger.Empty;
            if (!CyclicNoteAttemptRules.IsValid(liveLedger))
                return Unavailable("cyclic-note-attempt-state-invalid");
            var maxAttemptId = 0L;
            foreach (var entry in liveLedger.Entries) maxAttemptId = Math.Max(maxAttemptId, entry.AttemptId);
            if (liveLedger.Entries.Any(e => e.Key.BatchId == batchId && e.Key.PeriodKey == periodKey && e.Key.TaskId == taskId))
                return new(CyclicNoteAttemptCoordinatorStatus.Rejected, "cyclic-note-attempt-target-already-recorded", liveLedger);

            IReadOnlyList<string> periodKeys;
            try { periodKeys = _archiveResolver.KnownPeriodKeys(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
            { return Unavailable("cyclic-note-attempt-archive-unavailable"); }

            foreach (var knownPeriodKey in periodKeys.OrderBy(k => k, StringComparer.Ordinal))
            {
                ICyclicNoteAttemptStore shard;
                try { shard = _archiveResolver.ForPeriod(knownPeriodKey); }
                catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or InvalidOperationException)
                { return Unavailable("cyclic-note-attempt-archive-unavailable"); }
                if (shard is null) return Unavailable("cyclic-note-attempt-archive-unavailable");
                var lease = shard.TryAcquireExclusiveLease(out _);
                if (lease is null) return Unavailable("cyclic-note-attempt-file-lock-unavailable");
                leases.Add(lease);
                var shardRead = shard.Read();
                if (shardRead.Status == CyclicNoteAttemptFileStatus.Invalid
                    || (shardRead.Status == CyclicNoteAttemptFileStatus.Valid && shardRead.Ledger is null))
                    return Unavailable("cyclic-note-attempt-file-invalid");
                if (shardRead.Ledger is not null)
                {
                    if (!CyclicNoteAttemptRules.IsValid(shardRead.Ledger, CyclicNoteAttemptRules.MaxArchivedAttemptsPerPeriod))
                        return Unavailable("cyclic-note-attempt-state-invalid");
                    if (shardRead.Ledger.Entries.Any(e => e.Phase is not (CyclicNoteAttemptPhase.Confirmed
                            or CyclicNoteAttemptPhase.BusinessRejected or CyclicNoteAttemptPhase.Abandoned)))
                        return Unavailable("cyclic-note-attempt-state-invalid");
                    if (shardRead.Ledger.Entries.Any(e => e.Key.BatchId == batchId && e.Key.PeriodKey == periodKey && e.Key.TaskId == taskId))
                        return new(CyclicNoteAttemptCoordinatorStatus.Rejected, "cyclic-note-attempt-target-already-recorded", liveLedger);
                    foreach (var shardEntry in shardRead.Ledger.Entries)
                        maxAttemptId = Math.Max(maxAttemptId, shardEntry.AttemptId);
                }
            }

            if (maxAttemptId == long.MaxValue) return Unavailable("cyclic-note-attempt-id-overflow");
            var nextAttemptId = maxAttemptId + 1;
            var transition = CyclicNoteAttemptRules.Reserve(liveLedger, nextAttemptId, new CyclicNoteAttemptKey(batchId, periodKey!, taskId));
            if (!transition.Accepted)
                return new(CyclicNoteAttemptCoordinatorStatus.Rejected, transition.Reason, liveLedger);
            if (!TryWriteVerified(_liveStore, transition.State!))
                return Unavailable("cyclic-note-attempt-persist-unverified");
            attemptId = nextAttemptId;
            return new(CyclicNoteAttemptCoordinatorStatus.Applied, transition.Reason, transition.State);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        { return Unavailable("cyclic-note-attempt-persist-failed"); }
        finally
        {
            for (var i = leases.Count - 1; i >= 0; i--) leases[i].Dispose();
        }
    }

    private static bool TryWriteVerified(ICyclicNoteAttemptStore store, CyclicNoteAttemptLedger state)
    {
        try { store.Write(state); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException) { return false; }
        var read = store.Read();
        return read.Status == CyclicNoteAttemptFileStatus.Valid && read.Ledger is not null && read.Ledger.Equals(state);
    }

    private static CyclicNoteAttemptCoordinatorResult Unavailable(string reason)
        => new(CyclicNoteAttemptCoordinatorStatus.Unavailable, reason, null);
}