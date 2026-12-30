using System.Collections.Concurrent;
using System.Collections.Immutable;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Game.ResidentOrders;
using MyGardenWorld.Rules.ResidentOrders;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class ResidentOrderSubmitAttemptLocalEntryTests
{
    private static ResidentOrderSubmitAttemptEntry Entry(long id, string dayKey, long boxId, string orderId, ResidentOrderSubmitAttemptPhase phase, int rejection = ResidentOrderSubmitAttemptRules.NoRejection)
        => new(id, dayKey, boxId, orderId, 1000 + id, phase, rejection);

    private static ResidentOrderSubmitAttemptLedger Ledger(params ResidentOrderSubmitAttemptEntry[] entries)
        => new(ImmutableArray.Create(entries));

    [Fact]
    public void reserve_next_uses_high_water_across_live_and_archives()
    {
        var resolver = new MemoryResolver();
        resolver.Stores["2026-11"] = new MemoryStore(Ledger(Entry(499, "2026-11-30", 1, "ord-a", ResidentOrderSubmitAttemptPhase.Confirmed)));
        resolver.Stores["2026-12"] = new MemoryStore(Ledger(Entry(500, "2026-12-27", 2, "ord-b", ResidentOrderSubmitAttemptPhase.Rejected, (int)ResidentOrderSubmitRejectionCategory.ServerRejected)));
        var live = new MemoryStore();
        var entry = new ResidentOrderSubmitAttemptLocalEntry(live, resolver);
        Assert.Equal(ResidentOrderSubmitAttemptCoordinator.CoordinatorOutcome.Reserved,
            entry.ReserveNext("2026-12-28", 9, "ord-next", 1234, out var attemptId));
        Assert.Equal(501, attemptId);
        Assert.Equal(new long[] { 501 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new ResidentOrderSubmitAttemptEntry(501, "2026-12-28", 9, "ord-next", 1234, ResidentOrderSubmitAttemptPhase.Reserved, ResidentOrderSubmitAttemptRules.NoRejection), live.Ledger!.Entries[0]);
    }

    [Fact]
    public void reserve_next_rejects_business_key_already_in_archive()
    {
        var resolver = new MemoryResolver();
        resolver.Stores["2026-12"] = new MemoryStore(Ledger(Entry(7, "2026-12-28", 3, "ord-1", ResidentOrderSubmitAttemptPhase.Confirmed)));
        var live = new MemoryStore();
        var entry = new ResidentOrderSubmitAttemptLocalEntry(live, resolver);
        Assert.Equal(ResidentOrderSubmitAttemptCoordinator.CoordinatorOutcome.OrderDayAlreadyAttempted,
            entry.ReserveNext("2026-12-28", 3, "ord-1", 1, out var attemptId));
        Assert.Equal(0, attemptId);
        Assert.False(live.Wrote);
    }

    [Fact]
    public void reserve_next_rejects_business_key_already_in_live()
    {
        var live = new MemoryStore(Ledger(Entry(1, "2026-12-28", 3, "ord-1", ResidentOrderSubmitAttemptPhase.Reserved)));
        var entry = new ResidentOrderSubmitAttemptLocalEntry(live, new MemoryResolver());
        Assert.Equal(ResidentOrderSubmitAttemptCoordinator.CoordinatorOutcome.OrderDayAlreadyAttempted,
            entry.ReserveNext("2026-12-28", 3, "ord-1", 1, out var attemptId));
        Assert.Equal(0, attemptId);
    }

    [Fact]
    public void reserve_next_invalid_archive_unavailable()
    {
        var resolver = new MemoryResolver();
        resolver.Stores["2026-12"] = new MemoryStore(Ledger(Entry(1, "2026-12-27", 1, "ord-1", ResidentOrderSubmitAttemptPhase.Pending)));
        var live = new MemoryStore();
        var entry = new ResidentOrderSubmitAttemptLocalEntry(live, resolver);
        Assert.Equal(ResidentOrderSubmitAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext("2026-12-28", 9, "ord-next", 1, out var attemptId));
        Assert.Equal(0, attemptId);
        Assert.False(live.Wrote);
    }

    [Fact]
    public void reserve_next_archive_over_month_cap_unavailable()
    {
        var resolver = new MemoryResolver();
        var over = Enumerable.Range(1, ResidentOrderSubmitAttemptRules.MaxArchivedAttemptsPerMonth + 1)
            .Select(i => Entry(i, "2026-12-27", i, "ord-" + i, ResidentOrderSubmitAttemptPhase.Confirmed)).ToArray();
        resolver.Stores["2026-12"] = new MemoryStore(Ledger(over));
        var live = new MemoryStore();
        var entry = new ResidentOrderSubmitAttemptLocalEntry(live, resolver);
        Assert.Equal(ResidentOrderSubmitAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext("2026-12-28", 9, "ord-next", 1, out var attemptId));
        Assert.Equal(0, attemptId);
        Assert.False(live.Wrote);
    }

    [Fact]
    public void reserve_next_invalid_live_unavailable()
    {
        var live = new MemoryStore(Ledger(Entry(1, "2026-2-3", 1, "ord-1", ResidentOrderSubmitAttemptPhase.Reserved)));
        var entry = new ResidentOrderSubmitAttemptLocalEntry(live, new MemoryResolver());
        Assert.Equal(ResidentOrderSubmitAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext("2026-12-28", 9, "ord-next", 1, out var attemptId));
        Assert.Equal(0, attemptId);
    }

    [Fact]
    public void reserve_next_rejects_non_canonical_day_key()
    {
        var entry = new ResidentOrderSubmitAttemptLocalEntry(new MemoryStore(), new MemoryResolver());
        Assert.Equal(ResidentOrderSubmitAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext("2026-2-3", 9, "ord-next", 1, out var attemptId));
        Assert.Equal(0, attemptId);
    }

    [Fact]
    public void reserve_next_max_attempt_id_unavailable()
    {
        var resolver = new MemoryResolver();
        resolver.Stores["2026-12"] = new MemoryStore(Ledger(Entry(long.MaxValue, "2026-12-27", 1, "ord-1", ResidentOrderSubmitAttemptPhase.Confirmed)));
        var entry = new ResidentOrderSubmitAttemptLocalEntry(new MemoryStore(), resolver);
        Assert.Equal(ResidentOrderSubmitAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext("2026-12-28", 9, "ord-next", 1, out var attemptId));
        Assert.Equal(0, attemptId);
    }

    [Fact]
    public void reserve_next_concurrent_calls_get_unique_ids()
    {
        var live = new MemoryStore();
        var entry = new ResidentOrderSubmitAttemptLocalEntry(live, new MemoryResolver());
        const int count = 32;
        var outcomes = new ResidentOrderSubmitAttemptCoordinator.CoordinatorOutcome[count];
        var ids = new long[count];
        Parallel.For(0, count, i =>
        {
            outcomes[i] = entry.ReserveNext("2026-12-28", i + 1, "ord-" + (i + 1), 1000 + i, out var id);
            ids[i] = id;
        });
        // Lease contention may report Unavailable; retry each distinct business key until reserved.
        for (var i = 0; i < count; i++)
        {
            if (outcomes[i] == ResidentOrderSubmitAttemptCoordinator.CoordinatorOutcome.Reserved) continue;
            var retry = ResidentOrderSubmitAttemptCoordinator.CoordinatorOutcome.Unavailable;
            for (var attempt = 0; attempt < 20 && retry != ResidentOrderSubmitAttemptCoordinator.CoordinatorOutcome.Reserved; attempt++)
                retry = entry.ReserveNext("2026-12-28", i + 1, "ord-" + (i + 1), 1000 + i, out var id);
            Assert.Equal(ResidentOrderSubmitAttemptCoordinator.CoordinatorOutcome.Reserved, retry);
        }
        var reservedIds = live.Ledger!.Entries.Select(e => e.AttemptId).ToArray();
        Assert.Equal(count, reservedIds.Length);
        Assert.Equal(count, reservedIds.Distinct().Count());
        Assert.Equal(Enumerable.Range(1, count).Select(i => (long)i).ToArray(), reservedIds.OrderBy(x => x).ToArray());
    }

    [Fact]
    public void archive_delegates_to_coordinator()
    {
        var live = new MemoryStore(Ledger(Entry(1, "2026-12-27", 1, "ord-1", ResidentOrderSubmitAttemptPhase.Confirmed)));
        var resolver = new MemoryResolver();
        var entry = new ResidentOrderSubmitAttemptLocalEntry(live, resolver);
        Assert.Equal(ResidentOrderSubmitAttemptArchiveCoordinator.ArchiveOutcome.Archived, entry.Archive("2026-12-28"));
        Assert.Equal(new long[] { 1 }, resolver.Stores["2026-12"].Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    private sealed class MemoryResolver : IResidentOrderSubmitAttemptArchiveResolver
    {
        public Dictionary<string, MemoryStore> Stores { get; } = new();
        public IResidentOrderSubmitAttemptStore ForMonth(string monthKey)
        {
            if (!ResidentOrderSubmitAttemptRules.IsValidMonthKey(monthKey))
                throw new ArgumentException("A yyyy-MM month key is required.", nameof(monthKey));
            return Stores.TryGetValue(monthKey, out var store) ? store : Stores[monthKey] = new MemoryStore();
        }
        public IReadOnlyList<string> KnownMonthKeys() => Stores.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray();
    }

    private sealed class MemoryStore : IResidentOrderSubmitAttemptStore
    {
        private readonly object _gate = new();
        private ResidentOrderSubmitAttemptLedger? _ledger;
        private bool _leaseHeld;
        public MemoryStore(ResidentOrderSubmitAttemptLedger? ledger = null) => _ledger = ledger;
        public bool Wrote { get; private set; }
        public ResidentOrderSubmitAttemptLedger? Ledger { get { lock (_gate) return _ledger; } }
        public ResidentOrderSubmitAttemptFileRead Read()
        {
            lock (_gate)
            {
                return _ledger is null
                    ? new(ResidentOrderSubmitAttemptFileStatus.Missing, null, null)
                    : new(ResidentOrderSubmitAttemptFileStatus.Valid, _ledger, null);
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
        public void Write(ResidentOrderSubmitAttemptLedger ledger) { lock (_gate) { _ledger = ledger; Wrote = true; } }
        private sealed class MemoryLease(Action release) : ILedgerLease
        {
            private bool _released;
            public void Dispose() { if (_released) return; _released = true; release(); }
        }
    }
}
