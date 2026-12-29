using System.Collections.Immutable;
using MyGardenWorld.Game.FlowerRack;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.FlowerRack;

namespace MyGardenWorld.Game.Tests;

public sealed class FlowerRackMakeAttemptArchiveCoordinatorTests
{
    private static FlowerRackMakeAttemptEntry Entry(long id, string dayKey, long artId, FlowerRackMakeAttemptPhase phase, int rejection = FlowerRackMakeAttemptRules.NoRejection)
        => new(id, dayKey, artId, 1000 + id, phase, rejection);

    private static FlowerRackMakeAttemptLedger Ledger(params FlowerRackMakeAttemptEntry[] entries)
        => new(ImmutableArray.Create(entries));

    private static string Day(int offset) => DateOnly.FromDateTime(new DateTime(2026, 1, 1)).AddDays(offset).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public void archive_moves_prior_day_terminal_entries_only()
    {
        var live = new InMemoryMakeAttemptStore(Ledger(
            Entry(1, "2026-12-27", 1, FlowerRackMakeAttemptPhase.Confirmed),
            Entry(2, "2026-12-27", 2, FlowerRackMakeAttemptPhase.Rejected, (int)FlowerRackMakeRejectionCategory.NoMaterial),
            Entry(3, "2026-12-27", 3, FlowerRackMakeAttemptPhase.Reserved),
            Entry(4, "2026-12-27", 4, FlowerRackMakeAttemptPhase.Pending),
            Entry(5, "2026-12-27", 5, FlowerRackMakeAttemptPhase.LockedUnknown),
            Entry(6, "2026-12-28", 6, FlowerRackMakeAttemptPhase.Confirmed),
            Entry(7, "2026-12-29", 7, FlowerRackMakeAttemptPhase.Rejected, (int)FlowerRackMakeRejectionCategory.ServerRejected)));
        var shards = new Dictionary<string, InMemoryMakeAttemptStore>();
        var outcome = FlowerRackMakeAttemptArchiveCoordinator.Archive(live, month =>
            shards.TryGetValue(month, out var shard) ? shard : shards[month] = new InMemoryMakeAttemptStore(), "2026-12-28");
        Assert.Equal(FlowerRackMakeAttemptArchiveCoordinator.ArchiveOutcome.Archived, outcome);
        Assert.Equal(new long[] { 3, 4, 5, 6, 7 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 1, 2 }, shards["2026-12"].Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void archive_no_archivable_entries_writes_nothing()
    {
        var live = new InMemoryMakeAttemptStore(Ledger(Entry(1, "2026-12-28", 1, FlowerRackMakeAttemptPhase.Confirmed)));
        var outcome = FlowerRackMakeAttemptArchiveCoordinator.Archive(live, _ => new InMemoryMakeAttemptStore(), "2026-12-28");
        Assert.Equal(FlowerRackMakeAttemptArchiveCoordinator.ArchiveOutcome.NoArchivableEntries, outcome);
        Assert.False(live.Wrote);
        Assert.Equal(new long[] { 1 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void archive_rejects_invalid_current_day_key_without_writing()
    {
        var live = new InMemoryMakeAttemptStore(Ledger(Entry(1, "2026-12-27", 1, FlowerRackMakeAttemptPhase.Confirmed)));
        var shard = new InMemoryMakeAttemptStore();
        foreach (var dayKey in new string?[] { "2026-2-3", "2026-02-30", " ", " 2026-12-28", "2026-12-28 ", "2026/12/28", null })
        {
            Assert.Equal(FlowerRackMakeAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
                FlowerRackMakeAttemptArchiveCoordinator.Archive(live, _ => shard, dayKey));
            Assert.False(live.Wrote);
            Assert.False(shard.Wrote);
        }
    }

    [Fact]
    public void archive_rejects_invalid_live_ledger_without_writing()
    {
        var live = new InMemoryMakeAttemptStore(Ledger(Entry(1, "2026-2-3", 1, FlowerRackMakeAttemptPhase.Confirmed)));
        var shard = new InMemoryMakeAttemptStore();
        Assert.Equal(FlowerRackMakeAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            FlowerRackMakeAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.False(live.Wrote);
        Assert.False(shard.Wrote);
    }

    [Fact]
    public void archive_rejects_invalid_shard_read_without_writing()
    {
        var live = new InMemoryMakeAttemptStore(Ledger(Entry(1, "2026-12-27", 1, FlowerRackMakeAttemptPhase.Confirmed)));
        var shard = new InMemoryMakeAttemptStore { ReturnInvalid = true };
        Assert.Equal(FlowerRackMakeAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            FlowerRackMakeAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.False(live.Wrote);
        Assert.False(shard.Wrote);
    }

    [Fact]
    public void archive_treats_missing_shard_as_empty()
    {
        var live = new InMemoryMakeAttemptStore(Ledger(Entry(1, "2026-12-27", 1, FlowerRackMakeAttemptPhase.Confirmed)));
        var shard = new InMemoryMakeAttemptStore();
        Assert.Equal(FlowerRackMakeAttemptArchiveCoordinator.ArchiveOutcome.Archived,
            FlowerRackMakeAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.Equal(new long[] { 1 }, shard.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Empty(live.Ledger!.Entries);
    }

    [Fact]
    public void archive_499_plus_one_reaches_500_and_501_is_unavailable_without_writing()
    {
        var fill = Enumerable.Range(1, FlowerRackMakeAttemptRules.MaxArchivedAttemptsPerMonth - 1)
            .Select(i => Entry(i, Day(i - 1), i, FlowerRackMakeAttemptPhase.Confirmed)).ToArray();
        var shard = new InMemoryMakeAttemptStore(Ledger(fill));
        var live = new InMemoryMakeAttemptStore(Ledger(Entry(500, Day(499), 500, FlowerRackMakeAttemptPhase.Confirmed)));
        Assert.Equal(FlowerRackMakeAttemptArchiveCoordinator.ArchiveOutcome.Archived,
            FlowerRackMakeAttemptArchiveCoordinator.Archive(live, _ => shard, Day(500)));
        Assert.Equal(FlowerRackMakeAttemptRules.MaxArchivedAttemptsPerMonth, shard.Ledger!.Entries.Length);

        var live2 = new InMemoryMakeAttemptStore(Ledger(Entry(501, Day(500), 501, FlowerRackMakeAttemptPhase.Confirmed)));
        var outcome = FlowerRackMakeAttemptArchiveCoordinator.Archive(live2, _ => shard, Day(501));
        Assert.Equal(FlowerRackMakeAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, outcome);
        Assert.False(live2.Wrote);
        Assert.Equal(FlowerRackMakeAttemptRules.MaxArchivedAttemptsPerMonth, shard.Ledger!.Entries.Length);
    }

    [Fact]
    public void archive_months_are_independent_and_one_full_month_blocks_whole_run()
    {
        var december = new InMemoryMakeAttemptStore(Ledger(Enumerable.Range(1, FlowerRackMakeAttemptRules.MaxArchivedAttemptsPerMonth)
            .Select(i => Entry(i, Day(i - 1), i, FlowerRackMakeAttemptPhase.Confirmed)).ToArray()));
        var november = new InMemoryMakeAttemptStore();
        var live = new InMemoryMakeAttemptStore(Ledger(
            Entry(501, "2026-11-30", 501, FlowerRackMakeAttemptPhase.Confirmed),
            Entry(502, "2026-12-27", 502, FlowerRackMakeAttemptPhase.Confirmed)));
        var outcome = FlowerRackMakeAttemptArchiveCoordinator.Archive(live,
            month => month == "2026-11" ? november : december, "2026-12-28");
        Assert.Equal(FlowerRackMakeAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, outcome);
        Assert.False(live.Wrote);
        Assert.False(november.Wrote);
        Assert.False(december.Wrote);
        Assert.Equal(new long[] { 501, 502 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void archive_reports_unavailable_while_shard_lease_held()
    {
        var live = new InMemoryMakeAttemptStore(Ledger(Entry(1, "2026-12-27", 1, FlowerRackMakeAttemptPhase.Confirmed)));
        var shard = new InMemoryMakeAttemptStore();
        using var held = shard.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        Assert.Equal(FlowerRackMakeAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            FlowerRackMakeAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.False(live.Wrote);
        Assert.False(shard.Wrote);
        held.Dispose();
        Assert.Equal(FlowerRackMakeAttemptArchiveCoordinator.ArchiveOutcome.Archived,
            FlowerRackMakeAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
    }

    [Fact]
    public void archive_shard_write_failure_keeps_live_and_retry_succeeds()
    {
        var live = new InMemoryMakeAttemptStore(Ledger(Entry(1, "2026-12-27", 1, FlowerRackMakeAttemptPhase.Confirmed)));
        var shard = new InMemoryMakeAttemptStore { FailWrite = true };
        Assert.Equal(FlowerRackMakeAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            FlowerRackMakeAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.Equal(new long[] { 1 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        shard.FailWrite = false;
        Assert.Equal(FlowerRackMakeAttemptArchiveCoordinator.ArchiveOutcome.Archived,
            FlowerRackMakeAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.Equal(new long[] { 1 }, shard.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void archive_live_write_failure_after_shard_write_retries_idempotently()
    {
        var live = new InMemoryMakeAttemptStore(Ledger(Entry(1, "2026-12-27", 1, FlowerRackMakeAttemptPhase.Confirmed))) { FailWrite = true };
        var shard = new InMemoryMakeAttemptStore();
        Assert.Equal(FlowerRackMakeAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            FlowerRackMakeAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.Equal(new long[] { 1 }, shard.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 1 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        live.FailWrite = false;
        Assert.Equal(FlowerRackMakeAttemptArchiveCoordinator.ArchiveOutcome.Archived,
            FlowerRackMakeAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.Equal(new long[] { 1 }, shard.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Empty(live.Ledger!.Entries);
    }

    [Fact]
    public void archive_write_readback_mismatch_is_unavailable()
    {
        var live = new InMemoryMakeAttemptStore(Ledger(Entry(1, "2026-12-27", 1, FlowerRackMakeAttemptPhase.Confirmed)));
        var shard = new InMemoryMakeAttemptStore { MismatchAfterWrite = true };
        Assert.Equal(FlowerRackMakeAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            FlowerRackMakeAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.False(live.Wrote);
    }

    [Fact]
    public void archive_rejects_business_key_conflict_in_shard()
    {
        var live = new InMemoryMakeAttemptStore(Ledger(Entry(2, "2026-12-27", 1, FlowerRackMakeAttemptPhase.Confirmed)));
        var shard = new InMemoryMakeAttemptStore(Ledger(Entry(1, "2026-12-27", 1, FlowerRackMakeAttemptPhase.Confirmed)));
        Assert.Equal(FlowerRackMakeAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            FlowerRackMakeAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.False(live.Wrote);
        Assert.False(shard.Wrote);
    }

    [Fact]
    public void archive_rejects_non_terminal_entry_in_shard()
    {
        var live = new InMemoryMakeAttemptStore(Ledger(Entry(2, "2026-12-27", 2, FlowerRackMakeAttemptPhase.Confirmed)));
        var shard = new InMemoryMakeAttemptStore(Ledger(Entry(1, "2026-12-27", 1, FlowerRackMakeAttemptPhase.Pending)));
        Assert.Equal(FlowerRackMakeAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            FlowerRackMakeAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.False(live.Wrote);
        Assert.False(shard.Wrote);
    }

    private sealed class InMemoryMakeAttemptStore : IFlowerRackMakeAttemptStore
    {
        private readonly object _gate = new();
        private FlowerRackMakeAttemptLedger? _ledger;
        private bool _leaseHeld;
        public InMemoryMakeAttemptStore(FlowerRackMakeAttemptLedger? ledger = null) => _ledger = ledger;
        public bool FailWrite { get; set; }
        public bool ReturnInvalid { get; set; }
        public bool MismatchAfterWrite { get; set; }
        public bool Wrote { get; private set; }
        public FlowerRackMakeAttemptLedger? Ledger { get { lock (_gate) return _ledger; } }
        public FlowerRackMakeAttemptFileRead Read()
        {
            lock (_gate)
            {
                if (ReturnInvalid) return new(FlowerRackMakeAttemptFileStatus.Invalid, null, "invalid");
                if (Wrote && MismatchAfterWrite && _ledger is { Entries.Length: > 0 })
                    return new(FlowerRackMakeAttemptFileStatus.Valid, new FlowerRackMakeAttemptLedger(_ledger.Entries.RemoveAt(0)), null);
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
        public void Write(FlowerRackMakeAttemptLedger ledger)
        {
            if (FailWrite) throw new IOException("write failed");
            lock (_gate) { _ledger = ledger; Wrote = true; }
        }
        private sealed class MemoryLease(Action release) : ILedgerLease
        {
            private bool _released;
            public void Dispose() { if (_released) return; _released = true; release(); }
        }
    }
}
