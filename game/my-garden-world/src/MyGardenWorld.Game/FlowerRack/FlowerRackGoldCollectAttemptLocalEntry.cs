using MyGardenWorld.Rules.FlowerRack;

namespace MyGardenWorld.Game.FlowerRack;

/// <summary>Default-off, explicit local entry point for flower-rack gold-collect attempt archiving
/// and high-water attempt-id reservation. Nothing invokes it automatically: the host only registers
/// it, and a caller must call <see cref="Archive"/> or <see cref="ReserveNext"/> explicitly.
/// Archiving never sends a request and never advances a phase; reserving only records a write-intent
/// in the live ledger, exactly like <see cref="FlowerRackGoldCollectAttemptCoordinator.Reserve"/>.
///
/// Attempt ids are strictly increasing across the whole history, not just the live ledger:
/// archiving moves entries out of the live ledger, so the live maximum alone would let a new
/// reservation reuse an archived id. <see cref="ReserveNext"/> therefore holds the live lease first
/// and then every known shard lease in ascending month-key order (the same live-first order the
/// archive coordinator uses), reads the live ledger and every known shard while all leases are held,
/// rejects a (DayKey, CollectKey) already present in live or any shard, and reserves max + 1.
/// A concurrent call that cannot take a lease reports Unavailable and writes nothing.</summary>
public sealed class FlowerRackGoldCollectAttemptLocalEntry
{
    /// <summary>Unified outcome for both explicit entry points: archive outcomes
    /// (<see cref="Archived"/>, <see cref="NoArchivableEntries"/>, <see cref="Unavailable"/>)
    /// and reserve outcomes (<see cref="Reserved"/>, <see cref="CollectDayAlreadyAttempted"/>,
    /// <see cref="AlreadyRecorded"/>, <see cref="IdNotIncreasing"/>, <see cref="Unavailable"/>).</summary>
    public enum EntryOutcome
    {
        Archived = 0,
        NoArchivableEntries = 1,
        Unavailable = 2,
        Reserved = 3,
        CollectDayAlreadyAttempted = 4,
        AlreadyRecorded = 5,
        IdNotIncreasing = 6,
    }

    private readonly IFlowerRackGoldCollectAttemptStore _live;
    private readonly IFlowerRackGoldCollectAttemptArchiveResolver _archives;

    public FlowerRackGoldCollectAttemptLocalEntry(IFlowerRackGoldCollectAttemptStore live, IFlowerRackGoldCollectAttemptArchiveResolver archives)
    {
        _live = live ?? throw new ArgumentNullException(nameof(live));
        _archives = archives ?? throw new ArgumentNullException(nameof(archives));
    }

    public EntryOutcome Archive(string? currentDayKey)
        => FlowerRackGoldCollectAttemptArchiveCoordinator.Archive(_live, _archives.ForMonth, currentDayKey) switch
        {
            FlowerRackGoldCollectAttemptArchiveCoordinator.ArchiveOutcome.Archived => EntryOutcome.Archived,
            FlowerRackGoldCollectAttemptArchiveCoordinator.ArchiveOutcome.NoArchivableEntries => EntryOutcome.NoArchivableEntries,
            _ => EntryOutcome.Unavailable,
        };

