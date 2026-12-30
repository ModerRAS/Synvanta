using System.Collections.Immutable;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Game.VideoRewards;
using MyGardenWorld.Rules.VideoRewards;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class VideoRewardAttemptArchiveCoordinatorTests
{
    private static VideoRewardAttemptEntry Entry(long id, string day, int shareId = 11, VideoRewardAttemptPhase phase = VideoRewardAttemptPhase.Confirmed, int rejection = VideoRewardAttemptRules.NoRejection)
        => new(id, day, shareId, 1000, phase, rejection);

    private static VideoRewardAttemptLedger Ledger(params VideoRewardAttemptEntry[] entries) => new(entries.ToImmutableArray());

    private sealed class FakeStore : IVideoRewardAttemptStore
    {
        public VideoRewardAttemptLedger? Current;
        public bool FailWrites;
        public bool ReturnInvalid;
        public bool ThrowOnRead;
        public bool ThrowOnWrite;
        public bool ProbeLeaseOnWrite;
        public bool? LeaseBusyDuringWrite;
        public int WriteCount;
        public int ReadCount;
        private bool _leaseHeld;

        public VideoRewardAttemptFileRead Read()
        {
            ReadCount++;
            if (ThrowOnRead) throw new IOException("read failed");
            if (ReturnInvalid) return new(VideoRewardAttemptFileStatus.Invalid, null, "fake");
            return Current is null ? new(VideoRewardAttemptFileStatus.Missing, null, null)
                : new(VideoRewardAttemptFileStatus.Valid, Current, null);
        }

        public void Write(VideoRewardAttemptLedger ledger)
        {
            WriteCount++;
            if (ProbeLeaseOnWrite)
            {
                var probe = TryAcquireExclusiveLease(out _);
                LeaseBusyDuringWrite = probe is null;
                probe?.Dispose();
            }
            if (ThrowOnWrite) throw new IOException("write failed");
            if (FailWrites) throw new IOException("write failed");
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
        public bool ThrowOnForMonth;
        public bool ReturnNullForMonth;
        public IVideoRewardAttemptStore ForMonth(string monthKey)
        {
            if (ThrowOnForMonth) throw new IOException("for-month failed");
            if (ReturnNullForMonth) return null!;
            if (!VideoRewardAttemptRules.IsValidMonthKey(monthKey)) throw new ArgumentException("month", nameof(monthKey));
            return Stores.TryGetValue(monthKey, out var store) ? store : Stores[monthKey] = new FakeStore();
        }
        public IReadOnlyList<string> KnownMonthKeys() => Stores.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray();
        public string PathForMonth(string monthKey) => "fake-" + monthKey + ".json";
    }

    [Fact]
    public void archive_moves_only_prior_terminal_entries_by_month()
    {
        var live = new FakeStore { Current = Ledger(
            Entry(1, "2026-11-30"),
            Entry(2, "2026-12-01", 11, VideoRewardAttemptPhase.Rejected, 0),
            Entry(3, "2026-12-02", 11, VideoRewardAttemptPhase.Reserved),
            Entry(4, "2026-12-28"),
            Entry(5, "2026-12-29", 11, VideoRewardAttemptPhase.Rejected, 1)) };
        var resolver = new FakeResolver();
        Assert.Equal(VideoRewardAttemptArchiveCoordinator.ArchiveOutcome.Archived,
            VideoRewardAttemptArchiveCoordinator.Archive(live, resolver, "2026-12-28"));
        Assert.Equal(new long[] { 3, 4, 5 }, live.Current!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 1 }, resolver.Stores["2026-11"].Current!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 2 }, resolver.Stores["2026-12"].Current!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void archive_no_archivable_entries_writes_nothing()
    {
        var live = new FakeStore { Current = Ledger(Entry(1, "2026-12-28", 11, VideoRewardAttemptPhase.Reserved)) };
        var resolver = new FakeResolver();
        Assert.Equal(VideoRewardAttemptArchiveCoordinator.ArchiveOutcome.NoArchivableEntries,
            VideoRewardAttemptArchiveCoordinator.Archive(live, resolver, "2026-12-28"));
        Assert.Equal(0, live.WriteCount);
        Assert.Empty(resolver.Stores);
    }

    [Theory]
    [InlineData("2026-2-28")]
    [InlineData("2026-02-30")]
    [InlineData("")]
    [InlineData("2026-12-28 ")]
    public void archive_rejects_non_canonical_current_day_key_without_writes(string currentDayKey)
    {
        var live = new FakeStore { Current = Ledger(Entry(1, "2026-11-30")) };
        Assert.Equal(VideoRewardAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            VideoRewardAttemptArchiveCoordinator.Archive(live, new FakeResolver(), currentDayKey));
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void archive_invalid_live_ledger_is_unavailable_without_writes()
    {
        var live = new FakeStore { Current = Ledger(Entry(1, "2026-2-3")) };
        var resolver = new FakeResolver();
        Assert.Equal(VideoRewardAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            VideoRewardAttemptArchiveCoordinator.Archive(live, resolver, "2026-12-28"));
        Assert.Equal(0, live.WriteCount);
        Assert.Empty(resolver.Stores);
    }

    [Fact]
    public void archive_live_lease_held_is_unavailable()
    {
        var live = new FakeStore { Current = Ledger(Entry(1, "2026-11-30")) };
        using var held = live.TryAcquireExclusiveLease(out _);
        Assert.Equal(VideoRewardAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            VideoRewardAttemptArchiveCoordinator.Archive(live, new FakeResolver(), "2026-12-28"));
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void archive_shard_lease_held_is_unavailable_without_writes()
    {
        var live = new FakeStore { Current = Ledger(Entry(1, "2026-11-30"), Entry(2, "2026-12-01", 11, VideoRewardAttemptPhase.Rejected, 0)) };
        var resolver = new FakeResolver();
        var shard = new FakeStore();
        resolver.Stores["2026-11"] = shard;
        using var held = shard.TryAcquireExclusiveLease(out _);
        Assert.Equal(VideoRewardAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            VideoRewardAttemptArchiveCoordinator.Archive(live, resolver, "2026-12-28"));
        Assert.Equal(0, live.WriteCount);
        Assert.Equal(0, shard.WriteCount);
    }

    [Fact]
    public void archive_invalid_shard_is_unavailable_without_writes()
    {
        var live = new FakeStore { Current = Ledger(Entry(1, "2026-11-30")) };
        var resolver = new FakeResolver();
        resolver.Stores["2026-11"] = new FakeStore { ReturnInvalid = true };
        Assert.Equal(VideoRewardAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            VideoRewardAttemptArchiveCoordinator.Archive(live, resolver, "2026-12-28"));
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void archive_merge_over_daily_limit_is_unavailable_without_writes()
    {
        var live = new FakeStore { Current = Ledger(Entry(2, "2026-11-01", 14)) };
        var resolver = new FakeResolver();
        resolver.Stores["2026-11"] = new FakeStore { Current = Ledger(Entry(1, "2026-11-01", 14)) };
        Assert.Equal(VideoRewardAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            VideoRewardAttemptArchiveCoordinator.Archive(live, resolver, "2026-12-28"));
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void archive_second_shard_write_failure_leaves_live_unchanged()
    {
        var live = new FakeStore { Current = Ledger(Entry(1, "2026-11-30"), Entry(2, "2026-12-01", 11, VideoRewardAttemptPhase.Rejected, 0)) };
        var resolver = new FakeResolver();
        var failing = new FakeStore { ThrowOnWrite = true };
        resolver.Stores["2026-12"] = failing;
        Assert.Equal(VideoRewardAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            VideoRewardAttemptArchiveCoordinator.Archive(live, resolver, "2026-12-28"));
        Assert.Equal(0, live.WriteCount);
        Assert.NotNull(live.TryAcquireExclusiveLease(out _));
    }

    [Fact]
    public void archive_live_write_failure_is_unavailable_and_retry_succeeds_idempotently()
    {
        var live = new FakeStore { Current = Ledger(Entry(1, "2026-11-30")), FailWrites = true };
        var resolver = new FakeResolver();
        Assert.Equal(VideoRewardAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            VideoRewardAttemptArchiveCoordinator.Archive(live, resolver, "2026-12-28"));
        Assert.Equal(new long[] { 1 }, live.Current!.Entries.Select(e => e.AttemptId).ToArray());
        live.FailWrites = false;
        Assert.Equal(VideoRewardAttemptArchiveCoordinator.ArchiveOutcome.Archived,
            VideoRewardAttemptArchiveCoordinator.Archive(live, resolver, "2026-12-28"));
        Assert.Empty(live.Current!.Entries);
        Assert.Equal(new long[] { 1 }, resolver.Stores["2026-11"].Current!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void archive_shard_read_throwing_is_unavailable_and_leases_released()
    {
        var live = new FakeStore { Current = Ledger(Entry(1, "2026-11-30")) };
        var resolver = new FakeResolver();
        var shard = new FakeStore { ThrowOnRead = true };
        resolver.Stores["2026-11"] = shard;
        Assert.Equal(VideoRewardAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            VideoRewardAttemptArchiveCoordinator.Archive(live, resolver, "2026-12-28"));
        Assert.Equal(0, live.WriteCount);
        Assert.NotNull(live.TryAcquireExclusiveLease(out _));
        Assert.NotNull(shard.TryAcquireExclusiveLease(out _));
    }

    [Fact]
    public void archive_for_month_throwing_or_null_is_unavailable_without_writes()
    {
        var live = new FakeStore { Current = Ledger(Entry(1, "2026-11-30")) };
        Assert.Equal(VideoRewardAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            VideoRewardAttemptArchiveCoordinator.Archive(live, new FakeResolver { ThrowOnForMonth = true }, "2026-12-28"));
        Assert.Equal(0, live.WriteCount);
        Assert.Equal(VideoRewardAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            VideoRewardAttemptArchiveCoordinator.Archive(live, new FakeResolver { ReturnNullForMonth = true }, "2026-12-28"));
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void archive_shard_lease_still_busy_during_write()
    {
        var live = new FakeStore { Current = Ledger(Entry(1, "2026-11-30")) };
        var resolver = new FakeResolver();
        var shard = new FakeStore { ProbeLeaseOnWrite = true };
        resolver.Stores["2026-11"] = shard;
        Assert.Equal(VideoRewardAttemptArchiveCoordinator.ArchiveOutcome.Archived,
            VideoRewardAttemptArchiveCoordinator.Archive(live, resolver, "2026-12-28"));
        Assert.True(shard.LeaseBusyDuringWrite);
    }
}
