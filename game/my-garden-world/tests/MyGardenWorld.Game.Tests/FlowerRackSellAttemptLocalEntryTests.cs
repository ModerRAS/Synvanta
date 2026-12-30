using System.Collections.Immutable;
using MyGardenWorld.Game.FlowerRack;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.FlowerRack;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class FlowerRackSellAttemptLocalEntryTests
{
    private static FlowerRackSellAttemptEntry Confirmed(long attemptId, string dayKey, string sellKey) =>
        new(attemptId, dayKey, sellKey, 1, 1000 + attemptId, FlowerRackSellAttemptPhase.Confirmed, -1);

    private static FlowerRackSellAttemptEntry Entry(long attemptId, string dayKey, string sellKey,
        FlowerRackSellAttemptPhase phase, int rejection = FlowerRackSellAttemptRules.NoRejection) =>
        new(attemptId, dayKey, sellKey, 1, 1000 + attemptId, phase, rejection);

    private static FlowerRackSellAttemptLedger Ledger(params FlowerRackSellAttemptEntry[] entries) =>
        new(ImmutableArray.Create(entries));

    [Fact]
    public void archive_then_reserve_next_uses_archived_high_water_mark()
    {
        var dir = Path.Combine(Path.GetTempPath(), "frs-entry-" + Guid.NewGuid().ToString("N"));
        try
        {
            var storage = new FileSystemLedgerStorage();
            var livePath = Path.Combine(dir, "flower-rack-sell-attempts.json");
            var live = new FlowerRackSellAttemptFileStore(livePath, storage);
            var resolver = new FlowerRackSellAttemptArchiveFileResolver(livePath, storage,
                path => new FlowerRackSellAttemptArchiveFileStore(path, storage));
            var entry = new FlowerRackSellAttemptLocalEntry(live, resolver);
            var entries = Enumerable.Range(1, FlowerRackSellAttemptRules.MaxKeptAttempts)
                .Select(i => Confirmed(i, "2026-12-27", "sell-" + i)).ToArray();
            live.Write(new FlowerRackSellAttemptLedger(ImmutableArray.Create(entries)));

            Assert.Equal(FlowerRackSellAttemptArchiveCoordinator.ArchiveOutcome.Archived, entry.Archive("2026-12-28"));
            Assert.Empty(live.Read().Ledger!.Entries);

            var shard = resolver.ForMonth("2026-12").Read();
            Assert.Equal(FlowerRackSellAttemptFileStatus.Valid, shard.Status);
            Assert.Equal(FlowerRackSellAttemptRules.MaxKeptAttempts, shard.Ledger!.Entries.Length);
            Assert.Equal("2026-12", string.Join(",", resolver.KnownMonthKeys()));

            var outcome = entry.ReserveNext("2026-12-28", "sell-new", 1, 2000, out var attemptId);
            Assert.Equal(FlowerRackSellAttemptCoordinator.CoordinatorOutcome.Reserved, outcome);
            Assert.Equal(FlowerRackSellAttemptRules.MaxKeptAttempts + 1L, attemptId);
            Assert.Equal(new long[] { attemptId }, live.Read().Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void reserve_next_without_archive_starts_at_one()
    {
        var entry = new FlowerRackSellAttemptLocalEntry(new InMemorySellStore(), new InMemoryArchiveResolver());
        Assert.Equal(FlowerRackSellAttemptCoordinator.CoordinatorOutcome.Reserved,
            entry.ReserveNext("2026-12-28", "sell-1", 1, 2000, out var attemptId));
        Assert.Equal(1L, attemptId);
    }

    [Fact]
    public void reserve_next_rejects_business_key_already_archived_and_uses_shard_high_water_mark()
    {
        var resolver = new InMemoryArchiveResolver();
        var shard = resolver.ForMonth("2026-12");
        shard.Write(new FlowerRackSellAttemptLedger(ImmutableArray.Create(Confirmed(7, "2026-12-27", "sell-old"))));
        var live = new InMemorySellStore();
        var entry = new FlowerRackSellAttemptLocalEntry(live, resolver);

        Assert.Equal(FlowerRackSellAttemptCoordinator.CoordinatorOutcome.SellDayAlreadyAttempted,
            entry.ReserveNext("2026-12-27", "sell-old", 1, 2000, out var blockedId));
        Assert.Equal(0L, blockedId);
        Assert.Null(live.Ledger);

        Assert.Equal(FlowerRackSellAttemptCoordinator.CoordinatorOutcome.Reserved,
            entry.ReserveNext("2026-12-28", "sell-new", 1, 2000, out var attemptId));
        Assert.Equal(8L, attemptId);
    }

    [Fact]
    public void reserve_next_reads_multiple_month_shards_for_high_water_mark()
    {
        var resolver = new InMemoryArchiveResolver();
        resolver.ForMonth("2026-11").Write(new FlowerRackSellAttemptLedger(ImmutableArray.Create(Confirmed(10, "2026-11-30", "nov"))));
        resolver.ForMonth("2026-12").Write(new FlowerRackSellAttemptLedger(ImmutableArray.Create(Confirmed(20, "2026-12-27", "dec"))));
        var entry = new FlowerRackSellAttemptLocalEntry(new InMemorySellStore(), resolver);

        Assert.Equal(FlowerRackSellAttemptCoordinator.CoordinatorOutcome.Reserved,
            entry.ReserveNext("2026-12-28", "sell-new", 1, 2000, out var attemptId));
        Assert.Equal(21L, attemptId);
    }

    [Fact]
    public void reserve_next_reports_unavailable_while_live_lease_held_and_retry_succeeds()
    {
        var live = new InMemorySellStore();
        var entry = new FlowerRackSellAttemptLocalEntry(live, new InMemoryArchiveResolver());
        using var held = live.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);

        Assert.Equal(FlowerRackSellAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext("2026-12-28", "sell-1", 1, 2000, out var blockedId));
        Assert.Equal(0L, blockedId);
        Assert.Null(live.Ledger);

        held.Dispose();
        Assert.Equal(FlowerRackSellAttemptCoordinator.CoordinatorOutcome.Reserved,
            entry.ReserveNext("2026-12-28", "sell-1", 1, 2000, out var attemptId));
        Assert.Equal(1L, attemptId);
    }

    [Fact]
    public void reserve_next_reports_unavailable_while_shard_lease_held_and_retry_uses_high_water_mark()
    {
        var resolver = new InMemoryArchiveResolver();
        var shard = resolver.ForMonth("2026-12");
        shard.Write(new FlowerRackSellAttemptLedger(ImmutableArray.Create(Confirmed(5, "2026-12-27", "sell-old"))));
        var live = new InMemorySellStore();
        var entry = new FlowerRackSellAttemptLocalEntry(live, resolver);
        using var held = shard.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);

        Assert.Equal(FlowerRackSellAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext("2026-12-28", "sell-new", 1, 2000, out var blockedId));
        Assert.Equal(0L, blockedId);
        Assert.Null(live.Ledger);

        held.Dispose();
        Assert.Equal(FlowerRackSellAttemptCoordinator.CoordinatorOutcome.Reserved,
            entry.ReserveNext("2026-12-28", "sell-new", 1, 2000, out var attemptId));
        Assert.Equal(6L, attemptId);
    }

    [Fact]
    public void reserve_next_reports_unavailable_when_shard_read_throws_and_writes_nothing()
    {
        var resolver = new InMemoryArchiveResolver();
        ((InMemorySellStore)resolver.ForMonth("2026-12")).ReadException = new InvalidOperationException("shard read failed");
        var live = new InMemorySellStore();
        var entry = new FlowerRackSellAttemptLocalEntry(live, resolver);

        Assert.Equal(FlowerRackSellAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext("2026-12-28", "sell-1", 1, 2000, out var attemptId));
        Assert.Equal(0L, attemptId);
        Assert.Null(live.Ledger);
    }

    [Fact]
    public void reserve_next_reports_unavailable_for_valid_live_with_non_increasing_ids_without_writing()
    {
        var live = new InMemorySellStore(Ledger(
            Entry(2, "2026-12-27", "sell-1", FlowerRackSellAttemptPhase.Confirmed),
            Entry(1, "2026-12-27", "sell-2", FlowerRackSellAttemptPhase.Confirmed)));
        var entry = new FlowerRackSellAttemptLocalEntry(live, new InMemoryArchiveResolver());
        Assert.Equal(FlowerRackSellAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext("2026-12-28", "sell-new", 1, 2000, out var attemptId));
        Assert.Equal(0L, attemptId);
        Assert.Equal(new long[] { 2, 1 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void reserve_next_reports_unavailable_for_valid_live_with_duplicate_business_key_without_writing()
    {
        var live = new InMemorySellStore(Ledger(
            Entry(1, "2026-12-27", "sell-1", FlowerRackSellAttemptPhase.Confirmed),
            Entry(2, "2026-12-27", "sell-1", FlowerRackSellAttemptPhase.Confirmed)));
        var entry = new FlowerRackSellAttemptLocalEntry(live, new InMemoryArchiveResolver());
        Assert.Equal(FlowerRackSellAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext("2026-12-28", "sell-new", 1, 2000, out var attemptId));
        Assert.Equal(0L, attemptId);
        Assert.Equal(2, live.Ledger!.Entries.Length);
    }

    [Fact]
    public void reserve_next_reports_unavailable_for_valid_live_over_500_without_writing()
    {
        var entries = Enumerable.Range(1, FlowerRackSellAttemptRules.MaxKeptAttempts + 1)
            .Select(i => Entry(i, "2026-12-27", "sell-" + i, FlowerRackSellAttemptPhase.Confirmed)).ToArray();
        var live = new InMemorySellStore(Ledger(entries));
        var entry = new FlowerRackSellAttemptLocalEntry(live, new InMemoryArchiveResolver());
        Assert.Equal(FlowerRackSellAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext("2026-12-28", "sell-new", 1, 2000, out var attemptId));
        Assert.Equal(0L, attemptId);
        Assert.Equal(FlowerRackSellAttemptRules.MaxKeptAttempts + 1, live.Ledger!.Entries.Length);
    }

    [Fact]
    public void reserve_next_reports_unavailable_for_valid_shard_with_non_increasing_ids_without_writing()
    {
        var resolver = new InMemoryArchiveResolver();
        resolver.ForMonth("2026-12").Write(Ledger(
            Entry(2, "2026-12-27", "sell-1", FlowerRackSellAttemptPhase.Confirmed),
            Entry(1, "2026-12-27", "sell-2", FlowerRackSellAttemptPhase.Confirmed)));
        var live = new InMemorySellStore();
        var entry = new FlowerRackSellAttemptLocalEntry(live, resolver);
        Assert.Equal(FlowerRackSellAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext("2026-12-28", "sell-new", 1, 2000, out var attemptId));
        Assert.Equal(0L, attemptId);
        Assert.Null(live.Ledger);
    }

    [Fact]
    public void reserve_next_reports_unavailable_for_valid_shard_with_duplicate_business_key_without_writing()
    {
        var resolver = new InMemoryArchiveResolver();
        resolver.ForMonth("2026-12").Write(Ledger(
            Entry(1, "2026-12-27", "sell-1", FlowerRackSellAttemptPhase.Confirmed),
            Entry(2, "2026-12-27", "sell-1", FlowerRackSellAttemptPhase.Rejected, (int)FlowerRackSellRejectionCategory.NoMatureItem)));
        var live = new InMemorySellStore();
        var entry = new FlowerRackSellAttemptLocalEntry(live, resolver);
        Assert.Equal(FlowerRackSellAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext("2026-12-28", "sell-new", 1, 2000, out var attemptId));
        Assert.Equal(0L, attemptId);
        Assert.Null(live.Ledger);
    }

    [Fact]
    public void reserve_next_reports_unavailable_for_valid_shard_over_500_without_writing()
    {
        var resolver = new InMemoryArchiveResolver();
        var entries = Enumerable.Range(1, FlowerRackSellAttemptRules.MaxArchivedAttemptsPerMonth + 1)
            .Select(i => Entry(i, "2026-12-27", "sell-" + i, FlowerRackSellAttemptPhase.Confirmed)).ToArray();
        resolver.ForMonth("2026-12").Write(Ledger(entries));
        var live = new InMemorySellStore();
        var entry = new FlowerRackSellAttemptLocalEntry(live, resolver);
        Assert.Equal(FlowerRackSellAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext("2026-12-28", "sell-new", 1, 2000, out var attemptId));
        Assert.Equal(0L, attemptId);
        Assert.Null(live.Ledger);
    }

    [Fact]
    public void reserve_next_reports_unavailable_for_shard_containing_non_terminal_phase_without_writing()
    {
        var resolver = new InMemoryArchiveResolver();
        resolver.ForMonth("2026-12").Write(Ledger(
            Entry(1, "2026-12-27", "sell-1", FlowerRackSellAttemptPhase.Pending)));
        var live = new InMemorySellStore();
        var entry = new FlowerRackSellAttemptLocalEntry(live, resolver);
        Assert.Equal(FlowerRackSellAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext("2026-12-28", "sell-new", 1, 2000, out var attemptId));
        Assert.Equal(0L, attemptId);
        Assert.Null(live.Ledger);
    }

    [Fact]
    public void reserve_next_rejects_long_max_value_high_water_mark()
    {
        var live = new InMemorySellStore(new FlowerRackSellAttemptLedger(ImmutableArray.Create(
            new FlowerRackSellAttemptEntry(long.MaxValue, "2026-12-27", "sell-old", 1, 1000, FlowerRackSellAttemptPhase.Confirmed, -1))));
        var entry = new FlowerRackSellAttemptLocalEntry(live, new InMemoryArchiveResolver());

        Assert.Equal(FlowerRackSellAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext("2026-12-28", "sell-new", 1, 2000, out var attemptId));
        Assert.Equal(0L, attemptId);
        Assert.Single(live.Ledger!.Entries);
    }

    [Theory]
    [InlineData("2026-2-3")]
    [InlineData("2026-02-30")]
    [InlineData(" ")]
    [InlineData(" 2026-12-28")]
    [InlineData("2026-12-28 ")]
    public void reserve_next_rejects_non_canonical_day_key(string dayKey)
    {
        var entry = new FlowerRackSellAttemptLocalEntry(new InMemorySellStore(), new InMemoryArchiveResolver());
        Assert.Equal(FlowerRackSellAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext(dayKey, "sell-1", 1, 2000, out var attemptId));
        Assert.Equal(0L, attemptId);
    }

    [Fact]
    public void reserve_next_does_not_archive_first()
    {
        var live = new InMemorySellStore(new FlowerRackSellAttemptLedger(ImmutableArray.Create(
            Confirmed(1, "2026-12-27", "prior"))));
        var entry = new FlowerRackSellAttemptLocalEntry(live, new InMemoryArchiveResolver());

        Assert.Equal(FlowerRackSellAttemptCoordinator.CoordinatorOutcome.Reserved,
            entry.ReserveNext("2026-12-28", "sell-new", 1, 2000, out var attemptId));
        Assert.Equal(2L, attemptId);
        Assert.Equal(new long[] { 1, 2 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public async Task concurrent_reserve_next_at_most_one_succeeds_and_retry_completes_without_duplicates()
    {
        var live = new InMemorySellStore
        {
            BlockFirstRead = true,
            FirstReadEntered = new ManualResetEventSlim(false),
            ReleaseFirstRead = new ManualResetEventSlim(false),
        };
        var entry = new FlowerRackSellAttemptLocalEntry(live, new InMemoryArchiveResolver());

        var firstTask = Task.Run(() =>
        {
            var outcome = entry.ReserveNext("2026-12-28", "sell-1", 1, 2000, out var id);
            return (Outcome: outcome, Id: id);
        });
        Assert.True(live.FirstReadEntered!.Wait(TimeSpan.FromSeconds(10)));

        Assert.Equal(FlowerRackSellAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext("2026-12-28", "sell-2", 1, 2000, out var secondBlockedId));
        Assert.Equal(0L, secondBlockedId);

        live.ReleaseFirstRead!.Set();
        var first = await firstTask;
        Assert.Equal(FlowerRackSellAttemptCoordinator.CoordinatorOutcome.Reserved, first.Outcome);
        Assert.Equal(1L, first.Id);

        Assert.Equal(FlowerRackSellAttemptCoordinator.CoordinatorOutcome.Reserved,
            entry.ReserveNext("2026-12-28", "sell-2", 1, 2000, out var secondId));
        Assert.Equal(2L, secondId);
        Assert.Equal(new long[] { 1, 2 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void parallel_reserve_next_calls_never_duplicate_attempt_ids()
    {
        var live = new InMemorySellStore();
        var entry = new FlowerRackSellAttemptLocalEntry(live, new InMemoryArchiveResolver());
        const int count = 24;

        var firstRound = new (string SellKey, FlowerRackSellAttemptCoordinator.CoordinatorOutcome Outcome)[count];
        Parallel.For(0, count, i =>
        {
            var outcome = entry.ReserveNext("2026-12-28", "sell-" + (i + 1), 1, 2000, out _);
            Assert.True(outcome is FlowerRackSellAttemptCoordinator.CoordinatorOutcome.Reserved
                or FlowerRackSellAttemptCoordinator.CoordinatorOutcome.Unavailable);
            firstRound[i] = ("sell-" + (i + 1), outcome);
        });

        foreach (var (sellKey, outcome) in firstRound)
        {
            if (outcome == FlowerRackSellAttemptCoordinator.CoordinatorOutcome.Reserved) continue;
            var retryOutcome = FlowerRackSellAttemptCoordinator.CoordinatorOutcome.Unavailable;
            for (var attempt = 0; attempt < 10 && retryOutcome != FlowerRackSellAttemptCoordinator.CoordinatorOutcome.Reserved; attempt++)
                retryOutcome = entry.ReserveNext("2026-12-28", sellKey, 1, 2000, out _);
            Assert.Equal(FlowerRackSellAttemptCoordinator.CoordinatorOutcome.Reserved, retryOutcome);
        }

        var ids = live.Ledger!.Entries.Select(e => e.AttemptId).ToArray();
        Assert.Equal(count, ids.Length);
        Assert.Equal(ids.Length, ids.Distinct().Count());
        Assert.Equal(Enumerable.Range(1, count).Select(i => (long)i).ToArray(), ids.OrderBy(id => id).ToArray());
    }

    private sealed class InMemoryArchiveResolver : IFlowerRackSellAttemptArchiveResolver
    {
        private readonly object _gate = new();
        private readonly Dictionary<string, InMemorySellStore> _shards = new(StringComparer.Ordinal);

        public IFlowerRackSellAttemptStore ForMonth(string monthKey)
        {
            lock (_gate)
            {
                if (!_shards.TryGetValue(monthKey, out var shard))
                    _shards[monthKey] = shard = new InMemorySellStore();
                return shard;
            }
        }

        public IReadOnlyList<string> KnownMonthKeys()
        {
            lock (_gate) return _shards.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray();
        }
    }

    private sealed class InMemorySellStore : IFlowerRackSellAttemptStore
    {
        private readonly object _gate = new();
        private FlowerRackSellAttemptLedger? _ledger;
        private bool _leaseHeld;
        private int _readCount;

        public InMemorySellStore(FlowerRackSellAttemptLedger? ledger = null) => _ledger = ledger;

        public bool BlockFirstRead { get; set; }
        public ManualResetEventSlim? FirstReadEntered { get; set; }
        public ManualResetEventSlim? ReleaseFirstRead { get; set; }
        public Exception? ReadException { get; set; }
        public FlowerRackSellAttemptLedger? Ledger { get { lock (_gate) return _ledger; } }

        public FlowerRackSellAttemptFileRead Read()
        {
            if (BlockFirstRead && Interlocked.Increment(ref _readCount) == 1)
            {
                FirstReadEntered?.Set();
                ReleaseFirstRead?.Wait();
            }
            if (ReadException is not null) throw ReadException;
            lock (_gate)
                return _ledger is null
                    ? new(FlowerRackSellAttemptFileStatus.Missing, null, null)
                    : new(FlowerRackSellAttemptFileStatus.Valid, _ledger, null);
        }

        public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage)
        {
            lock (_gate)
            {
                if (_leaseHeld) { errorMessage = "in-memory lease held"; return null; }
                _leaseHeld = true; errorMessage = null;
                return new MemoryLease(() => { lock (_gate) _leaseHeld = false; });
            }
        }

        public void Write(FlowerRackSellAttemptLedger ledger)
        {
            lock (_gate) _ledger = ledger;
        }

        private sealed class MemoryLease(Action release) : ILedgerLease
        {
            private bool _released;
            public void Dispose()
            {
                if (_released) return;
                _released = true;
                release();
            }
        }
    }
}
