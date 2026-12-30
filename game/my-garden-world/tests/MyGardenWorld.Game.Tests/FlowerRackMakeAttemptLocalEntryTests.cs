using System.Collections.Immutable;
using MyGardenWorld.Game.FlowerRack;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.FlowerRack;

namespace MyGardenWorld.Game.Tests;

public sealed class FlowerRackMakeAttemptLocalEntryTests
{
    private static FlowerRackMakeAttemptEntry Entry(long id, string dayKey, long artId, FlowerRackMakeAttemptPhase phase, int rejection = FlowerRackMakeAttemptRules.NoRejection)
        => new(id, dayKey, artId, 1000 + id, phase, rejection);

    private static FlowerRackMakeAttemptLedger Ledger(params FlowerRackMakeAttemptEntry[] entries)
        => new(ImmutableArray.Create(entries));

    [Fact]
    public void reserve_next_starts_at_one_when_nothing_is_recorded()
    {
        var entry = new FlowerRackMakeAttemptLocalEntry(new InMemoryMakeAttemptStore(), new InMemoryArchiveResolver());
        Assert.Equal(FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.Reserved, entry.ReserveNext("2026-12-28", 42, 2000, out var attemptId));
        Assert.Equal(1L, attemptId);
    }

    [Fact]
    public void reserve_next_uses_high_water_mark_across_multiple_month_shards()
    {
        var resolver = new InMemoryArchiveResolver();
        ((InMemoryMakeAttemptStore)resolver.ForMonth("2026-11")).Write(Ledger(Entry(10, "2026-11-30", 1, FlowerRackMakeAttemptPhase.Confirmed)));
        ((InMemoryMakeAttemptStore)resolver.ForMonth("2026-12")).Write(Ledger(
            Entry(600, "2026-12-27", 2, FlowerRackMakeAttemptPhase.Confirmed),
            Entry(601, "2026-12-27", 3, FlowerRackMakeAttemptPhase.Rejected, (int)FlowerRackMakeRejectionCategory.NoMaterial)));
        var live = new InMemoryMakeAttemptStore(Ledger(Entry(5, "2026-12-27", 4, FlowerRackMakeAttemptPhase.Pending)));
        var entry = new FlowerRackMakeAttemptLocalEntry(live, resolver);
        Assert.Equal(FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.Reserved, entry.ReserveNext("2026-12-28", 42, 2000, out var attemptId));
        Assert.Equal(602L, attemptId);
        Assert.Equal(new long[] { 5, 602 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void reserve_next_rejects_business_key_already_in_a_shard()
    {
        var resolver = new InMemoryArchiveResolver();
        ((InMemoryMakeAttemptStore)resolver.ForMonth("2026-12")).Write(Ledger(Entry(1, "2026-12-27", 42, FlowerRackMakeAttemptPhase.Confirmed)));
        var entry = new FlowerRackMakeAttemptLocalEntry(new InMemoryMakeAttemptStore(), resolver);
        Assert.Equal(FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.ArtDayAlreadyAttempted,
            entry.ReserveNext("2026-12-27", 42, 2000, out var attemptId));
        Assert.Equal(0L, attemptId);
    }

    [Fact]
    public void reserve_next_rejects_business_key_already_in_live()
    {
        var live = new InMemoryMakeAttemptStore(Ledger(Entry(1, "2026-12-28", 42, FlowerRackMakeAttemptPhase.Reserved)));
        var entry = new FlowerRackMakeAttemptLocalEntry(live, new InMemoryArchiveResolver());
        Assert.Equal(FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.ArtDayAlreadyAttempted,
            entry.ReserveNext("2026-12-28", 42, 2000, out _));
    }

    [Fact]
    public void reserve_next_rejects_invalid_inputs_without_writing()
    {
        var live = new InMemoryMakeAttemptStore();
        var entry = new FlowerRackMakeAttemptLocalEntry(live, new InMemoryArchiveResolver());
        foreach (var (dayKey, artId, sent) in new[] { ("2026-2-3", 42L, 2000L), ("2026-12-28", 0L, 2000L), ("2026-12-28", 42L, -1L) })
            Assert.Equal(FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.Unavailable, entry.ReserveNext(dayKey, artId, sent, out _));
        Assert.Null(live.Ledger);
    }

    [Fact]
    public void reserve_next_reports_unavailable_while_live_or_shard_lease_held_and_retry_succeeds()
    {
        var resolver = new InMemoryArchiveResolver();
        var shard = (InMemoryMakeAttemptStore)resolver.ForMonth("2026-12");
        shard.Write(Ledger(Entry(5, "2026-12-27", 1, FlowerRackMakeAttemptPhase.Confirmed)));
        var live = new InMemoryMakeAttemptStore();
        var entry = new FlowerRackMakeAttemptLocalEntry(live, resolver);
        using var shardHeld = shard.TryAcquireExclusiveLease(out _);
        Assert.NotNull(shardHeld);
        Assert.Equal(FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.Unavailable, entry.ReserveNext("2026-12-28", 42, 2000, out _));
        Assert.Null(live.Ledger);
        shardHeld.Dispose();
        using var liveHeld = live.TryAcquireExclusiveLease(out _);
        Assert.NotNull(liveHeld);
        Assert.Equal(FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.Unavailable, entry.ReserveNext("2026-12-28", 42, 2000, out _));
        liveHeld.Dispose();
        Assert.Equal(FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.Reserved, entry.ReserveNext("2026-12-28", 42, 2000, out var attemptId));
        Assert.Equal(6L, attemptId);
    }

    [Fact]
    public void reserve_next_reports_unavailable_when_a_shard_read_is_invalid()
    {
        var resolver = new InMemoryArchiveResolver();
        ((InMemoryMakeAttemptStore)resolver.ForMonth("2026-12")).ReturnInvalid = true;
        var live = new InMemoryMakeAttemptStore();
        var entry = new FlowerRackMakeAttemptLocalEntry(live, resolver);
        Assert.Equal(FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.Unavailable, entry.ReserveNext("2026-12-28", 42, 2000, out _));
        Assert.Null(live.Ledger);
    }

    [Fact]
    public void reserve_next_reports_unavailable_for_valid_live_with_non_increasing_ids_without_writing()
    {
        var live = new InMemoryMakeAttemptStore(Ledger(
            Entry(2, "2026-12-27", 1, FlowerRackMakeAttemptPhase.Confirmed),
            Entry(1, "2026-12-27", 2, FlowerRackMakeAttemptPhase.Confirmed)));
        var entry = new FlowerRackMakeAttemptLocalEntry(live, new InMemoryArchiveResolver());
        Assert.Equal(FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext("2026-12-28", 42, 2000, out var attemptId));
        Assert.Equal(0L, attemptId);
        Assert.Equal(new long[] { 2, 1 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void reserve_next_reports_unavailable_for_valid_live_with_duplicate_business_key_without_writing()
    {
        var live = new InMemoryMakeAttemptStore(Ledger(
            Entry(1, "2026-12-27", 42, FlowerRackMakeAttemptPhase.Confirmed),
            Entry(2, "2026-12-27", 42, FlowerRackMakeAttemptPhase.Confirmed)));
        var entry = new FlowerRackMakeAttemptLocalEntry(live, new InMemoryArchiveResolver());
        Assert.Equal(FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext("2026-12-28", 99, 2000, out var attemptId));
        Assert.Equal(0L, attemptId);
        Assert.Equal(2, live.Ledger!.Entries.Length);
    }

    [Fact]
    public void reserve_next_reports_unavailable_for_valid_live_over_500_without_writing()
    {
        var entries = Enumerable.Range(1, FlowerRackMakeAttemptRules.MaxKeptAttempts + 1)
            .Select(i => Entry(i, "2026-12-27", i, FlowerRackMakeAttemptPhase.Confirmed)).ToArray();
        var live = new InMemoryMakeAttemptStore(Ledger(entries));
        var entry = new FlowerRackMakeAttemptLocalEntry(live, new InMemoryArchiveResolver());
        Assert.Equal(FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext("2026-12-28", 999999, 2000, out var attemptId));
        Assert.Equal(0L, attemptId);
        Assert.Equal(FlowerRackMakeAttemptRules.MaxKeptAttempts + 1, live.Ledger!.Entries.Length);
    }

    [Fact]
    public void reserve_next_reports_unavailable_for_valid_shard_with_non_increasing_ids_without_writing()
    {
        var resolver = new InMemoryArchiveResolver();
        ((InMemoryMakeAttemptStore)resolver.ForMonth("2026-12")).Write(Ledger(
            Entry(2, "2026-12-27", 1, FlowerRackMakeAttemptPhase.Confirmed),
            Entry(1, "2026-12-27", 2, FlowerRackMakeAttemptPhase.Confirmed)));
        var live = new InMemoryMakeAttemptStore();
        var entry = new FlowerRackMakeAttemptLocalEntry(live, resolver);
        Assert.Equal(FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext("2026-12-28", 42, 2000, out var attemptId));
        Assert.Equal(0L, attemptId);
        Assert.Null(live.Ledger);
    }

    [Fact]
    public void reserve_next_reports_unavailable_for_valid_shard_with_duplicate_business_key_without_writing()
    {
        var resolver = new InMemoryArchiveResolver();
        ((InMemoryMakeAttemptStore)resolver.ForMonth("2026-12")).Write(Ledger(
            Entry(1, "2026-12-27", 42, FlowerRackMakeAttemptPhase.Confirmed),
            Entry(2, "2026-12-27", 42, FlowerRackMakeAttemptPhase.Rejected, (int)FlowerRackMakeRejectionCategory.NoMaterial)));
        var live = new InMemoryMakeAttemptStore();
        var entry = new FlowerRackMakeAttemptLocalEntry(live, resolver);
        Assert.Equal(FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext("2026-12-28", 99, 2000, out var attemptId));
        Assert.Equal(0L, attemptId);
        Assert.Null(live.Ledger);
    }

    [Fact]
    public void reserve_next_reports_unavailable_for_valid_shard_over_500_without_writing()
    {
        var resolver = new InMemoryArchiveResolver();
        var entries = Enumerable.Range(1, FlowerRackMakeAttemptRules.MaxArchivedAttemptsPerMonth + 1)
            .Select(i => Entry(i, "2026-12-27", i, FlowerRackMakeAttemptPhase.Confirmed)).ToArray();
        ((InMemoryMakeAttemptStore)resolver.ForMonth("2026-12")).Write(Ledger(entries));
        var live = new InMemoryMakeAttemptStore();
        var entry = new FlowerRackMakeAttemptLocalEntry(live, resolver);
        Assert.Equal(FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext("2026-12-28", 999999, 2000, out var attemptId));
        Assert.Equal(0L, attemptId);
        Assert.Null(live.Ledger);
    }

    [Fact]
    public void reserve_next_reports_unavailable_for_shard_containing_non_terminal_phase_without_writing()
    {
        var resolver = new InMemoryArchiveResolver();
        ((InMemoryMakeAttemptStore)resolver.ForMonth("2026-12")).Write(Ledger(
            Entry(1, "2026-12-27", 1, FlowerRackMakeAttemptPhase.Pending)));
        var live = new InMemoryMakeAttemptStore();
        var entry = new FlowerRackMakeAttemptLocalEntry(live, resolver);
        Assert.Equal(FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext("2026-12-28", 42, 2000, out var attemptId));
        Assert.Equal(0L, attemptId);
        Assert.Null(live.Ledger);
    }

    [Fact]
    public void reserve_next_reports_unavailable_at_long_max_value()
    {
        var resolver = new InMemoryArchiveResolver();
        ((InMemoryMakeAttemptStore)resolver.ForMonth("2026-12")).Write(Ledger(Entry(long.MaxValue, "2026-12-27", 1, FlowerRackMakeAttemptPhase.Confirmed)));
        var entry = new FlowerRackMakeAttemptLocalEntry(new InMemoryMakeAttemptStore(), resolver);
        Assert.Equal(FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.Unavailable, entry.ReserveNext("2026-12-28", 42, 2000, out var attemptId));
        Assert.Equal(0L, attemptId);
    }

    [Fact]
    public void reserve_next_does_not_archive_first()
    {
        var live = new InMemoryMakeAttemptStore(Ledger(Entry(1, "2026-12-27", 1, FlowerRackMakeAttemptPhase.Confirmed)));
        var entry = new FlowerRackMakeAttemptLocalEntry(live, new InMemoryArchiveResolver());
        Assert.Equal(FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.Reserved, entry.ReserveNext("2026-12-28", 42, 2000, out var attemptId));
        Assert.Equal(2L, attemptId);
        Assert.Equal(new long[] { 1, 2 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void archive_via_local_entry_moves_prior_terminal_entries()
    {
        var live = new InMemoryMakeAttemptStore(Ledger(
            Entry(1, "2026-12-27", 1, FlowerRackMakeAttemptPhase.Confirmed),
            Entry(2, "2026-12-28", 2, FlowerRackMakeAttemptPhase.Confirmed)));
        var resolver = new InMemoryArchiveResolver();
        var entry = new FlowerRackMakeAttemptLocalEntry(live, resolver);
        Assert.Equal(FlowerRackMakeAttemptArchiveCoordinator.ArchiveOutcome.Archived, entry.Archive("2026-12-28"));
        Assert.Equal(new long[] { 2 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 1 }, ((InMemoryMakeAttemptStore)resolver.ForMonth("2026-12")).Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(FlowerRackMakeAttemptArchiveCoordinator.ArchiveOutcome.NoArchivableEntries, entry.Archive("2026-12-28"));
    }

    [Fact]
    public void parallel_reserve_next_calls_never_duplicate_attempt_ids()
    {
        var live = new InMemoryMakeAttemptStore();
        var entry = new FlowerRackMakeAttemptLocalEntry(live, new InMemoryArchiveResolver());
        const int count = 24;
        var outcomes = new FlowerRackMakeAttemptCoordinator.CoordinatorOutcome[count];
        Parallel.For(0, count, i => outcomes[i] = entry.ReserveNext("2026-12-28", i + 1, 2000, out _));
        foreach (var outcome in outcomes)
            Assert.True(outcome is FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.Reserved
                or FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.Unavailable);
        for (var artId = 1; artId <= count; artId++)
        {
            if (outcomes[artId - 1] == FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.Reserved) continue;
            var retry = FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.Unavailable;
            for (var attempt = 0; attempt < 20 && retry != FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.Reserved; attempt++)
                retry = entry.ReserveNext("2026-12-28", artId, 2000, out _);
            Assert.Equal(FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.Reserved, retry);
        }
        var ids = live.Ledger!.Entries.Select(e => e.AttemptId).ToArray();
        Assert.Equal(count, ids.Length);
        Assert.Equal(count, ids.Distinct().Count());
        Assert.Equal(Enumerable.Range(1, count).Select(i => (long)i).ToArray(), ids.OrderBy(id => id).ToArray());
    }

    private sealed class InMemoryArchiveResolver : IFlowerRackMakeAttemptArchiveResolver
    {
        private readonly object _gate = new();
        private readonly Dictionary<string, InMemoryMakeAttemptStore> _shards = new(StringComparer.Ordinal);
        public IFlowerRackMakeAttemptStore ForMonth(string monthKey)
        {
            lock (_gate)
            {
                if (!_shards.TryGetValue(monthKey, out var shard)) _shards[monthKey] = shard = new InMemoryMakeAttemptStore();
                return shard;
            }
        }
        public IReadOnlyList<string> KnownMonthKeys()
        {
            lock (_gate) return _shards.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray();
        }
    }

    private sealed class InMemoryMakeAttemptStore : IFlowerRackMakeAttemptStore
    {
        private readonly object _gate = new();
        private FlowerRackMakeAttemptLedger? _ledger;
        private bool _leaseHeld;
        public InMemoryMakeAttemptStore(FlowerRackMakeAttemptLedger? initial = null) => _ledger = initial;
        public bool ReturnInvalid { get; set; }
        public FlowerRackMakeAttemptLedger? Ledger { get { lock (_gate) return _ledger; } }
        public FlowerRackMakeAttemptFileRead Read()
        {
            lock (_gate)
            {
                if (ReturnInvalid) return new(FlowerRackMakeAttemptFileStatus.Invalid, null, "invalid");
                return _ledger is null
                    ? new(FlowerRackMakeAttemptFileStatus.Missing, null, null)
                    : new(FlowerRackMakeAttemptFileStatus.Valid, _ledger, null);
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
        public void Write(FlowerRackMakeAttemptLedger ledger) { lock (_gate) _ledger = ledger; }
        private sealed class MemoryLease(Action release) : ILedgerLease
        {
            private bool _released;
            public void Dispose() { if (_released) return; _released = true; release(); }
        }
    }
}
