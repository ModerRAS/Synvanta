using System.Collections.Immutable;
using MyGardenWorld.Game.FlowerRack;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.FlowerRack;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class FlowerRackGoldCollectAttemptLocalEntryTests
{
    private static FlowerRackGoldCollectAttemptEntry Entry(long id, string dayKey, string key, FlowerRackGoldCollectAttemptPhase phase = FlowerRackGoldCollectAttemptPhase.Confirmed, int rejection = -1) =>
        new(id, dayKey, key, 1, 1000 + id, phase, rejection);

    private static FlowerRackGoldCollectAttemptLedger Ledger(params FlowerRackGoldCollectAttemptEntry[] entries) =>
        new(ImmutableArray.Create(entries));

    private sealed class MapResolver : IFlowerRackGoldCollectAttemptArchiveResolver
    {
        private readonly Dictionary<string, FakeStore> _shards = new(StringComparer.Ordinal);
        public void Seed(string month, FlowerRackGoldCollectAttemptLedger ledger) => _shards[month] = new FakeStore(ledger);
        public FakeStore Shard(string month) => _shards.TryGetValue(month, out var s) ? s : _shards[month] = new FakeStore();
        public IFlowerRackGoldCollectAttemptStore ForMonth(string monthKey) => Shard(monthKey);
        public IReadOnlyList<string> KnownMonthKeys() => _shards.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray();
    }

    [Fact]
    public void archive_delegates_and_reserve_next_uses_max_id_across_shards()
    {
        var live = new FakeStore(Ledger(Entry(5, "2026-12-27", "old", FlowerRackGoldCollectAttemptPhase.Confirmed)));
        var resolver = new MapResolver();
        resolver.Seed("2026-11", Ledger(Entry(600, "2026-11-15", "arch", FlowerRackGoldCollectAttemptPhase.Confirmed)));
        var entry = new FlowerRackGoldCollectAttemptLocalEntry(live, resolver);

        Assert.Equal(FlowerRackGoldCollectAttemptLocalEntry.EntryOutcome.Reserved,
            entry.ReserveNext("2026-12-28", "fresh", 2, 2000, out var attemptId));
        Assert.Equal(601L, attemptId);
        Assert.Equal(new long[] { 5, 601 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void reserve_next_rejects_business_key_already_in_archive_shard()
    {
        var live = new FakeStore();
        var resolver = new MapResolver();
        resolver.Seed("2026-12", Ledger(Entry(1, "2026-12-27", "archived-key", FlowerRackGoldCollectAttemptPhase.Confirmed)));
        var entry = new FlowerRackGoldCollectAttemptLocalEntry(live, resolver);

        Assert.Equal(FlowerRackGoldCollectAttemptLocalEntry.EntryOutcome.CollectDayAlreadyAttempted,
            entry.ReserveNext("2026-12-27", "archived-key", 1, 1000, out var attemptId));
        Assert.Equal(0L, attemptId);
        Assert.False(live.Wrote);
    }

    [Fact]
    public void reserve_next_rejects_business_key_in_live_and_does_not_auto_archive()
    {
        var live = new FakeStore(Ledger(Entry(1, "2026-12-27", "live-key", FlowerRackGoldCollectAttemptPhase.Confirmed)));
        var entry = new FlowerRackGoldCollectAttemptLocalEntry(live, new MapResolver());
        Assert.Equal(FlowerRackGoldCollectAttemptLocalEntry.EntryOutcome.CollectDayAlreadyAttempted,
            entry.ReserveNext("2026-12-27", "live-key", 1, 1000, out _));
        Assert.Single(live.Ledger!.Entries);
    }

    [Fact]
    public void reserve_next_unavailable_when_shard_lease_held()
    {
        var live = new FakeStore();
        var resolver = new MapResolver();
        resolver.Seed("2026-11", Ledger(Entry(1, "2026-11-15", "a", FlowerRackGoldCollectAttemptPhase.Confirmed)));
        using var held = resolver.Shard("2026-11").TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        var entry = new FlowerRackGoldCollectAttemptLocalEntry(live, resolver);
        Assert.Equal(FlowerRackGoldCollectAttemptLocalEntry.EntryOutcome.Unavailable,
            entry.ReserveNext("2026-12-28", "fresh", 1, 1000, out _));
        Assert.False(live.Wrote);
    }

    [Fact]
    public void reserve_next_unavailable_when_shard_invalid_and_does_not_skip_bad_shard()
    {
        var live = new FakeStore();
        var resolver = new MapResolver();
        resolver.Seed("2026-11", Ledger(Entry(1, "2026-11-15", "a", FlowerRackGoldCollectAttemptPhase.Confirmed)));
        resolver.Shard("2026-11").StatusOverride = FlowerRackGoldCollectAttemptFileStatus.Invalid;
        var entry = new FlowerRackGoldCollectAttemptLocalEntry(live, resolver);
        Assert.Equal(FlowerRackGoldCollectAttemptLocalEntry.EntryOutcome.Unavailable,
            entry.ReserveNext("2026-12-28", "fresh", 1, 1000, out _));
        Assert.False(live.Wrote);
    }

    [Theory]
    [InlineData("shard-non-increasing")]
    [InlineData("shard-duplicate-business-key")]
    [InlineData("shard-over-500")]
    [InlineData("shard-pending")]
    [InlineData("shard-reserved")]
    [InlineData("shard-rejected-bad-rejection")]
    [InlineData("live-non-increasing")]
    [InlineData("live-duplicate-business-key")]
    [InlineData("live-over-500")]
    public void reserve_next_unavailable_zero_write_on_invalid_or_non_terminal_read(string scenario)
    {
        var live = new FakeStore();
        var resolver = new MapResolver();
        FlowerRackGoldCollectAttemptLedger Over500() => Ledger(Enumerable.Range(1, 501).Select(i => Entry(i, "2026-11-15", "k-" + i)).ToArray());
        switch (scenario)
        {
            case "shard-non-increasing":
                resolver.Seed("2026-11", Ledger(Entry(2, "2026-11-15", "a"), Entry(1, "2026-11-15", "b")));
                break;
            case "shard-duplicate-business-key":
                resolver.Seed("2026-11", Ledger(Entry(1, "2026-11-15", "a"), Entry(2, "2026-11-15", "a")));
                break;
            case "shard-over-500":
                resolver.Seed("2026-11", Over500());
                break;
            case "shard-pending":
                resolver.Seed("2026-11", Ledger(Entry(1, "2026-11-15", "a", FlowerRackGoldCollectAttemptPhase.Pending)));
                break;
            case "shard-reserved":
                resolver.Seed("2026-11", Ledger(Entry(1, "2026-11-15", "a", FlowerRackGoldCollectAttemptPhase.Reserved)));
                break;
            case "shard-rejected-bad-rejection":
                resolver.Seed("2026-11", Ledger(Entry(1, "2026-11-15", "a", FlowerRackGoldCollectAttemptPhase.Rejected, 99)));
                break;
            case "live-non-increasing":
                live = new FakeStore(Ledger(Entry(2, "2026-12-27", "a"), Entry(1, "2026-12-27", "b")));
                break;
            case "live-duplicate-business-key":
                live = new FakeStore(Ledger(Entry(1, "2026-12-27", "a"), Entry(2, "2026-12-27", "a")));
                break;
            case "live-over-500":
                live = new FakeStore(Over500());
                break;
        }
        var entry = new FlowerRackGoldCollectAttemptLocalEntry(live, resolver);
        Assert.Equal(FlowerRackGoldCollectAttemptLocalEntry.EntryOutcome.Unavailable,
            entry.ReserveNext("2026-12-28", "fresh", 1, 1000, out var attemptId));
        Assert.Equal(0L, attemptId);
        Assert.False(live.Wrote);
        foreach (var month in resolver.KnownMonthKeys()) Assert.False(resolver.Shard(month).Wrote);
    }

    [Fact]
    public void reserve_next_reads_each_shard_exactly_once()
    {
        var live = new FakeStore();
        var resolver = new MapResolver();
        resolver.Seed("2026-11", Ledger(Entry(10, "2026-11-15", "a")));
        resolver.Seed("2026-12", Ledger(Entry(20, "2026-12-27", "b")));
        var entry = new FlowerRackGoldCollectAttemptLocalEntry(live, resolver);
        Assert.Equal(FlowerRackGoldCollectAttemptLocalEntry.EntryOutcome.Reserved,
            entry.ReserveNext("2026-12-28", "fresh", 1, 1000, out var attemptId));
        Assert.Equal(21L, attemptId);
        Assert.Equal(1, resolver.Shard("2026-11").ReadCount);
        Assert.Equal(1, resolver.Shard("2026-12").ReadCount);
    }

    [Fact]
    public void reserve_next_overflow_at_long_max_value_is_unavailable()
    {
        var live = new FakeStore();
        var resolver = new MapResolver();
        resolver.Seed("2026-11", Ledger(Entry(long.MaxValue, "2026-11-15", "a", FlowerRackGoldCollectAttemptPhase.Confirmed)));
        var entry = new FlowerRackGoldCollectAttemptLocalEntry(live, resolver);
        Assert.Equal(FlowerRackGoldCollectAttemptLocalEntry.EntryOutcome.Unavailable,
            entry.ReserveNext("2026-12-28", "fresh", 1, 1000, out _));
        Assert.False(live.Wrote);
    }

    [Fact]
    public void reserve_next_concurrent_live_lease_busy_is_unavailable()
    {
        var live = new FakeStore();
        using var held = live.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        var entry = new FlowerRackGoldCollectAttemptLocalEntry(live, new MapResolver());
        Assert.Equal(FlowerRackGoldCollectAttemptLocalEntry.EntryOutcome.Unavailable,
            entry.ReserveNext("2026-12-28", "fresh", 1, 1000, out _));
    }

    [Fact]
    public void archive_returns_outcomes_and_reserve_next_ids_are_unique_after_archive()
    {
        var live = new FakeStore(Ledger(
            Entry(1, "2026-12-27", "a", FlowerRackGoldCollectAttemptPhase.Confirmed),
            Entry(2, "2026-12-28", "b", FlowerRackGoldCollectAttemptPhase.Confirmed)));
        var resolver = new MapResolver();
        var entry = new FlowerRackGoldCollectAttemptLocalEntry(live, resolver);

        Assert.Equal(FlowerRackGoldCollectAttemptLocalEntry.EntryOutcome.Archived, entry.Archive("2026-12-28"));
        Assert.Equal(new long[] { 2 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 1 }, resolver.Shard("2026-12").Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(FlowerRackGoldCollectAttemptLocalEntry.EntryOutcome.Reserved,
            entry.ReserveNext("2026-12-28", "c", 1, 1000, out var id1));
        Assert.Equal(3L, id1);
        Assert.Equal(FlowerRackGoldCollectAttemptLocalEntry.EntryOutcome.Reserved,
            entry.ReserveNext("2026-12-28", "d", 1, 1000, out var id2));
        Assert.Equal(4L, id2);
        Assert.Equal(FlowerRackGoldCollectAttemptLocalEntry.EntryOutcome.NoArchivableEntries, entry.Archive("2026-12-28"));
        Assert.Equal(FlowerRackGoldCollectAttemptLocalEntry.EntryOutcome.Unavailable, entry.Archive("2026-2-3"));
    }

    private sealed class FakeStore : IFlowerRackGoldCollectAttemptStore
    {
        public FakeStore(FlowerRackGoldCollectAttemptLedger? ledger = null) => Ledger = ledger;
        public FlowerRackGoldCollectAttemptLedger? Ledger { get; private set; }
        public bool Wrote { get; private set; }
        public int ReadCount { get; private set; }
        public FlowerRackGoldCollectAttemptFileStatus? StatusOverride { get; set; }
        private bool _held;
        public FlowerRackGoldCollectAttemptFileRead Read()
        {
            ReadCount++;
            return StatusOverride is not null
            ? new(StatusOverride.Value, null, "fake-invalid")
            : Ledger is null ? new(FlowerRackGoldCollectAttemptFileStatus.Missing, null, null)
            : new(FlowerRackGoldCollectAttemptFileStatus.Valid, Ledger, null);
        }
        public void Write(FlowerRackGoldCollectAttemptLedger ledger) { Ledger = ledger; Wrote = true; }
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
