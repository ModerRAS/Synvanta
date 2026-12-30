using System.Collections.Immutable;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Game.Pearl;
using MyGardenWorld.Rules.Pearl;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class PearlDailyFreeAttemptArchiveCoordinatorTests
{
    private static PearlDailyFreeAttemptEntry Entry(long id, string day, PearlDailyFreeAttemptPhase phase = PearlDailyFreeAttemptPhase.Confirmed, int rejection = -1)
        => new(id, day, 1000, phase, rejection);

    private static PearlDailyFreeAttemptLedger Ledger(params PearlDailyFreeAttemptEntry[] entries) => new(entries.ToImmutableArray());

    private static string Day(int offset) => new DateOnly(2026, 1, 1).AddDays(offset).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    private sealed class FakeStore : IPearlDailyFreeAttemptStore
    {
        public PearlDailyFreeAttemptLedger? Current;
        public bool FailWrites;
        public bool ReturnInvalid;
        public int WriteCount;
        private bool _leaseHeld;

        public PearlDailyFreeAttemptFileRead Read() => ReturnInvalid
            ? new(PearlDailyFreeAttemptFileStatus.Invalid, null, "fake")
            : Current is null ? new(PearlDailyFreeAttemptFileStatus.Missing, null, null)
            : new(PearlDailyFreeAttemptFileStatus.Valid, Current, null);

        public bool Write(PearlDailyFreeAttemptLedger ledger)
        {
            WriteCount++;
            if (FailWrites) return false;
            Current = ledger;
            return true;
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

    private sealed class FakeResolver : IPearlDailyFreeAttemptArchiveResolver
    {
        public readonly Dictionary<string, FakeStore> Stores = new(StringComparer.Ordinal);
        public IPearlDailyFreeAttemptStore ForMonth(string monthKey)
        {
            if (!PearlDailyFreeAttemptRules.IsValidMonthKey(monthKey)) throw new ArgumentException("month", nameof(monthKey));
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
            Entry(2, "2026-12-01", PearlDailyFreeAttemptPhase.Rejected, 0),
            Entry(3, "2026-12-02", PearlDailyFreeAttemptPhase.Reserved),
            Entry(4, "2026-12-28"),
            Entry(5, "2026-12-29", PearlDailyFreeAttemptPhase.Rejected, 1)) };
        var resolver = new FakeResolver();
        Assert.Equal(PearlDailyFreeAttemptArchiveCoordinator.ArchiveOutcome.Archived,
            PearlDailyFreeAttemptArchiveCoordinator.Archive(live, resolver, "2026-12-28"));
        Assert.Equal(new long[] { 3, 4, 5 }, live.Current!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 1 }, resolver.Stores["2026-11"].Current!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 2 }, resolver.Stores["2026-12"].Current!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void archive_no_archivable_entries_writes_nothing()
    {
        var live = new FakeStore { Current = Ledger(Entry(1, "2026-12-28", PearlDailyFreeAttemptPhase.Reserved)) };
        var resolver = new FakeResolver();
        Assert.Equal(PearlDailyFreeAttemptArchiveCoordinator.ArchiveOutcome.NoArchivableEntries,
            PearlDailyFreeAttemptArchiveCoordinator.Archive(live, resolver, "2026-12-28"));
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
        Assert.Equal(PearlDailyFreeAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            PearlDailyFreeAttemptArchiveCoordinator.Archive(live, new FakeResolver(), currentDayKey));
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void archive_invalid_live_ledger_is_unavailable_without_writes()
    {
        var live = new FakeStore { Current = Ledger(Entry(1, "2026-2-3")) };
        Assert.Equal(PearlDailyFreeAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            PearlDailyFreeAttemptArchiveCoordinator.Archive(live, new FakeResolver(), "2026-12-28"));
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void archive_live_lease_held_is_unavailable()
    {
        var live = new FakeStore { Current = Ledger(Entry(1, "2026-11-30")) };
        using var held = live.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        Assert.Equal(PearlDailyFreeAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            PearlDailyFreeAttemptArchiveCoordinator.Archive(live, new FakeResolver(), "2026-12-28"));
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void archive_invalid_shard_is_unavailable_and_live_untouched()
    {
        var live = new FakeStore { Current = Ledger(Entry(1, "2026-11-30")) };
        var resolver = new FakeResolver();
        resolver.Stores["2026-11"] = new FakeStore { ReturnInvalid = true };
        Assert.Equal(PearlDailyFreeAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            PearlDailyFreeAttemptArchiveCoordinator.Archive(live, resolver, "2026-12-28"));
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void archive_locked_shard_is_unavailable_and_live_untouched()
    {
        var live = new FakeStore { Current = Ledger(Entry(1, "2026-11-30")) };
        var resolver = new FakeResolver();
        var shard = new FakeStore();
        resolver.Stores["2026-11"] = shard;
        using var held = shard.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        Assert.Equal(PearlDailyFreeAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            PearlDailyFreeAttemptArchiveCoordinator.Archive(live, resolver, "2026-12-28"));
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void archive_shard_write_failure_leaves_live_untouched()
    {
        var live = new FakeStore { Current = Ledger(Entry(1, "2026-11-30")) };
        var resolver = new FakeResolver();
        resolver.Stores["2026-11"] = new FakeStore { FailWrites = true };
        Assert.Equal(PearlDailyFreeAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            PearlDailyFreeAttemptArchiveCoordinator.Archive(live, resolver, "2026-12-28"));
        Assert.Equal(0, live.WriteCount);
        Assert.Equal(new long[] { 1 }, live.Current!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void archive_full_shard_precheck_is_unavailable_without_writes()
    {
        var live = new FakeStore { Current = Ledger(Entry(501, Day(500))) };
        var resolver = new FakeResolver();
        // Full shard for the incoming entry's month (2027-05), holding 500 distinct days that do
        // not include the incoming day, so the merge fails on capacity alone.
        var monthBuilder = ImmutableArray.CreateBuilder<PearlDailyFreeAttemptEntry>();
        var monthStart = new DateOnly(2027, 5, 1);
        for (var i = 1; i <= PearlDailyFreeAttemptRules.MaxArchivedAttemptsPerMonth; i++)
            monthBuilder.Add(Entry(1000 + i, monthStart.AddDays(i - 1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)));
        resolver.Stores[Day(500).Substring(0, 7)] = new FakeStore { Current = new PearlDailyFreeAttemptLedger(monthBuilder.ToImmutable()) };
        var liveBefore = live.Current;
        Assert.Equal(PearlDailyFreeAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            PearlDailyFreeAttemptArchiveCoordinator.Archive(live, resolver, "2027-06-01"));
        Assert.Equal(0, live.WriteCount);
        Assert.Equal(liveBefore, live.Current);
        Assert.Equal(0, resolver.Stores[Day(500).Substring(0, 7)].WriteCount);
    }

    [Fact]
    public void archive_499_shard_accepts_one_more_entry()
    {
        var builder = ImmutableArray.CreateBuilder<PearlDailyFreeAttemptEntry>();
        var monthStart = new DateOnly(2026, 1, 1);
        for (var i = 1; i <= 499; i++)
            builder.Add(Entry(i, monthStart.AddDays(i - 1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)));
        var incomingDay = monthStart.AddDays(499).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var live = new FakeStore { Current = Ledger(Entry(500, incomingDay)) };
        var resolver = new FakeResolver();
        // The shard for the incoming entry's month holds 499 distinct days (2026-01-01..2027-05-14),
        // none of which is the incoming day (2027-05-15).
        resolver.Stores[incomingDay.Substring(0, 7)] = new FakeStore { Current = new PearlDailyFreeAttemptLedger(builder.ToImmutable()) };
        Assert.Equal(PearlDailyFreeAttemptArchiveCoordinator.ArchiveOutcome.Archived,
            PearlDailyFreeAttemptArchiveCoordinator.Archive(live, resolver, "2027-06-01"));
        Assert.Equal(500, resolver.Stores[incomingDay.Substring(0, 7)].Current!.Entries.Length);
        Assert.Empty(live.Current!.Entries);
    }

    [Fact]
    public void archive_identical_shard_entry_is_idempotent()
    {
        var entry = Entry(1, "2026-11-30");
        var live = new FakeStore { Current = Ledger(entry) };
        var resolver = new FakeResolver();
        resolver.Stores["2026-11"] = new FakeStore { Current = Ledger(entry) };
        Assert.Equal(PearlDailyFreeAttemptArchiveCoordinator.ArchiveOutcome.Archived,
            PearlDailyFreeAttemptArchiveCoordinator.Archive(live, resolver, "2026-12-28"));
        Assert.Empty(live.Current!.Entries);
        Assert.Equal(new long[] { 1 }, resolver.Stores["2026-11"].Current!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(PearlDailyFreeAttemptArchiveCoordinator.ArchiveOutcome.NoArchivableEntries,
            PearlDailyFreeAttemptArchiveCoordinator.Archive(live, resolver, "2026-12-28"));
    }

    [Fact]
    public void archive_conflicting_shard_entry_is_unavailable()
    {
        var live = new FakeStore { Current = Ledger(Entry(2, "2026-11-30")) };
        var resolver = new FakeResolver();
        resolver.Stores["2026-11"] = new FakeStore { Current = Ledger(Entry(1, "2026-11-30")) };
        Assert.Equal(PearlDailyFreeAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            PearlDailyFreeAttemptArchiveCoordinator.Archive(live, resolver, "2026-12-28"));
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void reserve_next_uses_high_water_across_live_and_shards()
    {
        var live = new FakeStore { Current = Ledger(Entry(10, "2026-12-20", PearlDailyFreeAttemptPhase.Reserved)) };
        var resolver = new FakeResolver();
        resolver.Stores["2026-11"] = new FakeStore { Current = Ledger(Entry(499, "2026-11-15")) };
        resolver.Stores["2026-12"] = new FakeStore { Current = Ledger(Entry(500, "2026-12-10")) };
        var entry = new PearlDailyFreeAttemptLocalEntry(live, resolver);
        Assert.Equal(PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.Reserved, entry.ReserveNext("2026-12-28", 2000, out var attemptId));
        Assert.Equal(501, attemptId);
        Assert.Equal(501, live.Current!.Entries[^1].AttemptId);
        Assert.Equal(PearlDailyFreeAttemptPhase.Reserved, live.Current.Entries[^1].Phase);
    }

    [Fact]
    public void reserve_next_rejects_day_key_already_in_shard()
    {
        var live = new FakeStore { Current = PearlDailyFreeAttemptLedger.Empty };
        var resolver = new FakeResolver();
        resolver.Stores["2026-11"] = new FakeStore { Current = Ledger(Entry(7, "2026-11-15")) };
        var entry = new PearlDailyFreeAttemptLocalEntry(live, resolver);
        Assert.Equal(PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.DayAlreadyAttempted, entry.ReserveNext("2026-11-15", 2000, out var attemptId));
        Assert.Equal(0, attemptId);
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void reserve_next_rejects_day_key_already_in_live()
    {
        var live = new FakeStore { Current = Ledger(Entry(3, "2026-12-28", PearlDailyFreeAttemptPhase.Reserved)) };
        var entry = new PearlDailyFreeAttemptLocalEntry(live, new FakeResolver());
        Assert.Equal(PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.DayAlreadyAttempted, entry.ReserveNext("2026-12-28", 2000, out var attemptId));
        Assert.Equal(0, attemptId);
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void reserve_next_non_terminal_shard_is_unavailable()
    {
        var live = new FakeStore { Current = PearlDailyFreeAttemptLedger.Empty };
        var resolver = new FakeResolver();
        resolver.Stores["2026-11"] = new FakeStore { Current = Ledger(Entry(7, "2026-11-15", PearlDailyFreeAttemptPhase.Pending)) };
        var entry = new PearlDailyFreeAttemptLocalEntry(live, resolver);
        Assert.Equal(PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.Unavailable, entry.ReserveNext("2026-12-28", 2000, out var attemptId));
        Assert.Equal(0, attemptId);
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void reserve_next_invalid_shard_is_unavailable()
    {
        var live = new FakeStore { Current = PearlDailyFreeAttemptLedger.Empty };
        var resolver = new FakeResolver();
        resolver.Stores["2026-11"] = new FakeStore { ReturnInvalid = true };
        var entry = new PearlDailyFreeAttemptLocalEntry(live, resolver);
        Assert.Equal(PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.Unavailable, entry.ReserveNext("2026-12-28", 2000, out var attemptId));
        Assert.Equal(0, attemptId);
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void reserve_next_locked_shard_is_unavailable()
    {
        var live = new FakeStore { Current = PearlDailyFreeAttemptLedger.Empty };
        var resolver = new FakeResolver();
        var shard = new FakeStore { Current = Ledger(Entry(7, "2026-11-15")) };
        resolver.Stores["2026-11"] = shard;
        using var held = shard.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        var entry = new PearlDailyFreeAttemptLocalEntry(live, resolver);
        Assert.Equal(PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.Unavailable, entry.ReserveNext("2026-12-28", 2000, out var attemptId));
        Assert.Equal(0, attemptId);
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void reserve_next_long_max_value_high_water_is_unavailable()
    {
        var live = new FakeStore { Current = PearlDailyFreeAttemptLedger.Empty };
        var resolver = new FakeResolver();
        resolver.Stores["2026-11"] = new FakeStore { Current = Ledger(Entry(long.MaxValue, "2026-11-15")) };
        var entry = new PearlDailyFreeAttemptLocalEntry(live, resolver);
        Assert.Equal(PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.Unavailable, entry.ReserveNext("2026-12-28", 2000, out var attemptId));
        Assert.Equal(0, attemptId);
    }

    private static string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pearl-archive-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public void real_files_resolver_discovers_known_month_keys()
    {
        var dir = TempDir();
        var storage = new FileSystemLedgerStorage();
        var resolver = new PearlDailyFreeAttemptArchiveFileResolver(Path.Combine(dir, "pearl.json"), storage,
            path => new PearlDailyFreeAttemptArchiveFileStore(path, storage));
        Assert.Empty(resolver.KnownMonthKeys());
        Assert.True(resolver.ForMonth("2026-11").Write(Ledger(Entry(1, "2026-11-30"))));
        Assert.True(resolver.ForMonth("2026-12").Write(Ledger(Entry(2, "2026-12-01"))));
        File.WriteAllText(Path.Combine(dir, "pearl-archive-2026-13.json"), "{}");
        File.WriteAllText(Path.Combine(dir, "pearl-archive-2026-2.json"), "{}");
        File.WriteAllText(Path.Combine(dir, "pearl-other.json"), "{}");
        string[] expectedMonths = { "2026-11", "2026-12" };
        Assert.Equal(expectedMonths, resolver.KnownMonthKeys());
        Assert.Equal(Path.Combine(dir, "pearl-archive-2026-11.json"), resolver.PathForMonth("2026-11"));
        Assert.Throws<ArgumentException>(() => resolver.ForMonth("2026-13"));
    }

    [Fact]
    public void real_files_concurrent_reserve_next_has_unique_ids()
    {
        var dir = TempDir();
        var livePath = Path.Combine(dir, "pearl.json");
        var storage = new FileSystemLedgerStorage();
        var live = new PearlDailyFreeAttemptFileStore(livePath, storage);
        Assert.True(live.Write(PearlDailyFreeAttemptLedger.Empty));
        var resolver = new PearlDailyFreeAttemptArchiveFileResolver(livePath, storage,
            path => new PearlDailyFreeAttemptArchiveFileStore(path, storage));
        var entry = new PearlDailyFreeAttemptLocalEntry(live, resolver);
        var days = Enumerable.Range(1, 20).Select(i => new DateOnly(2026, 12, 1).AddDays(i - 1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        // Exclusive leases are non-blocking, so contenders observe Unavailable and retry.
        var results = days.Select(day => Task.Run(() =>
        {
            for (var attempt = 0; attempt < 200; attempt++)
            {
                var outcome = entry.ReserveNext(day, 1000, out var id);
                if (outcome == PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.Reserved) return id;
                if (outcome != PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.Unavailable) return 0L;
                Thread.Sleep(5);
            }
            return 0L;
        })).Select(t => t.Result).ToArray();
        Assert.All(results, id => Assert.True(id > 0));
        Assert.Equal(20, results.Distinct().Count());
        Assert.Equal(20, live.Read().Ledger!.Entries.Length);
    }

    [Fact]
    public void real_files_locked_shard_archive_is_unavailable_and_live_unchanged()
    {
        var dir = TempDir();
        var livePath = Path.Combine(dir, "pearl.json");
        var storage = new FileSystemLedgerStorage();
        var live = new PearlDailyFreeAttemptFileStore(livePath, storage);
        var initial = Ledger(Entry(1, "2026-11-30"));
        Assert.True(live.Write(initial));
        var resolver = new PearlDailyFreeAttemptArchiveFileResolver(livePath, storage,
            path => new PearlDailyFreeAttemptArchiveFileStore(path, storage));
        using var held = resolver.ForMonth("2026-11").TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        Assert.Equal(PearlDailyFreeAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            PearlDailyFreeAttemptArchiveCoordinator.Archive(live, resolver, "2026-12-28"));
        Assert.True(live.Read().Ledger!.Entries.SequenceEqual(initial.Entries));
    }
}
