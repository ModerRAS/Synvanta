using System.Collections.Immutable;
using MyGardenWorld.Game.GardenWater;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.GardenWater;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class FreeWaterAttemptArchiveCoordinatorTests
{
    private static FreeWaterAttemptEntry Entry(long id, string dayKey, long slot, FreeWaterAttemptPhase phase, int rejection = FreeWaterAttemptRules.NoRejection)
        => new(id, dayKey, slot, 1000 + id, phase, rejection);

    private static FreeWaterAttemptLedger Ledger(params FreeWaterAttemptEntry[] entries) => new(entries.ToImmutableArray());

    [Fact]
    public void archive_moves_prior_day_terminal_entries_to_month_shard_and_trims_live()
    {
        var live = new InMemoryStore(Ledger(
            Entry(1, "2026-12-27", 1, FreeWaterAttemptPhase.Confirmed),
            Entry(2, "2026-12-27", 2, FreeWaterAttemptPhase.Rejected, (int)FreeWaterRejectionCategory.ServerRejected),
            Entry(3, "2026-12-28", 3, FreeWaterAttemptPhase.Confirmed)));
        var shard = new InMemoryStore();
        Assert.Equal(FreeWaterAttemptArchiveCoordinator.ArchiveOutcome.Archived,
            FreeWaterAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.Equal(new long[] { 3 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 1, 2 }, shard.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void archive_treats_missing_shard_as_empty_and_creates_it()
    {
        var live = new InMemoryStore(Ledger(Entry(1, "2026-12-27", 1, FreeWaterAttemptPhase.Confirmed)));
        var shard = new InMemoryStore(null);
        Assert.Equal(FreeWaterAttemptArchiveCoordinator.ArchiveOutcome.Archived,
            FreeWaterAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.True(shard.Wrote);
        Assert.Equal(new long[] { 1 }, shard.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Empty(live.Ledger!.Entries);
    }

    [Fact]
    public void archive_no_archivable_entries_writes_nothing()
    {
        var live = new InMemoryStore(Ledger(
            Entry(1, "2026-12-27", 1, FreeWaterAttemptPhase.Reserved),
            Entry(2, "2026-12-28", 2, FreeWaterAttemptPhase.Confirmed)));
        var shard = new InMemoryStore();
        Assert.Equal(FreeWaterAttemptArchiveCoordinator.ArchiveOutcome.NoArchivableEntries,
            FreeWaterAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.False(live.Wrote);
        Assert.False(shard.Wrote);
    }

    [Fact]
    public void archive_invalid_current_day_key_and_invalid_live_are_unavailable_zero_write()
    {
        var live = new InMemoryStore(Ledger(Entry(1, "2026-12-27", 1, FreeWaterAttemptPhase.Confirmed)));
        var shard = new InMemoryStore();
        foreach (var bad in new string?[] { "2026-2-3", "2026-02-30", " ", null })
        {
            Assert.Equal(FreeWaterAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
                FreeWaterAttemptArchiveCoordinator.Archive(live, _ => shard, bad));
        }
        Assert.False(live.Wrote); Assert.False(shard.Wrote);
        var invalidLive = new InMemoryStore(Ledger(Entry(1, "2026-12-27", 1, FreeWaterAttemptPhase.Confirmed))) { ReturnInvalid = true };
        Assert.Equal(FreeWaterAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            FreeWaterAttemptArchiveCoordinator.Archive(invalidLive, _ => shard, "2026-12-28"));
        Assert.False(shard.Wrote);
    }

    [Fact]
    public void archive_dirty_phase_shard_unavailable_zero_write()
    {
        var live = new InMemoryStore(Ledger(Entry(2, "2026-12-27", 2, FreeWaterAttemptPhase.Confirmed)));
        var shard = new InMemoryStore(Ledger(Entry(1, "2026-12-27", 1, FreeWaterAttemptPhase.Pending)));
        Assert.Equal(FreeWaterAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            FreeWaterAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.False(live.Wrote); Assert.False(shard.Wrote);
    }

    [Fact]
    public void archive_business_key_conflict_unavailable_zero_write()
    {
        var live = new InMemoryStore(Ledger(Entry(2, "2026-12-27", 1, FreeWaterAttemptPhase.Confirmed)));
        var shard = new InMemoryStore(Ledger(Entry(1, "2026-12-27", 1, FreeWaterAttemptPhase.Confirmed)));
        Assert.Equal(FreeWaterAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            FreeWaterAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.False(live.Wrote); Assert.False(shard.Wrote);
    }

    [Fact]
    public void archive_identical_entry_retry_is_idempotent()
    {
        var entry = Entry(1, "2026-12-27", 1, FreeWaterAttemptPhase.Confirmed);
        var live = new InMemoryStore(Ledger(entry));
        var shard = new InMemoryStore(Ledger(entry));
        Assert.Equal(FreeWaterAttemptArchiveCoordinator.ArchiveOutcome.Archived,
            FreeWaterAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.Empty(live.Ledger!.Entries);
        Assert.Equal(new long[] { 1 }, shard.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void archive_multi_month_isolation_writes_only_target_months()
    {
        var live = new InMemoryStore(Ledger(
            Entry(1, "2026-11-30", 1, FreeWaterAttemptPhase.Confirmed),
            Entry(2, "2026-12-27", 2, FreeWaterAttemptPhase.Confirmed),
            Entry(3, "2026-12-28", 3, FreeWaterAttemptPhase.Confirmed)));
        var shards = new Dictionary<string, InMemoryStore>();
        InMemoryStore Shard(string month) => shards.TryGetValue(month, out var s) ? s : shards[month] = new InMemoryStore();
        Assert.Equal(FreeWaterAttemptArchiveCoordinator.ArchiveOutcome.Archived,
            FreeWaterAttemptArchiveCoordinator.Archive(live, Shard, "2026-12-28"));
        Assert.Equal(new long[] { 1 }, shards["2026-11"].Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 2 }, shards["2026-12"].Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(2, shards.Count);
        Assert.Equal(new long[] { 3 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void archive_month_capacity_500_boundary_and_501_unavailable_zero_write()
    {
        var fill499 = Enumerable.Range(1, 499).Select(i => Entry(i, "2026-12-" + ((i % 28) + 1).ToString("00", System.Globalization.CultureInfo.InvariantCulture), i, FreeWaterAttemptPhase.Confirmed)).ToArray();
        var shard499 = new InMemoryStore(Ledger(fill499));
        var liveOk = new InMemoryStore(Ledger(Entry(500, "2026-12-01", 500, FreeWaterAttemptPhase.Confirmed)));
        Assert.Equal(FreeWaterAttemptArchiveCoordinator.ArchiveOutcome.Archived,
            FreeWaterAttemptArchiveCoordinator.Archive(liveOk, _ => shard499, "2026-12-29"));
        Assert.Equal(500, shard499.Ledger!.Entries.Length);
        var fill500 = Enumerable.Range(1, 500).Select(i => Entry(i, "2026-12-" + ((i % 28) + 1).ToString("00", System.Globalization.CultureInfo.InvariantCulture), i, FreeWaterAttemptPhase.Confirmed)).ToArray();
        var shardFull = new InMemoryStore(Ledger(fill500));
        var live501 = new InMemoryStore(Ledger(Entry(501, "2026-12-01", 501, FreeWaterAttemptPhase.Confirmed)));
        Assert.Equal(FreeWaterAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            FreeWaterAttemptArchiveCoordinator.Archive(live501, _ => shardFull, "2026-12-29"));
        Assert.False(live501.Wrote); Assert.False(shardFull.Wrote);
        Assert.Equal(500, shardFull.Ledger!.Entries.Length);
    }

    [Fact]
    public void archive_lease_held_shard_or_live_unavailable_zero_write()
    {
        var live = new InMemoryStore(Ledger(Entry(1, "2026-12-27", 1, FreeWaterAttemptPhase.Confirmed)));
        var shard = new InMemoryStore();
        using (shard.TryAcquireExclusiveLease(out _))
        {
            Assert.Equal(FreeWaterAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
                FreeWaterAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        }
        Assert.False(live.Wrote); Assert.False(shard.Wrote);
        using (live.TryAcquireExclusiveLease(out _))
        {
            Assert.Equal(FreeWaterAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
                FreeWaterAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        }
        Assert.False(shard.Wrote);
    }

    [Fact]
    public void archive_write_failure_unavailable_and_live_untouched_when_shard_fails()
    {
        var live = new InMemoryStore(Ledger(Entry(1, "2026-12-27", 1, FreeWaterAttemptPhase.Confirmed)));
        var shard = new InMemoryStore() { FailWrite = true };
        Assert.Equal(FreeWaterAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            FreeWaterAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.False(live.Wrote);
        Assert.Equal(new long[] { 1 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void archive_live_readback_mismatch_unavailable()
    {
        var live = new InMemoryStore(Ledger(Entry(1, "2026-12-27", 1, FreeWaterAttemptPhase.Confirmed))) { MismatchAfterWrite = true };
        var shard = new InMemoryStore();
        Assert.Equal(FreeWaterAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            FreeWaterAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
    }

    private sealed class InMemoryStore : IFreeWaterAttemptStore
    {
        private readonly object _gate = new();
        private FreeWaterAttemptLedger? _ledger;
        private bool _leaseHeld;
        public InMemoryStore(FreeWaterAttemptLedger? ledger = null) => _ledger = ledger;
        public bool FailWrite { get; set; }
        public bool ReturnInvalid { get; set; }
        public bool MismatchAfterWrite { get; set; }
        public bool Wrote { get; private set; }
        public FreeWaterAttemptLedger? Ledger { get { lock (_gate) return _ledger; } }
        public FreeWaterAttemptFileRead Read()
        {
            lock (_gate)
            {
                if (ReturnInvalid) return new(FreeWaterAttemptFileStatus.Invalid, null, "invalid");
                if (Wrote && MismatchAfterWrite && _ledger is not null)
                    return new(FreeWaterAttemptFileStatus.Valid, new FreeWaterAttemptLedger(_ledger.Entries.Add(new FreeWaterAttemptEntry(9999, "2026-12-28", 9999, 1, FreeWaterAttemptPhase.Confirmed, FreeWaterAttemptRules.NoRejection))), null);
                return _ledger is null
                    ? new(FreeWaterAttemptFileStatus.Missing, null, null)
                    : new(FreeWaterAttemptFileStatus.Valid, _ledger, null);
            }
        }
        public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage)
        {
            lock (_gate)
            {
                if (_leaseHeld) { errorMessage = "held"; return null; }
                _leaseHeld = true; errorMessage = null;
                return new MemoryLease(() => { lock (_gate) _leaseHeld = false; });
            }
        }
        public bool Write(FreeWaterAttemptLedger? ledger)
        {
            if (FailWrite || ledger is null) return false;
            lock (_gate) { _ledger = ledger; Wrote = true; }
            return true;
        }
        private sealed class MemoryLease(Action release) : ILedgerLease
        {
            private bool _released;
            public void Dispose() { if (_released) return; _released = true; release(); }
        }
    }
}
