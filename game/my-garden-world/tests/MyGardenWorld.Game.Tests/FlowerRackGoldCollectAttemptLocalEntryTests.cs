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
        public FlowerRackGoldCollectAttemptFileStatus? StatusOverride { get; set; }
        private bool _held;
        public FlowerRackGoldCollectAttemptFileRead Read() => StatusOverride is not null
            ? new(StatusOverride.Value, null, "fake-invalid")
            : Ledger is null ? new(FlowerRackGoldCollectAttemptFileStatus.Missing, null, null)
            : new(FlowerRackGoldCollectAttemptFileStatus.Valid, Ledger, null);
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
