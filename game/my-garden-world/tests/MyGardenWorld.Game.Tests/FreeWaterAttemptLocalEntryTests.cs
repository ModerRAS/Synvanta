using System.Collections.Immutable;
using MyGardenWorld.Game.GardenWater;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.GardenWater;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class FreeWaterAttemptLocalEntryTests
{
    private static FreeWaterAttemptEntry Entry(long id, string dayKey, long slot, FreeWaterAttemptPhase phase, int rejection = FreeWaterAttemptRules.NoRejection)
        => new(id, dayKey, slot, 1000 + id, phase, rejection);

    private static FreeWaterAttemptLedger Ledger(params FreeWaterAttemptEntry[] entries) => new(entries.ToImmutableArray());

    private static FreeWaterAttemptLocalEntry EntryPoint(IFreeWaterAttemptStore live, Dictionary<string, InMemoryStore> shards)
        => new(live, new MemoryResolver(shards));

    [Fact]
    public void reserve_next_uses_highest_id_across_live_and_all_shards()
    {
        var live = new InMemoryStore(Ledger(Entry(10, "2026-12-28", 0, FreeWaterAttemptPhase.Reserved)));
        var shards = new Dictionary<string, InMemoryStore>
        {
            ["2026-11"] = new InMemoryStore(Ledger(Entry(500, "2026-11-30", 1, FreeWaterAttemptPhase.Confirmed))),
            ["2026-12"] = new InMemoryStore(Ledger(Entry(499, "2026-12-01", 1, FreeWaterAttemptPhase.Confirmed))),
        };
        var entry = EntryPoint(live, shards);
        Assert.Equal(FreeWaterAttemptCoordinator.CoordinatorOutcome.Reserved, entry.ReserveNext("2026-12-29", 0, 2000, out var attemptId));
        Assert.Equal(501, attemptId);
        Assert.Equal(501, live.Ledger!.Entries[^1].AttemptId);
    }

    [Fact]
    public void reserve_next_rejects_business_key_already_in_shard_without_writing()
    {
        var live = new InMemoryStore();
        var shards = new Dictionary<string, InMemoryStore>
        { ["2026-11"] = new InMemoryStore(Ledger(Entry(1, "2026-11-30", 3, FreeWaterAttemptPhase.Confirmed))) };
        var entry = EntryPoint(live, shards);
        Assert.Equal(FreeWaterAttemptCoordinator.CoordinatorOutcome.SlotDayAlreadyAttempted,
            entry.ReserveNext("2026-11-30", 3, 2000, out var attemptId));
        Assert.Equal(0, attemptId);
        Assert.False(live.Wrote);
    }

    [Fact]
    public void reserve_next_rejects_business_key_already_in_live_without_writing()
    {
        var live = new InMemoryStore(Ledger(Entry(1, "2026-12-28", 3, FreeWaterAttemptPhase.Reserved)));
        var entry = EntryPoint(live, new Dictionary<string, InMemoryStore>());
        Assert.Equal(FreeWaterAttemptCoordinator.CoordinatorOutcome.SlotDayAlreadyAttempted,
            entry.ReserveNext("2026-12-28", 3, 2000, out _));
        Assert.False(live.Wrote);
    }

    [Fact]
    public void reserve_next_rejects_non_canonical_day_key()
    {
        var entry = EntryPoint(new InMemoryStore(), new Dictionary<string, InMemoryStore>());
        long attemptId = -1;
        foreach (var bad in new string?[] { "2026-2-3", "2026-02-30", " ", " 2026-12-28", "2026-12-28 ", null })
            Assert.Equal(FreeWaterAttemptCoordinator.CoordinatorOutcome.Unavailable, entry.ReserveNext(bad, 0, 2000, out attemptId));
        Assert.Equal(0, attemptId);
    }

    [Fact]
    public void reserve_next_unavailable_when_shard_lease_held_or_shard_invalid()
    {
        var live = new InMemoryStore();
        var shard = new InMemoryStore(Ledger(Entry(1, "2026-11-30", 1, FreeWaterAttemptPhase.Confirmed)));
        var entry = EntryPoint(live, new Dictionary<string, InMemoryStore> { ["2026-11"] = shard });
        using (shard.TryAcquireExclusiveLease(out _))
        {
            Assert.Equal(FreeWaterAttemptCoordinator.CoordinatorOutcome.Unavailable, entry.ReserveNext("2026-12-29", 0, 2000, out _));
        }
        Assert.False(live.Wrote);
        var invalidShard = new InMemoryStore() { ReturnInvalid = true };
        var entry2 = EntryPoint(live, new Dictionary<string, InMemoryStore> { ["2026-11"] = invalidShard });
        Assert.Equal(FreeWaterAttemptCoordinator.CoordinatorOutcome.Unavailable, entry2.ReserveNext("2026-12-29", 0, 2000, out _));
        Assert.False(live.Wrote);
    }

    [Fact]
    public void reserve_next_unavailable_when_shard_has_non_terminal_entry()
    {
        var live = new InMemoryStore();
        var shards = new Dictionary<string, InMemoryStore>
        { ["2026-11"] = new InMemoryStore(Ledger(Entry(1, "2026-11-30", 1, FreeWaterAttemptPhase.Reserved))) };
        Assert.Equal(FreeWaterAttemptCoordinator.CoordinatorOutcome.Unavailable,
            EntryPoint(live, shards).ReserveNext("2026-12-29", 0, 2000, out _));
        Assert.False(live.Wrote);
    }

    [Fact]
    public void reserve_next_unavailable_when_shard_over_monthly_cap_or_live_full()
    {
        var overCap = new InMemoryStore(Ledger(Enumerable.Range(1, 501)
            .Select(i => Entry(i, "2026-11-" + ((i % 28) + 1).ToString("00", System.Globalization.CultureInfo.InvariantCulture), i, FreeWaterAttemptPhase.Confirmed)).ToArray()));
        var live = new InMemoryStore();
        Assert.Equal(FreeWaterAttemptCoordinator.CoordinatorOutcome.Unavailable,
            EntryPoint(live, new Dictionary<string, InMemoryStore> { ["2026-11"] = overCap }).ReserveNext("2026-12-29", 0, 2000, out _));
        Assert.False(live.Wrote);
        var fullLive = new InMemoryStore(Ledger(Enumerable.Range(1, 500)
            .Select(i => Entry(i, "2026-12-28", i, FreeWaterAttemptPhase.Reserved)).ToArray()));
        Assert.Equal(FreeWaterAttemptCoordinator.CoordinatorOutcome.Unavailable,
            EntryPoint(fullLive, new Dictionary<string, InMemoryStore>()).ReserveNext("2026-12-29", 0, 2000, out _));
        Assert.False(fullLive.Wrote);
    }

    [Fact]
    public void reserve_next_maps_expected_read_exception_to_unavailable()
    {
        var live = new InMemoryStore { ReadException = new System.IO.IOException("disk") };
        var entry = EntryPoint(live, new Dictionary<string, InMemoryStore>());
        Assert.Equal(FreeWaterAttemptCoordinator.CoordinatorOutcome.Unavailable, entry.ReserveNext("2026-12-28", 0, 2000, out var attemptId));
        Assert.Equal(0, attemptId);
    }

    [Fact]
    public void reserve_next_does_not_swallow_unexpected_read_exception()
    {
        var live = new InMemoryStore { ReadException = new KeyNotFoundException("unexpected") };
        var entry = EntryPoint(live, new Dictionary<string, InMemoryStore>());
        Assert.Throws<KeyNotFoundException>(() => entry.ReserveNext("2026-12-28", 0, 2000, out _));
    }

    [Fact]
    public void archive_delegates_to_coordinator()
    {
        var live = new InMemoryStore(Ledger(Entry(1, "2026-12-27", 1, FreeWaterAttemptPhase.Confirmed)));
        var shard = new InMemoryStore();
        var entry = EntryPoint(live, new Dictionary<string, InMemoryStore> { ["2026-12"] = shard });
        Assert.Equal(FreeWaterAttemptArchiveCoordinator.ArchiveOutcome.Archived, entry.Archive("2026-12-28"));
        Assert.Equal(new long[] { 1 }, shard.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Empty(live.Ledger!.Entries);
    }

    [Fact]
    public async System.Threading.Tasks.Task concurrent_reserve_next_never_reuses_ids()
    {
        var live = new InMemoryStore();
        var entry = EntryPoint(live, new Dictionary<string, InMemoryStore>());
        var ids = new System.Collections.Concurrent.ConcurrentBag<long>();
        var tasks = Enumerable.Range(0, 20).Select(slot => System.Threading.Tasks.Task.Run(() =>
        {
            var outcome = FreeWaterAttemptCoordinator.CoordinatorOutcome.Unavailable;
            long attemptId = 0;
            for (var attempt = 0; attempt < 5000; attempt++)
            {
                outcome = entry.ReserveNext("2026-12-28", slot, 2000, out attemptId);
                if (outcome != FreeWaterAttemptCoordinator.CoordinatorOutcome.Unavailable) break;
                System.Threading.Thread.Sleep(1);
            }
            if (outcome == FreeWaterAttemptCoordinator.CoordinatorOutcome.Reserved) ids.Add(attemptId);
        })).ToArray();
        await System.Threading.Tasks.Task.WhenAll(tasks);
        Assert.Equal(20, ids.Count);
        Assert.Equal(20, ids.Distinct().Count());
        Assert.Equal(20, live.Ledger!.Entries.Length);
    }

    private sealed class MemoryResolver : IFreeWaterAttemptArchiveResolver
    {
        private readonly Dictionary<string, InMemoryStore> _shards;
        public MemoryResolver(Dictionary<string, InMemoryStore> shards) => _shards = shards;
        public IFreeWaterAttemptStore ForMonth(string monthKey) => _shards.TryGetValue(monthKey, out var s) ? s : throw new KeyNotFoundException(monthKey);
        public IReadOnlyList<string> KnownMonthKeys() => _shards.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray();
    }

    private sealed class InMemoryStore : IFreeWaterAttemptStore
    {
        private readonly object _gate = new();
        private FreeWaterAttemptLedger? _ledger;
        private bool _leaseHeld;
        public InMemoryStore(FreeWaterAttemptLedger? ledger = null) => _ledger = ledger;
        public bool ReturnInvalid { get; set; }
        public Exception? ReadException { get; set; }
        public bool Wrote { get; private set; }
        public FreeWaterAttemptLedger? Ledger { get { lock (_gate) return _ledger; } }
        public FreeWaterAttemptFileRead Read()
        {
            if (ReadException is not null) throw ReadException;
            lock (_gate)
            {
                if (ReturnInvalid) return new(FreeWaterAttemptFileStatus.Invalid, null, "invalid");
                return _ledger is null ? new(FreeWaterAttemptFileStatus.Missing, null, null) : new(FreeWaterAttemptFileStatus.Valid, _ledger, null);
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
            if (ledger is null) return false;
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
