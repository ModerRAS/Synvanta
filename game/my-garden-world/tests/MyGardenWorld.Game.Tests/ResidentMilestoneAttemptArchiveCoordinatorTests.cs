using System.Collections.Immutable;
using System.Globalization;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Game.ResidentOrders;
using MyGardenWorld.Rules.ResidentOrders;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class ResidentMilestoneAttemptArchiveCoordinatorTests
{
    private static ResidentMilestoneAttemptEntry Entry(long id, string day, int target = 1, ResidentMilestoneAttemptPhase phase = ResidentMilestoneAttemptPhase.Confirmed, int rejection = ResidentMilestoneAttemptRules.NoRejection)
        => new(id, day, target, 1000, phase, rejection);

    private static ResidentMilestoneAttemptLedger Ledger(params ResidentMilestoneAttemptEntry[] entries) => new(entries.ToImmutableArray());
    private static ResidentMilestoneAttemptLedger LedgerOf(ImmutableArray<ResidentMilestoneAttemptEntry> entries) => new(entries);

    private static string DayFrom(DateOnly start, int offset) => start.AddDays(offset).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private sealed class FakeStore : IResidentMilestoneAttemptStore
    {
        public ResidentMilestoneAttemptLedger? Current;
        public bool LeaseHeld;
        public int WriteCount;
        public bool FailWrites;

        public ResidentMilestoneAttemptFileRead Read() => Current is null
            ? new ResidentMilestoneAttemptFileRead(ResidentMilestoneAttemptFileStatus.Missing, null, null)
            : new ResidentMilestoneAttemptFileRead(ResidentMilestoneAttemptFileStatus.Valid, Current, null);

        public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage)
        {
            if (LeaseHeld) { errorMessage = "busy"; return null; }
            LeaseHeld = true; errorMessage = null;
            return new FakeLease(() => LeaseHeld = false);
        }

        public void Write(ResidentMilestoneAttemptLedger ledger)
        {
            if (FailWrites) throw new IOException("write");
            WriteCount++; Current = ledger;
        }
    }

    private sealed class FakeLease(Action onDispose) : ILedgerLease { public void Dispose() => onDispose(); }

    private sealed class FakeResolver : IResidentMilestoneAttemptArchiveResolver
    {
        public Dictionary<string, FakeStore> Stores { get; } = new(StringComparer.Ordinal);
        public IResidentMilestoneAttemptStore ForMonth(string monthKey)
        {
            if (!ResidentMilestoneAttemptRules.IsValidMonthKey(monthKey)) throw new ArgumentException("bad month", nameof(monthKey));
            if (!Stores.TryGetValue(monthKey, out var store)) { store = new FakeStore(); Stores[monthKey] = store; }
            return store;
        }
        public IReadOnlyList<string> KnownMonthKeys() => Stores.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray();
        public string PathForMonth(string monthKey) => "archive-" + monthKey + ".json";
    }

    [Fact]
    public void archive_moves_only_prior_terminal_entries_by_month()
    {
        var live = new FakeStore { Current = Ledger(
            Entry(1, "2026-11-30", 1, ResidentMilestoneAttemptPhase.Confirmed),
            Entry(2, "2026-12-01", 2, ResidentMilestoneAttemptPhase.Rejected, (int)ResidentMilestoneRejectionCategory.PanelNotEntered),
            Entry(3, "2026-12-02", 1, ResidentMilestoneAttemptPhase.Reserved),
            Entry(4, "2026-12-28", 1, ResidentMilestoneAttemptPhase.Confirmed),
            Entry(5, "2026-12-29", 1, ResidentMilestoneAttemptPhase.Rejected, (int)ResidentMilestoneRejectionCategory.Unknown)) };
        var resolver = new FakeResolver();
        var outcome = ResidentMilestoneAttemptArchiveCoordinator.Archive(live, resolver, "2026-12-28");
        Assert.Equal(ResidentMilestoneAttemptArchiveCoordinator.ArchiveOutcome.Archived, outcome);
        Assert.Equal(new long[] { 1 }, resolver.Stores["2026-11"].Current!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 2 }, resolver.Stores["2026-12"].Current!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 3, 4, 5 }, live.Current!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.False(live.LeaseHeld);
        Assert.False(resolver.Stores["2026-11"].LeaseHeld);
    }

    [Fact]
    public void archive_with_no_archivable_entries_writes_nothing()
    {
        var live = new FakeStore { Current = Ledger(Entry(1, "2026-12-28", 1, ResidentMilestoneAttemptPhase.Confirmed)) };
        var outcome = ResidentMilestoneAttemptArchiveCoordinator.Archive(live, new FakeResolver(), "2026-12-28");
        Assert.Equal(ResidentMilestoneAttemptArchiveCoordinator.ArchiveOutcome.NoArchivableEntries, outcome);
        Assert.Equal(0, live.WriteCount);
    }

    [Theory]
    [InlineData("2026-2-28")]
    [InlineData("2026-02-30")]
    [InlineData("")]
    public void archive_rejects_non_canonical_current_day_key(string currentDayKey)
    {
        var live = new FakeStore { Current = Ledger(Entry(1, "2026-01-15", 1, ResidentMilestoneAttemptPhase.Confirmed)) };
        var outcome = ResidentMilestoneAttemptArchiveCoordinator.Archive(live, new FakeResolver(), currentDayKey);
        Assert.Equal(ResidentMilestoneAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, outcome);
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void archive_invalid_live_ledger_is_unavailable_without_writes()
    {
        var live = new FakeStore { Current = Ledger(Entry(1, "2026-2-3", 1, ResidentMilestoneAttemptPhase.Confirmed)) };
        var outcome = ResidentMilestoneAttemptArchiveCoordinator.Archive(live, new FakeResolver(), "2026-12-28");
        Assert.Equal(ResidentMilestoneAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, outcome);
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void archive_with_held_live_lease_is_unavailable()
    {
        var live = new FakeStore { Current = Ledger(Entry(1, "2026-01-15", 1, ResidentMilestoneAttemptPhase.Confirmed)), LeaseHeld = true };
        var outcome = ResidentMilestoneAttemptArchiveCoordinator.Archive(live, new FakeResolver(), "2026-12-28");
        Assert.Equal(ResidentMilestoneAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, outcome);
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void archive_invalid_shard_is_unavailable_without_writes()
    {
        var live = new FakeStore { Current = Ledger(Entry(1, "2026-01-15", 1, ResidentMilestoneAttemptPhase.Confirmed)) };
        var resolver = new FakeResolver();
        resolver.Stores["2026-01"] = new FakeStore { Current = Ledger(Entry(1, "2026-2-3", 1, ResidentMilestoneAttemptPhase.Confirmed)) };
        var outcome = ResidentMilestoneAttemptArchiveCoordinator.Archive(live, resolver, "2026-12-28");
        Assert.Equal(ResidentMilestoneAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, outcome);
        Assert.Equal(0, live.WriteCount);
        Assert.Equal(0, resolver.Stores["2026-01"].WriteCount);
    }

    [Fact]
    public void archive_locked_shard_is_unavailable_without_writes()
    {
        var live = new FakeStore { Current = Ledger(Entry(1, "2026-01-15", 1, ResidentMilestoneAttemptPhase.Confirmed)) };
        var resolver = new FakeResolver();
        resolver.Stores["2026-01"] = new FakeStore { Current = Ledger(), LeaseHeld = true };
        var outcome = ResidentMilestoneAttemptArchiveCoordinator.Archive(live, resolver, "2026-12-28");
        Assert.Equal(ResidentMilestoneAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, outcome);
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void archive_shard_write_failure_leaves_live_untouched()
    {
        var live = new FakeStore { Current = Ledger(Entry(1, "2026-01-15", 1, ResidentMilestoneAttemptPhase.Confirmed)) };
        var resolver = new FakeResolver();
        resolver.Stores["2026-01"] = new FakeStore { FailWrites = true };
        var outcome = ResidentMilestoneAttemptArchiveCoordinator.Archive(live, resolver, "2026-12-28");
        Assert.Equal(ResidentMilestoneAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, outcome);
        Assert.Equal(0, live.WriteCount);
        Assert.Equal(new long[] { 1 }, live.Current!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void archive_full_shard_is_unavailable_without_writes()
    {
        var monthStart = new DateOnly(2027, 5, 1);
        var builder = ImmutableArray.CreateBuilder<ResidentMilestoneAttemptEntry>();
        for (var i = 1; i <= ResidentMilestoneAttemptRules.MaxArchivedAttemptsPerMonth; i++)
            builder.Add(Entry(1000 + i, DayFrom(monthStart, i - 1), 2, ResidentMilestoneAttemptPhase.Confirmed));
        var resolver = new FakeResolver();
        resolver.Stores["2027-05"] = new FakeStore { Current = LedgerOf(builder.ToImmutable()) };
        var live = new FakeStore { Current = Ledger(Entry(501, DayFrom(monthStart, 0), 1, ResidentMilestoneAttemptPhase.Confirmed)) };
        var outcome = ResidentMilestoneAttemptArchiveCoordinator.Archive(live, resolver, "2028-01-01");
        Assert.Equal(ResidentMilestoneAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, outcome);
        Assert.Equal(0, live.WriteCount);
        Assert.Equal(0, resolver.Stores["2027-05"].WriteCount);
    }

    [Fact]
    public void archive_499_shard_accepts_one_more_entry()
    {
        var monthStart = new DateOnly(2026, 1, 1);
        var builder = ImmutableArray.CreateBuilder<ResidentMilestoneAttemptEntry>();
        for (var i = 1; i <= 499; i++)
            builder.Add(Entry(1000 + i, DayFrom(monthStart, i - 1), 2, ResidentMilestoneAttemptPhase.Confirmed));
        var resolver = new FakeResolver();
        resolver.Stores["2027-05"] = new FakeStore { Current = LedgerOf(builder.ToImmutable()) };
        var live = new FakeStore { Current = Ledger(Entry(500, DayFrom(monthStart, 499), 1, ResidentMilestoneAttemptPhase.Confirmed)) };
        var outcome = ResidentMilestoneAttemptArchiveCoordinator.Archive(live, resolver, "2028-01-01");
        Assert.Equal(ResidentMilestoneAttemptArchiveCoordinator.ArchiveOutcome.Archived, outcome);
        Assert.Equal(500, resolver.Stores["2027-05"].Current!.Entries.Length);
        Assert.Equal(ResidentMilestoneAttemptLedger.Empty, live.Current);
    }

    [Fact]
    public void archive_identical_shard_entry_is_idempotent()
    {
        var entry = Entry(1, "2026-11-30", 1, ResidentMilestoneAttemptPhase.Confirmed);
        var live = new FakeStore { Current = Ledger(entry) };
        var resolver = new FakeResolver();
        resolver.Stores["2026-11"] = new FakeStore { Current = Ledger(entry) };
        var outcome = ResidentMilestoneAttemptArchiveCoordinator.Archive(live, resolver, "2026-12-28");
        Assert.Equal(ResidentMilestoneAttemptArchiveCoordinator.ArchiveOutcome.Archived, outcome);
        Assert.Equal(new long[] { 1 }, resolver.Stores["2026-11"].Current!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(ResidentMilestoneAttemptLedger.Empty, live.Current);
    }

    [Fact]
    public void archive_conflicting_shard_entry_is_unavailable_without_writes()
    {
        var live = new FakeStore { Current = Ledger(Entry(2, "2026-11-30", 1, ResidentMilestoneAttemptPhase.Confirmed)) };
        var resolver = new FakeResolver();
        resolver.Stores["2026-11"] = new FakeStore { Current = Ledger(Entry(1, "2026-11-30", 1, ResidentMilestoneAttemptPhase.Confirmed)) };
        var outcome = ResidentMilestoneAttemptArchiveCoordinator.Archive(live, resolver, "2026-12-28");
        Assert.Equal(ResidentMilestoneAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, outcome);
        Assert.Equal(0, live.WriteCount);
        Assert.Equal(0, resolver.Stores["2026-11"].WriteCount);
    }

    [Fact]
    public void reserve_next_high_water_across_live_and_shards_500_to_501()
    {
        var live = new FakeStore { Current = Ledger(Entry(10, "2026-12-20", 1, ResidentMilestoneAttemptPhase.Reserved)) };
        var resolver = new FakeResolver();
        resolver.Stores["2026-11"] = new FakeStore { Current = Ledger(Entry(499, "2026-11-15", 1, ResidentMilestoneAttemptPhase.Confirmed)) };
        resolver.Stores["2026-12"] = new FakeStore { Current = Ledger(Entry(500, "2026-12-10", 1, ResidentMilestoneAttemptPhase.Confirmed)) };
        var entry = new ResidentMilestoneAttemptLocalEntry(live, resolver);
        Assert.Equal(ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.Reserved,
            entry.ReserveNext("2026-12-28", 2, 2000, out var attemptId));
        Assert.Equal(501, attemptId);
        Assert.Equal(501, live.Current!.Entries[^1].AttemptId);
    }

    [Fact]
    public void reserve_next_archived_confirmed_blocks_with_zero_write()
    {
        var live = new FakeStore { Current = Ledger() };
        var resolver = new FakeResolver();
        resolver.Stores["2026-11"] = new FakeStore { Current = Ledger(Entry(1, "2026-11-15", 2, ResidentMilestoneAttemptPhase.Confirmed)) };
        var entry = new ResidentMilestoneAttemptLocalEntry(live, resolver);
        Assert.Equal(ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.TierAlreadyAttempted,
            entry.ReserveNext("2026-11-15", 2, 2000, out var attemptId));
        Assert.Equal(0, attemptId);
        Assert.Equal(0, live.WriteCount);
        Assert.False(live.LeaseHeld);
    }

    [Fact]
    public void reserve_next_archived_rejected_does_not_block()
    {
        var live = new FakeStore { Current = Ledger() };
        var resolver = new FakeResolver();
        resolver.Stores["2026-11"] = new FakeStore { Current = Ledger(Entry(1, "2026-11-15", 2, ResidentMilestoneAttemptPhase.Rejected, (int)ResidentMilestoneRejectionCategory.Unknown)) };
        var entry = new ResidentMilestoneAttemptLocalEntry(live, resolver);
        Assert.Equal(ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.Reserved,
            entry.ReserveNext("2026-11-15", 2, 2000, out var attemptId));
        Assert.Equal(2, attemptId);
    }

    [Fact]
    public void reserve_next_live_confirmed_blocks_with_zero_write()
    {
        var live = new FakeStore { Current = Ledger(Entry(1, "2026-12-28", 2, ResidentMilestoneAttemptPhase.Confirmed)) };
        var entry = new ResidentMilestoneAttemptLocalEntry(live, new FakeResolver());
        Assert.Equal(ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.TierAlreadyAttempted,
            entry.ReserveNext("2026-12-28", 2, 2000, out var attemptId));
        Assert.Equal(0, attemptId);
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void reserve_next_non_terminal_shard_is_unavailable()
    {
        var live = new FakeStore { Current = Ledger() };
        var resolver = new FakeResolver();
        resolver.Stores["2026-11"] = new FakeStore { Current = Ledger(Entry(1, "2026-11-15", 1, ResidentMilestoneAttemptPhase.Pending)) };
        var entry = new ResidentMilestoneAttemptLocalEntry(live, resolver);
        Assert.Equal(ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext("2026-12-28", 1, 2000, out var attemptId));
        Assert.Equal(0, attemptId);
    }

    [Fact]
    public void reserve_next_invalid_shard_is_unavailable()
    {
        var live = new FakeStore { Current = Ledger() };
        var resolver = new FakeResolver();
        resolver.Stores["2026-11"] = new FakeStore { Current = Ledger(Entry(1, "2026-2-3", 1, ResidentMilestoneAttemptPhase.Confirmed)) };
        var entry = new ResidentMilestoneAttemptLocalEntry(live, resolver);
        Assert.Equal(ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext("2026-12-28", 1, 2000, out var attemptId));
        Assert.Equal(0, attemptId);
    }

    [Fact]
    public void reserve_next_locked_shard_is_unavailable()
    {
        var live = new FakeStore { Current = Ledger() };
        var resolver = new FakeResolver();
        resolver.Stores["2026-11"] = new FakeStore { Current = Ledger(), LeaseHeld = true };
        var entry = new ResidentMilestoneAttemptLocalEntry(live, resolver);
        Assert.Equal(ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext("2026-12-28", 1, 2000, out var attemptId));
        Assert.Equal(0, attemptId);
        Assert.False(live.LeaseHeld);
    }

    [Fact]
    public void reserve_next_long_max_value_is_unavailable()
    {
        var live = new FakeStore { Current = Ledger(Entry(long.MaxValue, "2026-12-01", 1, ResidentMilestoneAttemptPhase.Reserved)) };
        var entry = new ResidentMilestoneAttemptLocalEntry(live, new FakeResolver());
        Assert.Equal(ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext("2026-12-28", 1, 2000, out var attemptId));
        Assert.Equal(0, attemptId);
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void resolver_discovers_real_files_and_rejects_invalid_months()
    {
        var dir = Path.Combine(Path.GetTempPath(), "mgw-resident-archive-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            var livePath = Path.Combine(dir, "resident-milestone-attempt.json");
            var resolver = new ResidentMilestoneAttemptArchiveFileResolver(livePath, new FileSystemLedgerStorage(), path => new ResidentMilestoneAttemptArchiveFileStore(path, new FileSystemLedgerStorage()));
            resolver.ForMonth("2026-01").Write(Ledger(Entry(1, "2026-01-15", 1, ResidentMilestoneAttemptPhase.Confirmed)));
            File.WriteAllText(Path.Combine(dir, "resident-milestone-attempt-archive-2026-13.json"), "{}");
            File.WriteAllText(Path.Combine(dir, "resident-milestone-attempt-archive-2026-2.json"), "{}");
            File.WriteAllText(Path.Combine(dir, "resident-milestone-attempt-archive-2026-02.txt"), "{}");
            var known = resolver.KnownMonthKeys(); Assert.Single(known); Assert.Equal("2026-01", known[0]);
            Assert.Equal(Path.Combine(dir, "resident-milestone-attempt-archive-2026-01.json"), resolver.PathForMonth("2026-01"));
            Assert.Throws<ArgumentException>(() => resolver.ForMonth("2026-13"));
            Assert.Throws<ArgumentException>(() => resolver.PathForMonth("2026-2"));
        }
        finally { try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); } catch { } }
    }

    [Fact]
    public void archive_locked_real_shard_is_unavailable_live_unchanged()
    {
        var dir = Path.Combine(Path.GetTempPath(), "mgw-resident-archive-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            var livePath = Path.Combine(dir, "resident-milestone-attempt.json");
            var storage = new FileSystemLedgerStorage();
            var live = new ResidentMilestoneAttemptFileStore(livePath, storage);
            var resolver = new ResidentMilestoneAttemptArchiveFileResolver(livePath, storage, path => new ResidentMilestoneAttemptArchiveFileStore(path, storage));
            live.Write(Ledger(Entry(1, "2026-11-30", 1, ResidentMilestoneAttemptPhase.Confirmed)));
            using var held = resolver.ForMonth("2026-11").TryAcquireExclusiveLease(out _);
            Assert.NotNull(held);
            var before = File.ReadAllBytes(livePath);
            Assert.Equal(ResidentMilestoneAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
                ResidentMilestoneAttemptArchiveCoordinator.Archive(live, resolver, "2026-12-28"));
            Assert.Equal(before, File.ReadAllBytes(livePath));
        }
        finally { try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); } catch { } }
    }
}