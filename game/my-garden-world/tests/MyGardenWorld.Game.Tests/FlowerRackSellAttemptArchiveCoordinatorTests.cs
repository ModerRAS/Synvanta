using System.Collections.Immutable;
using MyGardenWorld.Game.FlowerRack;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.FlowerRack;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class FlowerRackSellAttemptArchiveCoordinatorTests
{
    private static FlowerRackSellAttemptEntry Entry(long attemptId, string dayKey, string sellKey, FlowerRackSellAttemptPhase phase, int rejection = -1) =>
        new(attemptId, dayKey, sellKey, 1, 1000 + attemptId, phase, rejection);

    private static FlowerRackSellAttemptLedger Ledger(params FlowerRackSellAttemptEntry[] entries) =>
        new(ImmutableArray.Create(entries));

    [Fact]
    public void archive_moves_prior_day_terminal_only_and_keeps_nonterminal_live()
    {
        var live = new InMemorySellStore(Ledger(
            Entry(1, "2026-12-27", "prior-confirmed", FlowerRackSellAttemptPhase.Confirmed),
            Entry(2, "2026-12-27", "prior-rejected", FlowerRackSellAttemptPhase.Rejected, (int)FlowerRackSellRejectionCategory.NoMatureItem),
            Entry(3, "2026-12-29", "same-confirmed", FlowerRackSellAttemptPhase.Confirmed),
            Entry(4, "2026-12-28", "prior-reserved", FlowerRackSellAttemptPhase.Reserved),
            Entry(5, "2026-12-28", "prior-pending", FlowerRackSellAttemptPhase.Pending),
            Entry(6, "2026-12-28", "prior-locked", FlowerRackSellAttemptPhase.LockedUnknown)));
        var shard = new InMemorySellStore();

        var outcome = FlowerRackSellAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-29");

        Assert.Equal(FlowerRackSellAttemptArchiveCoordinator.ArchiveOutcome.Archived, outcome);
        Assert.Equal(new long[] { 3, 4, 5, 6 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 1, 2 }, shard.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void archive_reports_no_archivable_entries_without_writing()
    {
        var live = new InMemorySellStore(Ledger(
            Entry(1, "2026-12-29", "same-day", FlowerRackSellAttemptPhase.Confirmed),
            Entry(2, "2026-12-30", "future-day", FlowerRackSellAttemptPhase.Confirmed)));
        var shard = new InMemorySellStore();

        var outcome = FlowerRackSellAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-29");

        Assert.Equal(FlowerRackSellAttemptArchiveCoordinator.ArchiveOutcome.NoArchivableEntries, outcome);
        Assert.Equal(0, live.WriteCount);
        Assert.Equal(0, shard.WriteCount);
        Assert.Equal(new long[] { 1, 2 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Theory]
    [InlineData("2026-2-3")]
    [InlineData("2026-02-30")]
    [InlineData(" ")]
    [InlineData(" 2026-12-29")]
    [InlineData("2026-12-29 ")]
    [InlineData("2026/12/29")]
    public void archive_rejects_non_canonical_current_day_key_without_writing(string currentDayKey)
    {
        var live = new InMemorySellStore(Ledger(Entry(1, "2026-12-28", "prior", FlowerRackSellAttemptPhase.Confirmed)));
        var shard = new InMemorySellStore();

        Assert.Equal(FlowerRackSellAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            FlowerRackSellAttemptArchiveCoordinator.Archive(live, _ => shard, currentDayKey));
        Assert.Equal(0, live.WriteCount);
        Assert.Equal(0, shard.WriteCount);
    }

    [Fact]
    public void archive_shards_by_month_independently_in_ascending_order()
    {
        var live = new InMemorySellStore(Ledger(
            Entry(1, "2026-11-30", "nov", FlowerRackSellAttemptPhase.Confirmed),
            Entry(2, "2026-12-27", "dec", FlowerRackSellAttemptPhase.Confirmed),
            Entry(3, "2026-12-29", "same-day", FlowerRackSellAttemptPhase.Confirmed)));
        var shards = new Dictionary<string, InMemorySellStore>(StringComparer.Ordinal);
        var requested = new List<string>();

        var outcome = FlowerRackSellAttemptArchiveCoordinator.Archive(live, monthKey =>
        {
            requested.Add(monthKey);
            if (!shards.TryGetValue(monthKey, out var shard)) shards[monthKey] = shard = new InMemorySellStore();
            return shard;
        }, "2026-12-29");

        Assert.Equal(FlowerRackSellAttemptArchiveCoordinator.ArchiveOutcome.Archived, outcome);
        Assert.Equal("2026-11,2026-12", string.Join(",", requested));
        Assert.Equal(1L, Assert.Single(shards["2026-11"].Ledger!.Entries).AttemptId);
        Assert.Equal(2L, Assert.Single(shards["2026-12"].Ledger!.Entries).AttemptId);
        Assert.Equal(new long[] { 3 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void archive_reports_unavailable_when_month_shard_is_full_and_writes_nothing()
    {
        var full = Enumerable.Range(1, FlowerRackSellAttemptRules.MaxArchivedAttemptsPerMonth)
            .Select(i => Entry(i, "2026-12-27", "k" + i, FlowerRackSellAttemptPhase.Confirmed)).ToArray();
        var shard = new InMemorySellStore(Ledger(full));
        var live = new InMemorySellStore(Ledger(
            Entry(FlowerRackSellAttemptRules.MaxArchivedAttemptsPerMonth + 1L, "2026-12-26", "overflow", FlowerRackSellAttemptPhase.Confirmed)));

        var outcome = FlowerRackSellAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28");

        Assert.Equal(FlowerRackSellAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, outcome);
        Assert.Equal(FlowerRackSellAttemptRules.MaxArchivedAttemptsPerMonth, shard.Ledger!.Entries.Length);
        Assert.Equal(0, shard.WriteCount);
        Assert.Equal(0, live.WriteCount);
        Assert.Equal(new long[] { FlowerRackSellAttemptRules.MaxArchivedAttemptsPerMonth + 1L },
            live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void archive_reports_unavailable_when_shard_read_throws_and_live_untouched()
    {
        var live = new InMemorySellStore(Ledger(Entry(1, "2026-12-27", "prior", FlowerRackSellAttemptPhase.Confirmed)));
        var shard = new InMemorySellStore { ReadException = new InvalidOperationException("shard read failed") };

        Assert.Equal(FlowerRackSellAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            FlowerRackSellAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.Equal(new long[] { 1 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void archive_reports_unavailable_when_shard_write_fails_and_live_untouched()
    {
        var live = new InMemorySellStore(Ledger(Entry(1, "2026-12-27", "prior", FlowerRackSellAttemptPhase.Confirmed)));
        var shard = new InMemorySellStore { FailWrite = true };

        Assert.Equal(FlowerRackSellAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            FlowerRackSellAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.Equal(new long[] { 1 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void archive_reports_unavailable_when_live_write_fails_after_shard_write_and_retry_is_idempotent()
    {
        var live = new InMemorySellStore(Ledger(Entry(1, "2026-12-27", "prior", FlowerRackSellAttemptPhase.Confirmed)))
        { FailWrite = true };
        var shard = new InMemorySellStore();

        Assert.Equal(FlowerRackSellAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            FlowerRackSellAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.Equal(new long[] { 1 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 1 }, shard.Ledger!.Entries.Select(e => e.AttemptId).ToArray());

        live.FailWrite = false;
        Assert.Equal(FlowerRackSellAttemptArchiveCoordinator.ArchiveOutcome.Archived,
            FlowerRackSellAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.Equal(new long[] { 1 }, shard.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Empty(live.Ledger!.Entries);
    }

    [Fact]
    public void archive_reports_unavailable_when_shard_readback_mismatches()
    {
        var live = new InMemorySellStore(Ledger(Entry(1, "2026-12-27", "prior", FlowerRackSellAttemptPhase.Confirmed)));
        var shard = new InMemorySellStore { MismatchOnReadAfterWrite = true };

        Assert.Equal(FlowerRackSellAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            FlowerRackSellAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.Equal(new long[] { 1 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void archive_reports_unavailable_when_live_lease_held()
    {
        var live = new InMemorySellStore(Ledger(Entry(1, "2026-12-27", "prior", FlowerRackSellAttemptPhase.Confirmed)));
        using var held = live.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);

        Assert.Equal(FlowerRackSellAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            FlowerRackSellAttemptArchiveCoordinator.Archive(live, _ => new InMemorySellStore(), "2026-12-28"));
        Assert.Equal(new long[] { 1 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void archive_reports_unavailable_when_shard_conflicts_with_existing_entry()
    {
        var live = new InMemorySellStore(Ledger(Entry(1, "2026-12-27", "new-key", FlowerRackSellAttemptPhase.Confirmed)));
        var shard = new InMemorySellStore(Ledger(Entry(1, "2026-12-26", "old-key", FlowerRackSellAttemptPhase.Confirmed)));

        Assert.Equal(FlowerRackSellAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            FlowerRackSellAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.Equal(0, shard.WriteCount);
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void archive_merges_into_existing_shard_sorted()
    {
        var live = new InMemorySellStore(Ledger(
            Entry(1, "2026-12-26", "a", FlowerRackSellAttemptPhase.Confirmed),
            Entry(3, "2026-12-27", "c", FlowerRackSellAttemptPhase.Confirmed)));
        var shard = new InMemorySellStore(Ledger(Entry(2, "2026-12-26", "b", FlowerRackSellAttemptPhase.Confirmed)));

        Assert.Equal(FlowerRackSellAttemptArchiveCoordinator.ArchiveOutcome.Archived,
            FlowerRackSellAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.Equal(new long[] { 1, 2, 3 }, shard.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Empty(live.Ledger!.Entries);
    }

    [Fact]
    public void archive_reports_unavailable_for_non_canonical_day_key_in_live()
    {
        var live = new InMemorySellStore(Ledger(Entry(1, "2026-2-3", "dirty", FlowerRackSellAttemptPhase.Confirmed)));
        Assert.Equal(FlowerRackSellAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            FlowerRackSellAttemptArchiveCoordinator.Archive(live, _ => new InMemorySellStore(), "2026-12-28"));
        Assert.Equal(0, live.WriteCount);
    }

    private sealed class InMemorySellStore : IFlowerRackSellAttemptStore
    {
        private readonly object _gate = new();
        private FlowerRackSellAttemptLedger? _ledger;
        private bool _leaseHeld;

        public InMemorySellStore(FlowerRackSellAttemptLedger? ledger = null) => _ledger = ledger;

        public FlowerRackSellAttemptLedger? Ledger { get { lock (_gate) return _ledger; } }
        public bool FailWrite { get; set; }
        public bool MismatchOnReadAfterWrite { get; set; }
        public Exception? ReadException { get; set; }
        public Exception? AcquireException { get; set; }
        public int WriteCount { get; private set; }
        private bool _wrote;

        public FlowerRackSellAttemptFileRead Read()
        {
            if (ReadException is not null) throw ReadException;
            lock (_gate)
            {
                if (MismatchOnReadAfterWrite && _wrote && _ledger is { Entries.Length: > 0 })
                    return new(FlowerRackSellAttemptFileStatus.Valid, new(_ledger.Entries.RemoveAt(0)), null);
                return _ledger is null
                    ? new(FlowerRackSellAttemptFileStatus.Missing, null, null)
                    : new(FlowerRackSellAttemptFileStatus.Valid, _ledger, null);
            }
        }

        public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage)
        {
            if (AcquireException is not null) throw AcquireException;
            lock (_gate)
            {
                if (_leaseHeld) { errorMessage = "in-memory lease held"; return null; }
                _leaseHeld = true; errorMessage = null;
                return new MemoryLease(() => { lock (_gate) _leaseHeld = false; });
            }
        }

        public void Write(FlowerRackSellAttemptLedger ledger)
        {
            if (FailWrite) throw new IOException("in-memory write failed.");
            lock (_gate) { _ledger = ledger; _wrote = true; }
            WriteCount++;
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
