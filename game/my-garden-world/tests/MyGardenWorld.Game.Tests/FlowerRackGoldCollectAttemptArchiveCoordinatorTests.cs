using System.Collections.Immutable;
using MyGardenWorld.Game.FlowerRack;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.FlowerRack;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class FlowerRackGoldCollectAttemptArchiveCoordinatorTests
{
    private static FlowerRackGoldCollectAttemptEntry Entry(long id, string dayKey, string key, FlowerRackGoldCollectAttemptPhase phase, int rejection = -1) =>
        new(id, dayKey, key, 1, 1000 + id, phase, rejection);

    private static FlowerRackGoldCollectAttemptLedger Ledger(params FlowerRackGoldCollectAttemptEntry[] entries) =>
        new(ImmutableArray.Create(entries));

    private static FakeStore ShardFor(Dictionary<string, FakeStore> shards, string month)
    {
        if (!shards.TryGetValue(month, out var shard)) shards[month] = shard = new FakeStore();
        return shard;
    }

    [Fact]
    public void archive_moves_prior_day_confirmed_and_rejected_only()
    {
        var live = new FakeStore(Ledger(
            Entry(1, "2026-12-27", "a", FlowerRackGoldCollectAttemptPhase.Confirmed),
            Entry(2, "2026-12-27", "b", FlowerRackGoldCollectAttemptPhase.Rejected, 1),
            Entry(3, "2026-12-27", "c", FlowerRackGoldCollectAttemptPhase.Reserved),
            Entry(4, "2026-12-27", "d", FlowerRackGoldCollectAttemptPhase.Pending),
            Entry(5, "2026-12-27", "e", FlowerRackGoldCollectAttemptPhase.LockedUnknown),
            Entry(6, "2026-12-28", "f", FlowerRackGoldCollectAttemptPhase.Confirmed)));
        var shards = new Dictionary<string, FakeStore>();

        var outcome = FlowerRackGoldCollectAttemptArchiveCoordinator.Archive(live, month => ShardFor(shards, month), "2026-12-28");

        Assert.Equal(FlowerRackGoldCollectAttemptArchiveCoordinator.ArchiveOutcome.Archived, outcome);
        Assert.Equal(new long[] { 3, 4, 5, 6 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 1, 2 }, shards["2026-12"].Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void archive_multi_month_shards_independently()
    {
        var live = new FakeStore(Ledger(
            Entry(1, "2026-11-30", "a", FlowerRackGoldCollectAttemptPhase.Confirmed),
            Entry(2, "2026-12-27", "b", FlowerRackGoldCollectAttemptPhase.Confirmed),
            Entry(3, "2026-12-28", "c", FlowerRackGoldCollectAttemptPhase.Confirmed)));
        var shards = new Dictionary<string, FakeStore>();

        Assert.Equal(FlowerRackGoldCollectAttemptArchiveCoordinator.ArchiveOutcome.Archived,
            FlowerRackGoldCollectAttemptArchiveCoordinator.Archive(live, month => ShardFor(shards, month), "2026-12-28"));
        Assert.Equal(new long[] { 1 }, shards["2026-11"].Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 2 }, shards["2026-12"].Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 3 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void archive_no_archivable_entries_writes_nothing()
    {
        var live = new FakeStore(Ledger(Entry(1, "2026-12-28", "a", FlowerRackGoldCollectAttemptPhase.Confirmed)));
        var called = false;
        var outcome = FlowerRackGoldCollectAttemptArchiveCoordinator.Archive(live, _ => { called = true; return new FakeStore(); }, "2026-12-28");
        Assert.Equal(FlowerRackGoldCollectAttemptArchiveCoordinator.ArchiveOutcome.NoArchivableEntries, outcome);
        Assert.False(called);
        Assert.False(live.Wrote);
    }

    [Theory]
    [InlineData("2026-2-3")]
    [InlineData("2026-02-30")]
    [InlineData(" ")]
    [InlineData(" 2026-12-28")]
    [InlineData("2026/12/28")]
    public void archive_rejects_non_canonical_current_day_key_without_writing(string currentDayKey)
    {
        var live = new FakeStore(Ledger(Entry(1, "2026-12-27", "a", FlowerRackGoldCollectAttemptPhase.Confirmed)));
        Assert.Equal(FlowerRackGoldCollectAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            FlowerRackGoldCollectAttemptArchiveCoordinator.Archive(live, _ => new FakeStore(), currentDayKey));
        Assert.False(live.Wrote);
    }

    [Fact]
    public void archive_full_shard_500_is_unavailable_and_live_untouched()
    {
        var shard = new FakeStore(Ledger(Enumerable.Range(1, 500).Select(i => Entry(i, "2026-12-27", "k-" + i, FlowerRackGoldCollectAttemptPhase.Confirmed)).ToArray()));
        var live = new FakeStore(Ledger(Entry(501, "2026-12-27", "new", FlowerRackGoldCollectAttemptPhase.Confirmed)));
        Assert.Equal(FlowerRackGoldCollectAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            FlowerRackGoldCollectAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.False(live.Wrote); Assert.False(shard.Wrote);
        Assert.Equal(500, shard.Ledger!.Entries.Length);
    }

    [Fact]
    public void archive_into_499_shard_succeeds_at_500()
    {
        var shard = new FakeStore(Ledger(Enumerable.Range(1, 499).Select(i => Entry(i, "2026-12-27", "k-" + i, FlowerRackGoldCollectAttemptPhase.Confirmed)).ToArray()));
        var live = new FakeStore(Ledger(Entry(500, "2026-12-27", "new", FlowerRackGoldCollectAttemptPhase.Confirmed)));
        Assert.Equal(FlowerRackGoldCollectAttemptArchiveCoordinator.ArchiveOutcome.Archived,
            FlowerRackGoldCollectAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.Equal(500, shard.Ledger!.Entries.Length);
        Assert.Empty(live.Ledger!.Entries);
    }

    [Fact]
    public void archive_shard_existing_pending_is_unavailable_zero_write()
    {
        var live = new FakeStore(Ledger(Entry(2, "2026-12-27", "new", FlowerRackGoldCollectAttemptPhase.Confirmed)));
        var shard = new FakeStore(Ledger(Entry(1, "2026-12-27", "old", FlowerRackGoldCollectAttemptPhase.Pending)));
        Assert.Equal(FlowerRackGoldCollectAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            FlowerRackGoldCollectAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.False(live.Wrote); Assert.False(shard.Wrote);
        Assert.Equal(new long[] { 2 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 1 }, shard.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void archive_shard_invalid_read_is_unavailable_zero_write()
    {
        var live = new FakeStore(Ledger(Entry(1, "2026-12-27", "a", FlowerRackGoldCollectAttemptPhase.Confirmed)));
        var shard = new FakeStore { StatusOverride = FlowerRackGoldCollectAttemptFileStatus.Invalid };
        Assert.Equal(FlowerRackGoldCollectAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            FlowerRackGoldCollectAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.False(live.Wrote); Assert.False(shard.Wrote);
    }

    [Fact]
    public void archive_shard_lease_held_is_unavailable()
    {
        var live = new FakeStore(Ledger(Entry(1, "2026-12-27", "a", FlowerRackGoldCollectAttemptPhase.Confirmed)));
        var shard = new FakeStore();
        using var held = shard.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        Assert.Equal(FlowerRackGoldCollectAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            FlowerRackGoldCollectAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.False(live.Wrote);
    }

    [Fact]
    public void archive_shard_write_failure_keeps_live_and_retry_succeeds()
    {
        var live = new FakeStore(Ledger(Entry(1, "2026-12-27", "a", FlowerRackGoldCollectAttemptPhase.Confirmed)));
        var shard = new FakeStore { ThrowOnWrite = true };
        Assert.Equal(FlowerRackGoldCollectAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            FlowerRackGoldCollectAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.Equal(new long[] { 1 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        shard.ThrowOnWrite = false;
        Assert.Equal(FlowerRackGoldCollectAttemptArchiveCoordinator.ArchiveOutcome.Archived,
            FlowerRackGoldCollectAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.Single(shard.Ledger!.Entries); Assert.Empty(live.Ledger!.Entries);
    }

    [Fact]
    public void archive_live_write_failure_keeps_entry_in_both_and_retry_is_idempotent()
    {
        var live = new FakeStore(Ledger(Entry(1, "2026-12-27", "a", FlowerRackGoldCollectAttemptPhase.Confirmed))) { ThrowOnWrite = true };
        var shard = new FakeStore();
        Assert.Equal(FlowerRackGoldCollectAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            FlowerRackGoldCollectAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.Single(shard.Ledger!.Entries); Assert.Single(live.Ledger!.Entries);
        live.ThrowOnWrite = false;
        Assert.Equal(FlowerRackGoldCollectAttemptArchiveCoordinator.ArchiveOutcome.Archived,
            FlowerRackGoldCollectAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.Single(shard.Ledger!.Entries); Assert.Empty(live.Ledger!.Entries);
    }

    [Fact]
    public void archive_shard_readback_mismatch_is_unavailable_live_untouched()
    {
        var live = new FakeStore(Ledger(Entry(1, "2026-12-27", "a", FlowerRackGoldCollectAttemptPhase.Confirmed)));
        var shard = new FakeStore { MismatchOnReadAfterWrite = true };
        Assert.Equal(FlowerRackGoldCollectAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            FlowerRackGoldCollectAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.Equal(new long[] { 1 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    private sealed class FakeStore : IFlowerRackGoldCollectAttemptStore
    {
        public FakeStore(FlowerRackGoldCollectAttemptLedger? ledger = null) => Ledger = ledger;
        public FlowerRackGoldCollectAttemptLedger? Ledger { get; private set; }
        public bool ThrowOnWrite { get; set; }
        public bool Wrote { get; private set; }
        public bool MismatchOnReadAfterWrite { get; set; }
        public FlowerRackGoldCollectAttemptFileStatus? StatusOverride { get; set; }
        private bool _held;

        public FlowerRackGoldCollectAttemptFileRead Read()
        {
            if (StatusOverride is not null) return new(StatusOverride.Value, null, "fake-invalid");
            if (MismatchOnReadAfterWrite && Wrote && Ledger is { Entries.Length: > 0 })
                return new(FlowerRackGoldCollectAttemptFileStatus.Valid, new(Ledger.Entries.RemoveAt(0)), null);
            return Ledger is null
                ? new(FlowerRackGoldCollectAttemptFileStatus.Missing, null, null)
                : new(FlowerRackGoldCollectAttemptFileStatus.Valid, Ledger, null);
        }

        public void Write(FlowerRackGoldCollectAttemptLedger ledger)
        {
            if (ThrowOnWrite) throw new IOException("fake write failed");
            Ledger = ledger; Wrote = true;
        }

        public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage)
        {
            if (_held) { errorMessage = "fake lease held"; return null; }
            _held = true; errorMessage = null;
            return new FakeLease(() => _held = false);
        }

        private sealed class FakeLease(Action release) : ILedgerLease
        {
            private bool _released;
            public void Dispose() { if (_released) return; _released = true; release(); }
        }
    }
}
