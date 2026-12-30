using System.Collections.Immutable;
using MyGardenWorld.Game.BenefitBox;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.BenefitBox;

namespace MyGardenWorld.Game.Tests;

public sealed class BenefitBoxDrawAttemptLocalEntryTests
{
    private static BenefitBoxDrawAttemptEntry Confirmed(long attemptId, string dayKey, long drawNo) =>
        new(attemptId, dayKey, drawNo, 1000 + attemptId, BenefitBoxDrawAttemptPhase.Confirmed, -1);

    [Fact]
    public void full_live_ledger_archives_then_reserve_next_uses_archived_high_water_mark()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bb-entry-" + Guid.NewGuid().ToString("N"));
        try
        {
            var storage = new FileSystemLedgerStorage();
            var live = new BenefitBoxDrawAttemptFileStore(Path.Combine(dir, "live.json"), storage);
            var resolver = new BenefitBoxDrawAttemptArchiveFileResolver(Path.Combine(dir, "archive.json"), storage, path => new BenefitBoxDrawAttemptArchiveFileStore(path, storage));
            var entry = new BenefitBoxDrawAttemptLocalEntry(live, resolver);
            var entries = Enumerable.Range(1, BenefitBoxDrawAttemptRules.MaxKeptAttempts)
                .Select(i => Confirmed(i, "2026-12-27", i)).ToArray();
            Assert.True(live.Write(new BenefitBoxDrawAttemptLedger(ImmutableArray.Create(entries))));

            var archived = entry.Archive("2026-12-28", BenefitBoxDrawAttemptArchiveTrigger.CapacityPressure);
            Assert.Equal(BenefitBoxDrawAttemptArchiveCoordinator.ArchiveOutcome.Archived, archived);
            Assert.Empty(live.Read().Ledger!.Entries);

            var shard = resolver.ForMonth("2026-12").Read();
            Assert.Equal(BenefitBoxDrawAttemptFileStatus.Valid, shard.Status);
            Assert.Equal(BenefitBoxDrawAttemptRules.MaxKeptAttempts, shard.Ledger!.Entries.Length);
            Assert.Equal("2026-12", string.Join(",", resolver.KnownMonthKeys()));

            // The live ledger is empty, so a live-only maximum would reuse id 1.
            var outcome = entry.ReserveNext("2026-12-28", 1, 2000, out var attemptId);
            Assert.Equal(BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Reserved, outcome);
            Assert.Equal(BenefitBoxDrawAttemptRules.MaxKeptAttempts + 1L, attemptId);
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
        var dir = Path.Combine(Path.GetTempPath(), "bb-entry-" + Guid.NewGuid().ToString("N"));
        try
        {
            var storage = new FileSystemLedgerStorage();
            var live = new BenefitBoxDrawAttemptFileStore(Path.Combine(dir, "live.json"), storage);
            var entry = new BenefitBoxDrawAttemptLocalEntry(live,
                new BenefitBoxDrawAttemptArchiveFileResolver(Path.Combine(dir, "archive.json"), storage, path => new BenefitBoxDrawAttemptArchiveFileStore(path, storage)));

            Assert.Equal(BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Reserved,
                entry.ReserveNext("2026-12-28", 1, 2000, out var attemptId));
            Assert.Equal(1L, attemptId);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void archive_trigger_is_label_only_all_triggers_produce_same_result()
    {
        foreach (var trigger in Enum.GetValues<BenefitBoxDrawAttemptArchiveTrigger>())
        {
            var live = new InMemoryDrawAttemptStore(new BenefitBoxDrawAttemptLedger(ImmutableArray.Create(
                Confirmed(1, "2026-12-27", 1),
                Confirmed(2, "2026-12-28", 1))));
            var resolver = new InMemoryArchiveResolver();
            var entry = new BenefitBoxDrawAttemptLocalEntry(live, resolver);

            Assert.Equal(BenefitBoxDrawAttemptArchiveCoordinator.ArchiveOutcome.Archived,
                entry.Archive("2026-12-28", trigger));
            Assert.Equal(new long[] { 2 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
            var shard = (InMemoryDrawAttemptStore)resolver.ForMonth("2026-12");
            Assert.Equal(new long[] { 1 }, shard.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        }
    }

    [Fact]
    public void reserve_next_reports_unavailable_while_live_lease_held_and_retry_succeeds()
    {
        var live = new InMemoryDrawAttemptStore();
        var entry = new BenefitBoxDrawAttemptLocalEntry(live, new InMemoryArchiveResolver());
        using var held = live.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);

        Assert.Equal(BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext("2026-12-28", 1, 2000, out var blockedId));
        Assert.Equal(0L, blockedId);
        Assert.Null(live.Ledger);

        held.Dispose();
        Assert.Equal(BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Reserved,
            entry.ReserveNext("2026-12-28", 1, 2000, out var attemptId));
        Assert.Equal(1L, attemptId);
    }

    [Fact]
    public void reserve_next_reports_unavailable_while_shard_lease_held_and_retry_uses_shard_high_water_mark()
    {
        var live = new InMemoryDrawAttemptStore();
        var resolver = new InMemoryArchiveResolver();
        var shard = resolver.ForMonth("2026-12");
        Assert.True(shard.Write(new BenefitBoxDrawAttemptLedger(ImmutableArray.Create(Confirmed(5, "2026-12-27", 1)))));
        var entry = new BenefitBoxDrawAttemptLocalEntry(live, resolver);
        using var held = shard.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);

        Assert.Equal(BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext("2026-12-28", 1, 2000, out var blockedId));
        Assert.Equal(0L, blockedId);
        Assert.Null(live.Ledger);

        held.Dispose();
        Assert.Equal(BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Reserved,
            entry.ReserveNext("2026-12-28", 1, 2000, out var attemptId));
        Assert.Equal(6L, attemptId);
    }

    [Fact]
    public async Task concurrent_reserve_next_at_most_one_succeeds_and_retry_completes_without_duplicates()
    {
        var live = new InMemoryDrawAttemptStore
        {
            BlockFirstRead = true,
            FirstReadEntered = new ManualResetEventSlim(false),
            ReleaseFirstRead = new ManualResetEventSlim(false),
        };
        var entry = new BenefitBoxDrawAttemptLocalEntry(live, new InMemoryArchiveResolver());

        // First call holds the live lease and blocks inside its (leased) read.
        var firstTask = Task.Run(() =>
        {
            var outcome = entry.ReserveNext("2026-12-28", 1, 2000, out var id);
            return (Outcome: outcome, Id: id);
        });
        Assert.True(live.FirstReadEntered!.Wait(TimeSpan.FromSeconds(10)));

        // Second call overlaps the first's held lease: it must fail without writing.
        Assert.Equal(BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext("2026-12-28", 2, 2000, out var secondBlockedId));
        Assert.Equal(0L, secondBlockedId);

        live.ReleaseFirstRead!.Set();
        var first = await firstTask;
        Assert.Equal(BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Reserved, first.Outcome);
        Assert.Equal(1L, first.Id);

        // The failed caller retries safely and gets the next id, not a duplicate.
        Assert.Equal(BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Reserved,
            entry.ReserveNext("2026-12-28", 2, 2000, out var secondId));
        Assert.Equal(2L, secondId);
        Assert.Equal(new long[] { 1, 2 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void parallel_reserve_next_calls_never_duplicate_attempt_ids()
    {
        var live = new InMemoryDrawAttemptStore();
        var entry = new BenefitBoxDrawAttemptLocalEntry(live, new InMemoryArchiveResolver());
        const int count = 24;

        var firstRound = new (long DrawNo, BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome Outcome)[count];
        Parallel.For(0, count, i =>
        {
            var outcome = entry.ReserveNext("2026-12-28", i + 1, 2000, out _);
            // Only success or lease-busy may happen; a shared max+1 race would
            // surface here as IdNotIncreasing / AlreadyRecorded.
            Assert.True(outcome is BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Reserved
                or BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Unavailable);
            firstRound[i] = (i + 1, outcome);
        });

        // Lease-busy failures are safe to retry; every draw number eventually reserves.
        foreach (var (drawNo, outcome) in firstRound)
        {
            if (outcome == BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Reserved) continue;
            var retryOutcome = BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Unavailable;
            for (var attempt = 0; attempt < 10 && retryOutcome != BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Reserved; attempt++)
                retryOutcome = entry.ReserveNext("2026-12-28", drawNo, 2000, out _);
            Assert.Equal(BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Reserved, retryOutcome);
        }

        var ids = live.Ledger!.Entries.Select(e => e.AttemptId).ToArray();
        Assert.Equal(count, ids.Length);
        Assert.Equal(ids.Length, ids.Distinct().Count());
        Assert.Equal(Enumerable.Range(1, count).Select(i => (long)i).ToArray(), ids.OrderBy(id => id).ToArray());
    }

    private static BenefitBoxDrawAttemptEntry Pending(long attemptId, string dayKey, long drawNo) =>
        new(attemptId, dayKey, drawNo, 1000 + attemptId, BenefitBoxDrawAttemptPhase.Pending, -1);

    [Fact]
    public void reserve_next_after_archiving_old_day_confirmed_rejects_same_day_and_draw_no_without_writing_live()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bb-entry-" + Guid.NewGuid().ToString("N"));
        try
        {
            var storage = new FileSystemLedgerStorage();
            var live = new BenefitBoxDrawAttemptFileStore(Path.Combine(dir, "live.json"), storage);
            var resolver = new BenefitBoxDrawAttemptArchiveFileResolver(Path.Combine(dir, "archive.json"), storage, path => new BenefitBoxDrawAttemptArchiveFileStore(path, storage));
            var entry = new BenefitBoxDrawAttemptLocalEntry(live, resolver);
            Assert.True(live.Write(new BenefitBoxDrawAttemptLedger(ImmutableArray.Create(Confirmed(1, "2026-12-27", 1)))));

            Assert.Equal(BenefitBoxDrawAttemptArchiveCoordinator.ArchiveOutcome.Archived,
                entry.Archive("2026-12-28", BenefitBoxDrawAttemptArchiveTrigger.CrossDay));
            Assert.Empty(live.Read().Ledger!.Entries);
            var liveBefore = File.ReadAllText(live.FullPath);

            // The only copy of (2026-12-27, 1) now lives in the 2026-12 shard. Re-reserving
            // it must be rejected, not re-reserved at max + 1, and the live file must not be written.
            Assert.Equal(BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.DrawDayAlreadyAttempted,
                entry.ReserveNext("2026-12-27", 1, 3000, out var attemptId));
            Assert.Equal(0L, attemptId);
            Assert.Equal(liveBefore, File.ReadAllText(live.FullPath));
            Assert.Empty(live.Read().Ledger!.Entries);

            // A rejection consumes no id: the next fresh reservation still uses the archived high-water mark.
            Assert.Equal(BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Reserved,
                entry.ReserveNext("2026-12-28", 1, 3000, out var nextId));
            Assert.Equal(2L, nextId);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void reserve_next_rejects_duplicate_key_across_multiple_month_shards_and_keeps_high_water_mark()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bb-entry-" + Guid.NewGuid().ToString("N"));
        try
        {
            var storage = new FileSystemLedgerStorage();
            var live = new BenefitBoxDrawAttemptFileStore(Path.Combine(dir, "live.json"), storage);
            var resolver = new BenefitBoxDrawAttemptArchiveFileResolver(Path.Combine(dir, "archive.json"), storage, path => new BenefitBoxDrawAttemptArchiveFileStore(path, storage));
            var entry = new BenefitBoxDrawAttemptLocalEntry(live, resolver);
            Assert.True(live.Write(new BenefitBoxDrawAttemptLedger(ImmutableArray.Create(
                Confirmed(1, "2026-11-30", 1),
                Confirmed(2, "2026-12-27", 1),
                Confirmed(3, "2026-12-27", 2)))));

            Assert.Equal(BenefitBoxDrawAttemptArchiveCoordinator.ArchiveOutcome.Archived,
                entry.Archive("2026-12-28", BenefitBoxDrawAttemptArchiveTrigger.Manual));
            Assert.Equal("2026-11,2026-12", string.Join(",", resolver.KnownMonthKeys()));
            Assert.Empty(live.Read().Ledger!.Entries);

            // Each duplicate lives in a different monthly shard; both must block.
            Assert.Equal(BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.DrawDayAlreadyAttempted,
                entry.ReserveNext("2026-11-30", 1, 3000, out var novemberId));
            Assert.Equal(0L, novemberId);
            Assert.Equal(BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.DrawDayAlreadyAttempted,
                entry.ReserveNext("2026-12-27", 2, 3000, out var decemberId));
            Assert.Equal(0L, decemberId);
            Assert.Empty(live.Read().Ledger!.Entries);

            // High-water mark is still 3 across both shards.
            Assert.Equal(BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Reserved,
                entry.ReserveNext("2026-12-28", 1, 3000, out var nextId));
            Assert.Equal(4L, nextId);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void reserve_next_rejects_invalid_shard_file_without_writing_live()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bb-entry-" + Guid.NewGuid().ToString("N"));
        try
        {
            var storage = new FileSystemLedgerStorage();
            var live = new BenefitBoxDrawAttemptFileStore(Path.Combine(dir, "live.json"), storage);
            var resolver = new BenefitBoxDrawAttemptArchiveFileResolver(Path.Combine(dir, "archive.json"), storage, path => new BenefitBoxDrawAttemptArchiveFileStore(path, storage));
            var entry = new BenefitBoxDrawAttemptLocalEntry(live, resolver);
            // A malformed 2026-12 shard is Invalid; ReserveNext must fail closed instead of
            // trusting a live-only maximum.
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "archive-2026-12.json"), "{not-json");
            Assert.Contains("2026-12", resolver.KnownMonthKeys());

            Assert.Equal(BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Unavailable,
                entry.ReserveNext("2026-12-28", 1, 2000, out var attemptId));
            Assert.Equal(0L, attemptId);
            Assert.Equal(BenefitBoxDrawAttemptFileStatus.Missing, live.Read().Status);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void reserve_next_rejects_duplicate_key_in_shard_only_without_writing_live()
    {
        var live = new InMemoryDrawAttemptStore();
        var resolver = new InMemoryArchiveResolver();
        var shard = resolver.ForMonth("2026-12");
        Assert.True(shard.Write(new BenefitBoxDrawAttemptLedger(ImmutableArray.Create(Confirmed(5, "2026-12-27", 1)))));
        var entry = new BenefitBoxDrawAttemptLocalEntry(live, resolver);

        Assert.Equal(BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.DrawDayAlreadyAttempted,
            entry.ReserveNext("2026-12-27", 1, 2000, out var attemptId));
        Assert.Equal(0L, attemptId);
        Assert.Null(live.Ledger);

        // The shard high-water mark is untouched by the rejection.
        Assert.Equal(BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Reserved,
            entry.ReserveNext("2026-12-28", 1, 2000, out var nextId));
        Assert.Equal(6L, nextId);
    }

    [Fact]
    public void reserve_next_rejects_when_key_exists_in_both_live_and_shard_without_writing()
    {
        var live = new InMemoryDrawAttemptStore(new BenefitBoxDrawAttemptLedger(ImmutableArray.Create(Confirmed(1, "2026-12-27", 1))));
        var resolver = new InMemoryArchiveResolver();
        var shard = resolver.ForMonth("2026-12");
        Assert.True(shard.Write(new BenefitBoxDrawAttemptLedger(ImmutableArray.Create(Confirmed(2, "2026-12-27", 1)))));
        var entry = new BenefitBoxDrawAttemptLocalEntry(live, resolver);

        Assert.Equal(BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.DrawDayAlreadyAttempted,
            entry.ReserveNext("2026-12-27", 1, 2000, out var attemptId));
        Assert.Equal(0L, attemptId);
        Assert.Equal(new long[] { 1 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 2 }, ((InMemoryDrawAttemptStore)shard).Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void reserve_next_allows_same_draw_no_on_a_different_day()
    {
        var live = new InMemoryDrawAttemptStore(new BenefitBoxDrawAttemptLedger(ImmutableArray.Create(Confirmed(1, "2026-12-27", 1))));
        var resolver = new InMemoryArchiveResolver();
        var shard = resolver.ForMonth("2026-12");
        Assert.True(shard.Write(new BenefitBoxDrawAttemptLedger(ImmutableArray.Create(Confirmed(2, "2026-12-26", 1)))));
        var entry = new BenefitBoxDrawAttemptLocalEntry(live, resolver);

        Assert.Equal(BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Reserved,
            entry.ReserveNext("2026-12-28", 1, 2000, out var attemptId));
        Assert.Equal(3L, attemptId);
    }

    [Fact]
    public void reserve_next_rejects_shard_with_non_confirmed_entry_without_writing_live()
    {
        var live = new InMemoryDrawAttemptStore();
        var resolver = new InMemoryArchiveResolver();
        var shard = resolver.ForMonth("2026-12");
        // Archive shards only hold Confirmed entries; a non-terminal shard cannot be trusted.
        Assert.True(shard.Write(new BenefitBoxDrawAttemptLedger(ImmutableArray.Create(Pending(5, "2026-12-27", 1)))));
        var entry = new BenefitBoxDrawAttemptLocalEntry(live, resolver);

        Assert.Equal(BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext("2026-12-28", 1, 2000, out var attemptId));
        Assert.Equal(0L, attemptId);
        Assert.Null(live.Ledger);
    }

    private sealed class InMemoryArchiveResolver : IBenefitBoxDrawAttemptArchiveResolver
    {
        private readonly object _gate = new();
        private readonly Dictionary<string, InMemoryDrawAttemptStore> _shards = new(StringComparer.Ordinal);

        public IBenefitBoxDrawAttemptStore ForMonth(string monthKey)
        {
            lock (_gate)
            {
                if (!_shards.TryGetValue(monthKey, out var shard))
                    _shards[monthKey] = shard = new InMemoryDrawAttemptStore();
                return shard;
            }
        }

        public IReadOnlyList<string> KnownMonthKeys()
        {
            lock (_gate) return _shards.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray();
        }
    }

    private sealed class InMemoryDrawAttemptStore : IBenefitBoxDrawAttemptStore
    {
        private readonly object _gate = new();
        private BenefitBoxDrawAttemptLedger? _ledger;
        private bool _leaseHeld;
        private int _readCount;

        public InMemoryDrawAttemptStore(BenefitBoxDrawAttemptLedger? ledger = null) => _ledger = ledger;

        public bool BlockFirstRead { get; set; }
        public ManualResetEventSlim? FirstReadEntered { get; set; }
        public ManualResetEventSlim? ReleaseFirstRead { get; set; }

        public BenefitBoxDrawAttemptLedger? Ledger
        {
            get { lock (_gate) return _ledger; }
        }

        public BenefitBoxDrawAttemptFileRead Read()
        {
            if (BlockFirstRead && Interlocked.Increment(ref _readCount) == 1)
            {
                FirstReadEntered?.Set();
                ReleaseFirstRead?.Wait();
            }
            lock (_gate)
                return _ledger is null
                    ? new(BenefitBoxDrawAttemptFileStatus.Missing, null, null)
                    : new(BenefitBoxDrawAttemptFileStatus.Valid, _ledger, null);
        }

        public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage)
        {
            lock (_gate)
            {
                if (_leaseHeld)
                {
                    errorMessage = "in-memory lease held";
                    return null;
                }
                _leaseHeld = true;
                errorMessage = null;
                return new MemoryLease(() => { lock (_gate) _leaseHeld = false; });
            }
        }

        public bool Write(BenefitBoxDrawAttemptLedger? ledger)
        {
            if (ledger is null) return false;
            lock (_gate) _ledger = ledger;
            return true;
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
