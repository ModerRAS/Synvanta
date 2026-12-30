using System.Collections.Immutable;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Game.ResidentOrders;
using MyGardenWorld.Rules.ResidentOrders;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class ResidentOrderSubmitAttemptArchiveCoordinatorTests
{
    private static ResidentOrderSubmitAttemptEntry Entry(long id, string dayKey, long boxId, string orderId, ResidentOrderSubmitAttemptPhase phase, int rejection = ResidentOrderSubmitAttemptRules.NoRejection)
        => new(id, dayKey, boxId, orderId, 1000 + id, phase, rejection);

    private static ResidentOrderSubmitAttemptLedger Ledger(params ResidentOrderSubmitAttemptEntry[] entries)
        => new(ImmutableArray.Create(entries));

    private static string Day(int offset) => DateOnly.FromDateTime(new DateTime(2026, 1, 1)).AddDays(offset).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public void archive_moves_prior_day_terminal_entries_only()
    {
        var live = new InMemoryResidentOrderStore(Ledger(
            Entry(1, "2026-12-27", 1, "ord-1", ResidentOrderSubmitAttemptPhase.Confirmed),
            Entry(2, "2026-12-27", 2, "ord-2", ResidentOrderSubmitAttemptPhase.Rejected, (int)ResidentOrderSubmitRejectionCategory.ServerRejected),
            Entry(3, "2026-12-27", 3, "ord-3", ResidentOrderSubmitAttemptPhase.Reserved),
            Entry(4, "2026-12-27", 4, "ord-4", ResidentOrderSubmitAttemptPhase.Pending),
            Entry(5, "2026-12-27", 5, "ord-5", ResidentOrderSubmitAttemptPhase.LockedUnknown),
            Entry(6, "2026-12-28", 6, "ord-6", ResidentOrderSubmitAttemptPhase.Confirmed),
            Entry(7, "2026-12-29", 7, "ord-7", ResidentOrderSubmitAttemptPhase.Rejected, (int)ResidentOrderSubmitRejectionCategory.UnknownOrder)));
        var shards = new Dictionary<string, InMemoryResidentOrderStore>();
        var outcome = ResidentOrderSubmitAttemptArchiveCoordinator.Archive(live, month =>
            shards.TryGetValue(month, out var shard) ? shard : shards[month] = new InMemoryResidentOrderStore(), "2026-12-28");
        Assert.Equal(ResidentOrderSubmitAttemptArchiveCoordinator.ArchiveOutcome.Archived, outcome);
        Assert.Equal(new long[] { 3, 4, 5, 6, 7 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 1, 2 }, shards["2026-12"].Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void archive_no_archivable_entries_writes_nothing()
    {
        var live = new InMemoryResidentOrderStore(Ledger(Entry(1, "2026-12-28", 1, "ord-1", ResidentOrderSubmitAttemptPhase.Confirmed)));
        var outcome = ResidentOrderSubmitAttemptArchiveCoordinator.Archive(live, _ => new InMemoryResidentOrderStore(), "2026-12-28");
        Assert.Equal(ResidentOrderSubmitAttemptArchiveCoordinator.ArchiveOutcome.NoArchivableEntries, outcome);
        Assert.False(live.Wrote);
        Assert.Equal(new long[] { 1 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void archive_rejects_invalid_current_day_key_without_writing()
    {
        var live = new InMemoryResidentOrderStore(Ledger(Entry(1, "2026-12-27", 1, "ord-1", ResidentOrderSubmitAttemptPhase.Confirmed)));
        var shard = new InMemoryResidentOrderStore();
        foreach (var dayKey in new string?[] { "2026-2-3", "2026-02-30", " ", " 2026-12-28", "2026-12-28 ", "2026/12/28", null })
        {
            Assert.Equal(ResidentOrderSubmitAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
                ResidentOrderSubmitAttemptArchiveCoordinator.Archive(live, _ => shard, dayKey));
            Assert.False(live.Wrote);
            Assert.False(shard.Wrote);
        }
    }

    [Fact]
    public void archive_rejects_invalid_live_ledger_without_writing()
    {
        var live = new InMemoryResidentOrderStore(Ledger(Entry(1, "2026-2-3", 1, "ord-1", ResidentOrderSubmitAttemptPhase.Confirmed)));
        var shard = new InMemoryResidentOrderStore();
        Assert.Equal(ResidentOrderSubmitAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            ResidentOrderSubmitAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.False(live.Wrote);
        Assert.False(shard.Wrote);
    }

    [Fact]
    public void archive_rejects_invalid_shard_read_without_writing()
    {
        var live = new InMemoryResidentOrderStore(Ledger(Entry(1, "2026-12-27", 1, "ord-1", ResidentOrderSubmitAttemptPhase.Confirmed)));
        var shard = new InMemoryResidentOrderStore { ReturnInvalid = true };
        Assert.Equal(ResidentOrderSubmitAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            ResidentOrderSubmitAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.False(live.Wrote);
        Assert.False(shard.Wrote);
    }

    [Fact]
    public void archive_treats_missing_shard_as_empty()
    {
        var live = new InMemoryResidentOrderStore(Ledger(Entry(1, "2026-12-27", 1, "ord-1", ResidentOrderSubmitAttemptPhase.Confirmed)));
        var shard = new InMemoryResidentOrderStore();
        Assert.Equal(ResidentOrderSubmitAttemptArchiveCoordinator.ArchiveOutcome.Archived,
            ResidentOrderSubmitAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.Equal(new long[] { 1 }, shard.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Empty(live.Ledger!.Entries);
    }

    [Fact]
    public void archive_499_plus_one_reaches_500_and_501_is_unavailable_without_writing()
    {
        var fill = Enumerable.Range(1, ResidentOrderSubmitAttemptRules.MaxArchivedAttemptsPerMonth - 1)
            .Select(i => Entry(i, Day(i - 1), i, "ord-" + i, ResidentOrderSubmitAttemptPhase.Confirmed)).ToArray();
        var shard = new InMemoryResidentOrderStore(Ledger(fill));
        var live = new InMemoryResidentOrderStore(Ledger(Entry(500, Day(499), 500, "ord-500", ResidentOrderSubmitAttemptPhase.Confirmed)));
        Assert.Equal(ResidentOrderSubmitAttemptArchiveCoordinator.ArchiveOutcome.Archived,
            ResidentOrderSubmitAttemptArchiveCoordinator.Archive(live, _ => shard, Day(500)));
        Assert.Equal(ResidentOrderSubmitAttemptRules.MaxArchivedAttemptsPerMonth, shard.Ledger!.Entries.Length);

        var live2 = new InMemoryResidentOrderStore(Ledger(Entry(501, Day(500), 501, "ord-501", ResidentOrderSubmitAttemptPhase.Confirmed)));
        var outcome = ResidentOrderSubmitAttemptArchiveCoordinator.Archive(live2, _ => shard, Day(501));
        Assert.Equal(ResidentOrderSubmitAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, outcome);
        Assert.False(live2.Wrote);
        Assert.Equal(ResidentOrderSubmitAttemptRules.MaxArchivedAttemptsPerMonth, shard.Ledger!.Entries.Length);
    }

    [Fact]
    public void archive_months_are_independent_and_one_full_month_blocks_whole_run()
    {
        var december = new InMemoryResidentOrderStore(Ledger(Enumerable.Range(1, ResidentOrderSubmitAttemptRules.MaxArchivedAttemptsPerMonth)
            .Select(i => Entry(i, Day(i - 1), i, "ord-" + i, ResidentOrderSubmitAttemptPhase.Confirmed)).ToArray()));
        var november = new InMemoryResidentOrderStore();
        var live = new InMemoryResidentOrderStore(Ledger(
            Entry(501, "2026-11-30", 501, "ord-501", ResidentOrderSubmitAttemptPhase.Confirmed),
            Entry(502, "2026-12-27", 502, "ord-502", ResidentOrderSubmitAttemptPhase.Confirmed)));
        var outcome = ResidentOrderSubmitAttemptArchiveCoordinator.Archive(live,
            month => month == "2026-11" ? november : december, "2026-12-28");
        Assert.Equal(ResidentOrderSubmitAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, outcome);
        Assert.False(live.Wrote);
        Assert.False(november.Wrote);
        Assert.False(december.Wrote);
        Assert.Equal(new long[] { 501, 502 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void archive_reports_unavailable_while_shard_lease_held()
    {
        var live = new InMemoryResidentOrderStore(Ledger(Entry(1, "2026-12-27", 1, "ord-1", ResidentOrderSubmitAttemptPhase.Confirmed)));
        var shard = new InMemoryResidentOrderStore();
        using var held = shard.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        Assert.Equal(ResidentOrderSubmitAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            ResidentOrderSubmitAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.False(live.Wrote);
        Assert.False(shard.Wrote);
        held.Dispose();
        Assert.Equal(ResidentOrderSubmitAttemptArchiveCoordinator.ArchiveOutcome.Archived,
            ResidentOrderSubmitAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
    }

    [Fact]
    public void archive_reports_unavailable_while_live_lease_held()
    {
        var live = new InMemoryResidentOrderStore(Ledger(Entry(1, "2026-12-27", 1, "ord-1", ResidentOrderSubmitAttemptPhase.Confirmed)));
        using var held = live.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        Assert.Equal(ResidentOrderSubmitAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            ResidentOrderSubmitAttemptArchiveCoordinator.Archive(live, _ => new InMemoryResidentOrderStore(), "2026-12-28"));
        Assert.False(live.Wrote);
    }

    [Fact]
    public void archive_shard_write_failure_keeps_live_and_retry_succeeds()
    {
        var live = new InMemoryResidentOrderStore(Ledger(Entry(1, "2026-12-27", 1, "ord-1", ResidentOrderSubmitAttemptPhase.Confirmed)));
        var shard = new InMemoryResidentOrderStore { FailWrite = true };
        Assert.Equal(ResidentOrderSubmitAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            ResidentOrderSubmitAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.Equal(new long[] { 1 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        shard.FailWrite = false;
        Assert.Equal(ResidentOrderSubmitAttemptArchiveCoordinator.ArchiveOutcome.Archived,
            ResidentOrderSubmitAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.Equal(new long[] { 1 }, shard.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void archive_live_write_failure_after_shard_write_retries_idempotently()
    {
        var live = new InMemoryResidentOrderStore(Ledger(Entry(1, "2026-12-27", 1, "ord-1", ResidentOrderSubmitAttemptPhase.Confirmed))) { FailWrite = true };
        var shard = new InMemoryResidentOrderStore();
        Assert.Equal(ResidentOrderSubmitAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            ResidentOrderSubmitAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.Equal(new long[] { 1 }, shard.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 1 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        live.FailWrite = false;
        Assert.Equal(ResidentOrderSubmitAttemptArchiveCoordinator.ArchiveOutcome.Archived,
            ResidentOrderSubmitAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.Equal(new long[] { 1 }, shard.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Empty(live.Ledger!.Entries);
    }

    [Fact]
    public void archive_write_readback_mismatch_is_unavailable()
    {
        var live = new InMemoryResidentOrderStore(Ledger(Entry(1, "2026-12-27", 1, "ord-1", ResidentOrderSubmitAttemptPhase.Confirmed)));
        var shard = new InMemoryResidentOrderStore { MismatchAfterWrite = true };
        Assert.Equal(ResidentOrderSubmitAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            ResidentOrderSubmitAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.False(live.Wrote);
    }

    [Fact]
    public void archive_rejects_business_key_conflict_in_shard()
    {
        var live = new InMemoryResidentOrderStore(Ledger(Entry(2, "2026-12-27", 1, "ord-1", ResidentOrderSubmitAttemptPhase.Confirmed)));
        var shard = new InMemoryResidentOrderStore(Ledger(Entry(1, "2026-12-27", 1, "ord-1", ResidentOrderSubmitAttemptPhase.Confirmed)));
        Assert.Equal(ResidentOrderSubmitAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            ResidentOrderSubmitAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.False(live.Wrote);
        Assert.False(shard.Wrote);
    }

    [Fact]
    public void archive_rejects_non_terminal_entry_in_shard()
    {
        var live = new InMemoryResidentOrderStore(Ledger(Entry(2, "2026-12-27", 2, "ord-2", ResidentOrderSubmitAttemptPhase.Confirmed)));
        var shard = new InMemoryResidentOrderStore(Ledger(Entry(1, "2026-12-27", 1, "ord-1", ResidentOrderSubmitAttemptPhase.Pending)));
        Assert.Equal(ResidentOrderSubmitAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            ResidentOrderSubmitAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.False(live.Wrote);
        Assert.False(shard.Wrote);
    }

    [Fact]
    public void archive_same_content_retry_is_idempotent_after_live_write_failure()
    {
        var live = new InMemoryResidentOrderStore(Ledger(Entry(1, "2026-12-27", 1, "ord-1", ResidentOrderSubmitAttemptPhase.Confirmed))) { FailWrite = true };
        var shard = new InMemoryResidentOrderStore();
        Assert.Equal(ResidentOrderSubmitAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            ResidentOrderSubmitAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        live.FailWrite = false;
        Assert.Equal(ResidentOrderSubmitAttemptArchiveCoordinator.ArchiveOutcome.Archived,
            ResidentOrderSubmitAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.Single(shard.Ledger!.Entries);
        Assert.Equal(ResidentOrderSubmitAttemptArchiveCoordinator.ArchiveOutcome.NoArchivableEntries,
            ResidentOrderSubmitAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
    }

    private sealed class InMemoryResidentOrderStore : IResidentOrderSubmitAttemptStore
    {
        private readonly object _gate = new();
        private ResidentOrderSubmitAttemptLedger? _ledger;
        private bool _leaseHeld;
        public InMemoryResidentOrderStore(ResidentOrderSubmitAttemptLedger? ledger = null) => _ledger = ledger;
        public bool FailWrite { get; set; }
        public bool ReturnInvalid { get; set; }
        public bool MismatchAfterWrite { get; set; }
        public bool Wrote { get; private set; }
        public ResidentOrderSubmitAttemptLedger? Ledger { get { lock (_gate) return _ledger; } }
        public ResidentOrderSubmitAttemptFileRead Read()
        {
            lock (_gate)
            {
                if (ReturnInvalid) return new(ResidentOrderSubmitAttemptFileStatus.Invalid, null, "invalid");
                if (Wrote && MismatchAfterWrite && _ledger is { Entries.Length: > 0 })
                    return new(ResidentOrderSubmitAttemptFileStatus.Valid, new ResidentOrderSubmitAttemptLedger(_ledger.Entries.RemoveAt(0)), null);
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
        public void Write(ResidentOrderSubmitAttemptLedger ledger)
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