    public EntryOutcome ReserveNext(
        string dayKey, string collectKey, int plannedMatureGold, long sentUnixMs, out long attemptId)
    {
        attemptId = 0;
        if (!FlowerRackGoldCollectAttemptRules.IsCanonicalDayKey(dayKey)
            || string.IsNullOrWhiteSpace(collectKey) || plannedMatureGold <= 0 || sentUnixMs < 0)
            return EntryOutcome.Unavailable;

        var liveLease = Acquire(_live);
        if (liveLease is null) return EntryOutcome.Unavailable;
        var shardLeases = new List<IDisposable>();
        try
        {
            var shards = new List<IFlowerRackGoldCollectAttemptStore>();
            foreach (var monthKey in _archives.KnownMonthKeys().OrderBy(k => k, StringComparer.Ordinal))
            {
                var shard = Resolve(monthKey);
                if (shard is null) return EntryOutcome.Unavailable;
                var lease = Acquire(shard);
                if (lease is null) return EntryOutcome.Unavailable;
                shardLeases.Add(lease);
                shards.Add(shard);
            }

            // Single pass: read each store exactly once while all leases are held, validate
            // every non-null ledger, and collect the high-water mark and duplicate business
            // keys from that one read. A shard is an archive, so it must additionally contain
            // only terminal (Confirmed/Rejected) entries. Any invalid or non-terminal read
            // fails closed: Unavailable, attemptId stays 0, nothing is written.
            var liveRead = Read(_live);
            if (liveRead is null || liveRead.Status == FlowerRackGoldCollectAttemptFileStatus.Invalid)
                return EntryOutcome.Unavailable;
            if (liveRead.Ledger is not null && !FlowerRackGoldCollectAttemptRules.IsValid(liveRead.Ledger))
                return EntryOutcome.Unavailable;
            var liveLedger = liveRead.Ledger ?? FlowerRackGoldCollectAttemptLedger.Empty;

            long max = 0;
            if (liveLedger.Entries.Length > 0) max = liveLedger.Entries.Max(e => e.AttemptId);
            if (liveLedger.Entries.Any(e => e.DayKey == dayKey && e.CollectKey == collectKey))
                return EntryOutcome.CollectDayAlreadyAttempted;
            foreach (var shard in shards)
            {
                var shardRead = Read(shard);
                if (shardRead is null || shardRead.Status == FlowerRackGoldCollectAttemptFileStatus.Invalid)
                    return EntryOutcome.Unavailable;
                if (shardRead.Ledger is not null)
                {
                    if (!IsTerminalArchiveLedger(shardRead.Ledger))
                        return EntryOutcome.Unavailable;
                    if (shardRead.Ledger.Entries.Length > 0)
                        max = Math.Max(max, shardRead.Ledger.Entries.Max(e => e.AttemptId));
                    if (shardRead.Ledger.Entries.Any(e => e.DayKey == dayKey && e.CollectKey == collectKey))
                        return EntryOutcome.CollectDayAlreadyAttempted;
                }
            }

            if (max == long.MaxValue) return EntryOutcome.Unavailable;
            var nextId = max + 1;
            var transition = FlowerRackGoldCollectAttemptRules.Reserve(liveLedger, nextId, dayKey, collectKey, plannedMatureGold, sentUnixMs);
            if (!transition.Accepted)
            {
                return transition.Reason switch
                {
                    "flower-rack-gold-collect-attempt-id-already-recorded" => EntryOutcome.AlreadyRecorded,
                    "flower-rack-gold-collect-attempt-id-not-increasing" => EntryOutcome.IdNotIncreasing,
                    "flower-rack-gold-collect-attempt-collect-day-already-attempted" => EntryOutcome.CollectDayAlreadyAttempted,
                    _ => EntryOutcome.Unavailable,
                };
            }
            if (!TryWriteAndVerify(_live, transition.State))
                return EntryOutcome.Unavailable;
            attemptId = nextId;
            return EntryOutcome.Reserved;
        }
        catch (Exception ex) when (IsExpectedStoreException(ex))
        {
            return EntryOutcome.Unavailable;
        }
        finally
        {
            for (var i = shardLeases.Count - 1; i >= 0; i--) shardLeases[i].Dispose();
            liveLease.Dispose();
        }
    }

    private static bool IsTerminalArchiveLedger(FlowerRackGoldCollectAttemptLedger ledger)
        => FlowerRackGoldCollectAttemptRules.IsValid(ledger)
            && ledger.Entries.All(e => e.Phase is FlowerRackGoldCollectAttemptPhase.Confirmed or FlowerRackGoldCollectAttemptPhase.Rejected);

    private static bool IsExpectedStoreException(Exception ex)
        => ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException;

    private static IDisposable? Acquire(IFlowerRackGoldCollectAttemptStore store)
    {
        try { return store.TryAcquireExclusiveLease(out _); }
        catch (Exception ex) when (IsExpectedStoreException(ex)) { return null; }
    }

    private IFlowerRackGoldCollectAttemptStore? Resolve(string monthKey)
    {
        try { return _archives.ForMonth(monthKey); }
        catch (Exception ex) when (IsExpectedStoreException(ex)) { return null; }
    }

    private static FlowerRackGoldCollectAttemptFileRead? Read(IFlowerRackGoldCollectAttemptStore store)
    {
        try { return store.Read(); }
        catch (Exception ex) when (IsExpectedStoreException(ex)) { return null; }
    }

    private static bool TryWriteAndVerify(IFlowerRackGoldCollectAttemptStore store, FlowerRackGoldCollectAttemptLedger state)
    {
        try
        {
            store.Write(state);
            var read = store.Read();
            return read.Status == FlowerRackGoldCollectAttemptFileStatus.Valid && read.Ledger is not null && read.Ledger.Equals(state);
        }
        catch (Exception ex) when (IsExpectedStoreException(ex)) { return false; }
    }
}