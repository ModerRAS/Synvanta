using System.Collections.Immutable;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Game.VideoRewards;
using MyGardenWorld.Rules.VideoRewards;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class VideoRewardAttemptLocalEntryTests
{
    private static VideoRewardAttemptEntry Entry(long id, string day, int shareId = 11, VideoRewardAttemptPhase phase = VideoRewardAttemptPhase.Confirmed, int rejection = VideoRewardAttemptRules.NoRejection)
        => new(id, day, shareId, 1000, phase, rejection);

    private static VideoRewardAttemptLedger Ledger(params VideoRewardAttemptEntry[] entries) => new(entries.ToImmutableArray());

    private sealed class FakeStore : IVideoRewardAttemptStore
    {
        public VideoRewardAttemptLedger? Current;
        public bool ThrowOnRead;
        public bool ThrowOnWrite;
        public bool ReturnInvalid;
        public int WriteCount;
        private bool _leaseHeld;

        public VideoRewardAttemptFileRead Read()
        {
            if (ThrowOnRead) throw new IOException("read failed");
            if (ReturnInvalid) return new(VideoRewardAttemptFileStatus.Invalid, null, "fake");
            return Current is null ? new(VideoRewardAttemptFileStatus.Missing, null, null)
                : new(VideoRewardAttemptFileStatus.Valid, Current, null);
        }

        public void Write(VideoRewardAttemptLedger ledger)
        {
            WriteCount++;
            if (ThrowOnWrite) throw new IOException("write failed");
            Current = ledger;
        }

        public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage)
        {
            errorMessage = null;
            if (_leaseHeld) { errorMessage = "held"; return null; }
            _leaseHeld = true;
            return new Lease(() => _leaseHeld = false);
        }

        private sealed class Lease : ILedgerLease
        {
            private Action? _release;
            public Lease(Action release) => _release = release;
            public void Dispose() => Interlocked.Exchange(ref _release, null)?.Invoke();
        }
    }

    private sealed class FakeResolver : IVideoRewardAttemptArchiveResolver
    {
        public readonly Dictionary<string, FakeStore> Stores = new(StringComparer.Ordinal);
        public bool ThrowOnKnownMonthKeys;
        public bool ThrowOnForMonth;
        public bool ReturnNullForMonth;
        public IVideoRewardAttemptStore ForMonth(string monthKey)
        {
            if (ThrowOnForMonth) throw new IOException("for-month failed");
            if (ReturnNullForMonth) return null!;
            if (!VideoRewardAttemptRules.IsValidMonthKey(monthKey)) throw new ArgumentException("month", nameof(monthKey));
            return Stores.TryGetValue(monthKey, out var store) ? store : Stores[monthKey] = new FakeStore();
        }
        public IReadOnlyList<string> KnownMonthKeys()
        {
            if (ThrowOnKnownMonthKeys) throw new IOException("scan failed");
            return Stores.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray();
        }
        public string PathForMonth(string monthKey) => "fake-" + monthKey + ".json";
    }

    private static VideoRewardAttemptLocalEntry EntryPoint(IVideoRewardAttemptStore live, IVideoRewardAttemptArchiveResolver resolver) =>
        new(live, resolver);

    [Fact]
    public void reserve_next_empty_reserves_id_1()
    {
        var live = new FakeStore();
        var entry = EntryPoint(live, new FakeResolver());
        Assert.Equal(VideoRewardAttemptLocalEntry.ReserveOutcome.Reserved, entry.ReserveNext("2026-12-28", 11, 1000, out var attemptId));
        Assert.Equal(1, attemptId);
        Assert.Single(live.Current!.Entries);
    }

    [Fact]
    public void reserve_next_uses_cross_month_high_water()
    {
        var live = new FakeStore();
        var resolver = new FakeResolver();
        resolver.Stores["2026-11"] = new FakeStore { Current = Ledger(Entry(500, "2026-11-30")) };
        var entry = EntryPoint(live, resolver);
        Assert.Equal(VideoRewardAttemptLocalEntry.ReserveOutcome.Reserved, entry.ReserveNext("2026-12-28", 11, 1000, out var attemptId));
        Assert.Equal(501, attemptId);
    }

    [Fact]
    public void reserve_next_high_water_beyond_500_in_live_and_shards()
    {
        var live = new FakeStore { Current = Ledger(Entry(300, "2026-12-28", 11, VideoRewardAttemptPhase.Reserved)) };
        var resolver = new FakeResolver();
        resolver.Stores["2026-10"] = new FakeStore { Current = Ledger(Entry(700, "2026-10-01")) };
        var entry = EntryPoint(live, resolver);
        Assert.Equal(VideoRewardAttemptLocalEntry.ReserveOutcome.Reserved, entry.ReserveNext("2026-12-28", 11, 1000, out var attemptId));
        Assert.Equal(701, attemptId);
    }

    [Fact]
    public void reserve_next_archive_confirmed_counts_toward_daily_limit()
    {
        var live = new FakeStore();
        var resolver = new FakeResolver();
        resolver.Stores["2026-11"] = new FakeStore { Current = Ledger(Entry(1, "2026-11-01", 14)) };
        var entry = EntryPoint(live, resolver);
        Assert.Equal(VideoRewardAttemptLocalEntry.ReserveOutcome.Unavailable, entry.ReserveNext("2026-11-01", 14, 1000, out var attemptId));
        Assert.Equal(0, attemptId);
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void reserve_next_live_non_rejected_plus_shard_confirmed_reaches_limit()
    {
        var live = new FakeStore { Current = Ledger(Entry(1, "2026-11-01", 10, VideoRewardAttemptPhase.Reserved)) };
        var resolver = new FakeResolver();
        resolver.Stores["2026-11"] = new FakeStore { Current = Ledger(Entry(2, "2026-11-01", 10)) };
        var entry = EntryPoint(live, resolver);
        Assert.Equal(VideoRewardAttemptLocalEntry.ReserveOutcome.Unavailable, entry.ReserveNext("2026-11-01", 10, 1000, out var attemptId));
        Assert.Equal(0, attemptId);
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void reserve_next_within_combined_quota_reserves()
    {
        var live = new FakeStore { Current = Ledger(Entry(1, "2026-11-01", 10, VideoRewardAttemptPhase.Reserved)) };
        var resolver = new FakeResolver();
        resolver.Stores["2026-11"] = new FakeStore { Current = Ledger(Entry(2, "2026-11-01", 10, VideoRewardAttemptPhase.Rejected, 0)) };
        var entry = EntryPoint(live, resolver);
        Assert.Equal(VideoRewardAttemptLocalEntry.ReserveOutcome.Reserved, entry.ReserveNext("2026-11-01", 10, 1000, out var attemptId));
        Assert.Equal(3, attemptId);
    }

    [Fact]
    public void reserve_next_unknown_share_id_is_unavailable_without_write()
    {
        var live = new FakeStore();
        var entry = EntryPoint(live, new FakeResolver());
        Assert.Equal(VideoRewardAttemptLocalEntry.ReserveOutcome.Unavailable, entry.ReserveNext("2026-12-28", 999, 1000, out var attemptId));
        Assert.Equal(0, attemptId);
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void reserve_next_shard_with_non_terminal_entry_is_unavailable()
    {
        var live = new FakeStore();
        var resolver = new FakeResolver();
        resolver.Stores["2026-11"] = new FakeStore { Current = Ledger(Entry(1, "2026-11-01", 11, VideoRewardAttemptPhase.Reserved)) };
        var entry = EntryPoint(live, resolver);
        Assert.Equal(VideoRewardAttemptLocalEntry.ReserveOutcome.Unavailable, entry.ReserveNext("2026-12-28", 11, 1000, out var attemptId));
        Assert.Equal(0, attemptId);
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void reserve_next_invalid_or_lease_held_shard_is_unavailable()
    {
        var live = new FakeStore();
        var resolver = new FakeResolver();
        var bad = new FakeStore { ReturnInvalid = true };
        resolver.Stores["2026-11"] = bad;
        var entry = EntryPoint(live, resolver);
        Assert.Equal(VideoRewardAttemptLocalEntry.ReserveOutcome.Unavailable, entry.ReserveNext("2026-12-28", 11, 1000, out var attemptId));
        Assert.Equal(0, attemptId);
        bad.ReturnInvalid = false;
        bad.Current = Ledger(Entry(1, "2026-11-01"));
        using var held = bad.TryAcquireExclusiveLease(out _);
        Assert.Equal(VideoRewardAttemptLocalEntry.ReserveOutcome.Unavailable, entry.ReserveNext("2026-12-28", 11, 1000, out _));
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void reserve_next_live_lease_held_is_unavailable()
    {
        var live = new FakeStore();
        using var held = live.TryAcquireExclusiveLease(out _);
        var entry = EntryPoint(live, new FakeResolver());
        Assert.Equal(VideoRewardAttemptLocalEntry.ReserveOutcome.Unavailable, entry.ReserveNext("2026-12-28", 11, 1000, out var attemptId));
        Assert.Equal(0, attemptId);
    }

    [Fact]
    public void reserve_next_scan_and_for_month_failures_are_unavailable()
    {
        var live = new FakeStore();
        Assert.Equal(VideoRewardAttemptLocalEntry.ReserveOutcome.Unavailable,
            EntryPoint(live, new FakeResolver { ThrowOnKnownMonthKeys = true }).ReserveNext("2026-12-28", 11, 1000, out var a));
        Assert.Equal(0, a);
        var resolver = new FakeResolver { ThrowOnForMonth = true };
        resolver.Stores["2026-11"] = new FakeStore();
        Assert.Equal(VideoRewardAttemptLocalEntry.ReserveOutcome.Unavailable,
            EntryPoint(live, resolver).ReserveNext("2026-12-28", 11, 1000, out a));
        Assert.Equal(0, a);
        var nullResolver = new FakeResolver { ReturnNullForMonth = true };
        nullResolver.Stores["2026-11"] = new FakeStore();
        Assert.Equal(VideoRewardAttemptLocalEntry.ReserveOutcome.Unavailable,
            EntryPoint(live, nullResolver).ReserveNext("2026-12-28", 11, 1000, out a));
        Assert.Equal(0, a);
    }

    [Fact]
    public void reserve_next_shard_read_throwing_releases_leases()
    {
        var live = new FakeStore();
        var resolver = new FakeResolver();
        var shard = new FakeStore { ThrowOnRead = true };
        resolver.Stores["2026-11"] = shard;
        var entry = EntryPoint(live, resolver);
        Assert.Equal(VideoRewardAttemptLocalEntry.ReserveOutcome.Unavailable, entry.ReserveNext("2026-12-28", 11, 1000, out _));
        Assert.NotNull(live.TryAcquireExclusiveLease(out _));
        Assert.NotNull(shard.TryAcquireExclusiveLease(out _));
    }

    [Fact]
    public void reserve_next_write_failure_is_unavailable_and_shards_untouched()
    {
        var live = new FakeStore { ThrowOnWrite = true };
        var resolver = new FakeResolver();
        var shard = new FakeStore { Current = Ledger(Entry(1, "2026-11-01")) };
        resolver.Stores["2026-11"] = shard;
        var entry = EntryPoint(live, resolver);
        Assert.Equal(VideoRewardAttemptLocalEntry.ReserveOutcome.Unavailable, entry.ReserveNext("2026-12-28", 11, 1000, out var attemptId));
        Assert.Equal(0, attemptId);
        Assert.Equal(0, shard.WriteCount);
    }

    [Fact]
    public void reserve_next_max_value_high_water_is_unavailable()
    {
        var live = new FakeStore();
        var resolver = new FakeResolver();
        resolver.Stores["2026-11"] = new FakeStore { Current = Ledger(Entry(long.MaxValue, "2026-11-01")) };
        var entry = EntryPoint(live, resolver);
        Assert.Equal(VideoRewardAttemptLocalEntry.ReserveOutcome.Unavailable, entry.ReserveNext("2026-12-28", 11, 1000, out var attemptId));
        Assert.Equal(0, attemptId);
    }

    [Fact]
    public void archive_delegates_to_coordinator()
    {
        var live = new FakeStore { Current = Ledger(Entry(1, "2026-11-30")) };
        var resolver = new FakeResolver();
        var entry = EntryPoint(live, resolver);
        Assert.Equal(VideoRewardAttemptArchiveCoordinator.ArchiveOutcome.Archived, entry.Archive("2026-12-28"));
        Assert.Empty(live.Current!.Entries);
        Assert.Equal(new long[] { 1 }, resolver.Stores["2026-11"].Current!.Entries.Select(e => e.AttemptId).ToArray());
    }
}
