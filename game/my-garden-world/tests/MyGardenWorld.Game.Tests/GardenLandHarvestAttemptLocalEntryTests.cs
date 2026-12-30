using System.Collections.Immutable;
using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.GardenLand;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Host;
using MyGardenWorld.Rules.GardenLand;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class GardenLandHarvestAttemptLocalEntryTests
{
    private sealed class InMemoryStore : IGardenLandHarvestAttemptStore
    {
        private readonly object _gate = new();
        private bool _leased;
        public GardenLandHarvestAttemptLedger? Ledger { get; private set; }
        public bool ReturnInvalid { get; set; }
        public bool FailWrite { get; set; }
        public static string FullPath => "in-memory";
        public InMemoryStore() {}
        public InMemoryStore(GardenLandHarvestAttemptLedger? ledger) => Ledger = ledger;
        public GardenLandHarvestAttemptFileRead Read()
        {
            if (ReturnInvalid) return new GardenLandHarvestAttemptFileRead(GardenLandHarvestAttemptFileStatus.Invalid, null, "invalid");
            return Ledger is null
                ? new GardenLandHarvestAttemptFileRead(GardenLandHarvestAttemptFileStatus.Missing, null, null)
                : new GardenLandHarvestAttemptFileRead(GardenLandHarvestAttemptFileStatus.Valid, Ledger, null);
        }
        public void Write(GardenLandHarvestAttemptLedger ledger)
        {
            if (FailWrite) throw new IOException("write failed");
            Ledger = ledger;
        }
        public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage)
        {
            lock (_gate)
            {
                if (_leased) { errorMessage = "locked"; return null; }
                _leased = true; errorMessage = null;
                return new Lease(this);
            }
        }
        private sealed class Lease : ILedgerLease
        {
            private readonly InMemoryStore _owner;
            private bool _disposed;
            public Lease(InMemoryStore owner) => _owner = owner;
            public void Dispose()
            {
                lock (_owner._gate)
                {
                    if (!_disposed) { _disposed = true; _owner._leased = false; }
                }
            }
        }
    }

    private sealed class InMemoryResolver : IGardenLandHarvestAttemptArchiveResolver
    {
        private readonly Dictionary<string, InMemoryStore> _stores = new(StringComparer.Ordinal);
        public IGardenLandHarvestAttemptStore ForMonth(string monthKey) => _stores.TryGetValue(monthKey, out var s) ? s : _stores[monthKey] = new InMemoryStore();
        public IReadOnlyList<string> KnownMonthKeys() => _stores.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray();
        public void Seed(string monthKey, GardenLandHarvestAttemptLedger? ledger) => _stores[monthKey] = new InMemoryStore(ledger);
    }

    private static GardenLandHarvestAttemptEntry Entry(long id, string dayKey, long landId, GardenLandHarvestAttemptPhase phase, int rejection = -1)
        => new(id, dayKey, landId, 1000 + id, phase, rejection);

    private static GardenLandHarvestAttemptLedger Ledger(params GardenLandHarvestAttemptEntry[] entries) => new(entries.ToImmutableArray());

    [Fact]
    public void archive_moves_only_terminal_prior_day_entries_and_keeps_rest_live()
    {
        var live = new InMemoryStore(Ledger(
            Entry(1, "2026-12-27", 1001, GardenLandHarvestAttemptPhase.Confirmed),
            Entry(2, "2026-12-27", 1002, GardenLandHarvestAttemptPhase.Rejected, (int)GardenLandHarvestRejectionCategory.GuardBlocked),
            Entry(3, "2026-12-27", 1003, GardenLandHarvestAttemptPhase.Reserved),
            Entry(4, "2026-12-28", 1004, GardenLandHarvestAttemptPhase.Confirmed)));
        var resolver = new InMemoryResolver();
        var entry = new GardenLandHarvestAttemptLocalEntry(live, resolver);
        Assert.Equal(GardenLandHarvestAttemptArchiveCoordinator.ArchiveOutcome.Archived, entry.Archive("2026-12-28"));
        Assert.Equal(new long[] { 3, 4 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 1, 2 }, ((InMemoryStore)resolver.ForMonth("2026-12")).Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal("2026-12", Assert.Single(resolver.KnownMonthKeys()));
    }

    [Fact]
    public void archive_reports_no_archivable_entries_when_nothing_terminal_prior()
    {
        var live = new InMemoryStore(Ledger(Entry(1, "2026-12-28", 1001, GardenLandHarvestAttemptPhase.Confirmed)));
        var entry = new GardenLandHarvestAttemptLocalEntry(live, new InMemoryResolver());
        Assert.Equal(GardenLandHarvestAttemptArchiveCoordinator.ArchiveOutcome.NoArchivableEntries, entry.Archive("2026-12-28"));
        Assert.Equal(new long[] { 1 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void archive_is_idempotent_for_identical_entries_and_unavailable_on_conflict()
    {
        var live = new InMemoryStore(Ledger(Entry(1, "2026-12-27", 1001, GardenLandHarvestAttemptPhase.Confirmed)));
        var resolver = new InMemoryResolver();
        resolver.Seed("2026-12", Ledger(Entry(1, "2026-12-27", 1001, GardenLandHarvestAttemptPhase.Confirmed)));
        var entry = new GardenLandHarvestAttemptLocalEntry(live, resolver);
        Assert.Equal(GardenLandHarvestAttemptArchiveCoordinator.ArchiveOutcome.Archived, entry.Archive("2026-12-28"));
        Assert.Single(resolver.ForMonth("2026-12").Read().Ledger!.Entries);
        Assert.Empty(live.Ledger!.Entries);
        live.Write(Ledger(Entry(2, "2026-12-27", 1001, GardenLandHarvestAttemptPhase.Confirmed)));
        Assert.Equal(GardenLandHarvestAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, entry.Archive("2026-12-28"));
        Assert.Equal(new long[] { 2 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void archive_full_month_precheck_is_unavailable_without_writing()
    {
        var fill = Enumerable.Range(1, GardenLandHarvestAttemptRules.MaxArchivedAttemptsPerMonth)
            .Select(i => Entry(i, "2026-11-30", 1000 + i, GardenLandHarvestAttemptPhase.Confirmed)).ToArray();
        var resolver = new InMemoryResolver();
        resolver.Seed("2026-11", Ledger(fill));
        var live = new InMemoryStore(Ledger(Entry(501, "2026-11-29", 2000, GardenLandHarvestAttemptPhase.Confirmed)));
        var entry = new GardenLandHarvestAttemptLocalEntry(live, resolver);
        Assert.Equal(GardenLandHarvestAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, entry.Archive("2026-12-01"));
        Assert.Equal(new long[] { 501 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(GardenLandHarvestAttemptRules.MaxArchivedAttemptsPerMonth, resolver.ForMonth("2026-11").Read().Ledger!.Entries.Length);
    }

    [Fact]
    public void archive_is_unavailable_when_shard_invalid_and_live_unchanged()
    {
        var live = new InMemoryStore(Ledger(Entry(1, "2026-12-27", 1001, GardenLandHarvestAttemptPhase.Confirmed)));
        var resolver = new InMemoryResolver();
        ((InMemoryStore)resolver.ForMonth("2026-12")).ReturnInvalid = true;
        var entry = new GardenLandHarvestAttemptLocalEntry(live, resolver);
        Assert.Equal(GardenLandHarvestAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, entry.Archive("2026-12-28"));
        Assert.Equal(new long[] { 1 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void reserve_next_uses_cross_month_high_water_mark()
    {
        var resolver = new InMemoryResolver();
        resolver.Seed("2026-11", Ledger(Entry(500, "2026-11-30", 1001, GardenLandHarvestAttemptPhase.Confirmed)));
        var live = new InMemoryStore(Ledger(Entry(3, "2026-12-28", 1002, GardenLandHarvestAttemptPhase.Reserved)));
        var entry = new GardenLandHarvestAttemptLocalEntry(live, resolver);
        Assert.Equal(GardenLandHarvestAttemptCoordinator.CoordinatorOutcome.Reserved,
            entry.ReserveNext("2026-12-28", 1003, 2000, out var attemptId));
        Assert.Equal(501L, attemptId);
        Assert.Equal(new long[] { 3, 501 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void reserve_next_rejects_archived_business_key_without_writing()
    {
        var resolver = new InMemoryResolver();
        resolver.Seed("2026-11", Ledger(Entry(1, "2026-11-15", 1001, GardenLandHarvestAttemptPhase.Confirmed)));
        var live = new InMemoryStore();
        var entry = new GardenLandHarvestAttemptLocalEntry(live, resolver);
        Assert.Equal(GardenLandHarvestAttemptCoordinator.CoordinatorOutcome.LandDayAlreadyAttempted,
            entry.ReserveNext("2026-11-15", 1001, 2000, out var attemptId));
        Assert.Equal(0L, attemptId);
        Assert.Null(live.Ledger);
    }

    [Fact]
    public void reserve_next_unavailable_when_shard_invalid_or_non_terminal()
    {
        var badResolver = new InMemoryResolver();
        ((InMemoryStore)badResolver.ForMonth("2026-12")).ReturnInvalid = true;
        var live1 = new InMemoryStore();
        Assert.Equal(GardenLandHarvestAttemptCoordinator.CoordinatorOutcome.Unavailable,
            new GardenLandHarvestAttemptLocalEntry(live1, badResolver).ReserveNext("2026-12-28", 1001, 2000, out var a1));
        Assert.Equal(0L, a1);
        var dirtyResolver = new InMemoryResolver();
        dirtyResolver.Seed("2026-12", Ledger(Entry(1, "2026-12-27", 1001, GardenLandHarvestAttemptPhase.Reserved)));
        var live2 = new InMemoryStore();
        Assert.Equal(GardenLandHarvestAttemptCoordinator.CoordinatorOutcome.Unavailable,
            new GardenLandHarvestAttemptLocalEntry(live2, dirtyResolver).ReserveNext("2026-12-28", 1002, 2000, out var a2));
        Assert.Equal(0L, a2);
        Assert.Null(live2.Ledger);
    }

    [Fact]
    public void reserve_next_rejects_non_canonical_day_key()
    {
        var entry = new GardenLandHarvestAttemptLocalEntry(new InMemoryStore(), new InMemoryResolver());
        Assert.Equal(GardenLandHarvestAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext("2026-2-3", 1001, 2000, out var attemptId));
        Assert.Equal(0L, attemptId);
    }

    [Fact]
    public void concurrent_reserve_next_produces_unique_ids()
    {
        var live = new InMemoryStore();
        var entry = new GardenLandHarvestAttemptLocalEntry(live, new InMemoryResolver());
        var outcomes = new GardenLandHarvestAttemptCoordinator.CoordinatorOutcome[8];
        var ids = new long[8];
        Parallel.For(0, 8, i =>
        {
            // Exclusive leases make contenders report Unavailable; retry like FreeWater
            // until each caller wins the lease, then verify unique ids.
            for (var attempt = 0; attempt < 5000; attempt++)
            {
                outcomes[i] = entry.ReserveNext("2026-12-28", 1000 + i, 1000 + i, out var id);
                ids[i] = id;
                if (outcomes[i] != GardenLandHarvestAttemptCoordinator.CoordinatorOutcome.Unavailable) break;
                System.Threading.Thread.Sleep(1);
            }
        });
        Assert.All(outcomes, o => Assert.Equal(GardenLandHarvestAttemptCoordinator.CoordinatorOutcome.Reserved, o));
        Assert.Equal(8, ids.Distinct().Count());
        Assert.Equal(8, live.Ledger!.Entries.Length);
    }

    // ----- Real-disk integration through Host DI and real configuration -----
    private static (ServiceProvider Provider, GardenLandHarvestAttemptHostConfiguration Config) BuildHostProvider(string dir)
    {
        var config = new GardenLandHarvestAttemptHostConfiguration(Path.Combine(dir, "garden-land-harvest-attempts.json"));
        var services = new ServiceCollection();
        services.AddMyGardenWorldGardenLandHarvestAttempt(config);
        return (services.BuildServiceProvider(), config);
    }

    [Fact]
    public void host_di_archive_discovers_earlier_months_and_reserve_next_uses_high_water_mark_500_to_501()
    {
        var dir = Path.Combine(Path.GetTempPath(), "garden-land-harvest-host-" + Guid.NewGuid().ToString("N"));
        try
        {
            var (provider, config) = BuildHostProvider(dir);
            using var _ = provider;
            var live = provider.GetRequiredService<GardenLandHarvestAttemptFileStore>();
            var resolver = provider.GetRequiredService<IGardenLandHarvestAttemptArchiveResolver>();
            var entry = provider.GetRequiredService<GardenLandHarvestAttemptLocalEntry>();
            var fileResolver = (GardenLandHarvestAttemptArchiveFileResolver)resolver;
            Assert.Equal(fileResolver.PathForMonth("2026-12"), config.ArchiveStorePathForMonth("2026-12"));
            Assert.Equal(GardenLandHarvestAttemptFileStatus.Missing, resolver.ForMonth("2026-12").Read().Status);

            // Live ledger is capped at MaxKeptAttempts (500): 498 November fillers + one
            // December confirmed entry + one same-day reserved entry.
            var builder = ImmutableArray.CreateBuilder<GardenLandHarvestAttemptEntry>();
            for (var i = 1; i <= GardenLandHarvestAttemptRules.MaxArchivedAttemptsPerMonth - 2; i++)
                builder.Add(Entry(i, "2026-11-30", 1000 + i, GardenLandHarvestAttemptPhase.Confirmed));
            builder.Add(Entry(GardenLandHarvestAttemptRules.MaxArchivedAttemptsPerMonth - 1, "2026-12-27", 2000, GardenLandHarvestAttemptPhase.Confirmed));
            builder.Add(Entry(GardenLandHarvestAttemptRules.MaxArchivedAttemptsPerMonth, "2026-12-28", 2001, GardenLandHarvestAttemptPhase.Reserved));
            live.Write(new GardenLandHarvestAttemptLedger(builder.ToImmutable()));

            Assert.Equal(GardenLandHarvestAttemptArchiveCoordinator.ArchiveOutcome.Archived, entry.Archive("2026-12-28"));
            var known = resolver.KnownMonthKeys();
            Assert.Equal(2, known.Count); Assert.Equal("2026-11", known[0]); Assert.Equal("2026-12", known[1]);
            Assert.Equal(GardenLandHarvestAttemptRules.MaxArchivedAttemptsPerMonth - 2, resolver.ForMonth("2026-11").Read().Ledger!.Entries.Length);
            Assert.Single(resolver.ForMonth("2026-12").Read().Ledger!.Entries);
            Assert.Equal(new long[] { GardenLandHarvestAttemptRules.MaxArchivedAttemptsPerMonth }, live.Read().Ledger!.Entries.Select(e => e.AttemptId).ToArray());

            Assert.Equal(GardenLandHarvestAttemptCoordinator.CoordinatorOutcome.Reserved,
                entry.ReserveNext("2026-12-28", 2002, 2000, out var attemptId));
            Assert.Equal((long)GardenLandHarvestAttemptRules.MaxArchivedAttemptsPerMonth + 1, attemptId);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void host_di_reserve_next_rejects_archived_business_key_and_live_stays_empty()
    {
        var dir = Path.Combine(Path.GetTempPath(), "garden-land-harvest-host-" + Guid.NewGuid().ToString("N"));
        try
        {
            var (provider, _) = BuildHostProvider(dir);
            using var _ = provider;
            var live = provider.GetRequiredService<GardenLandHarvestAttemptFileStore>();
            var entry = provider.GetRequiredService<GardenLandHarvestAttemptLocalEntry>();
            live.Write(Ledger(Entry(1, "2026-11-15", 1001, GardenLandHarvestAttemptPhase.Confirmed)));
            Assert.Equal(GardenLandHarvestAttemptArchiveCoordinator.ArchiveOutcome.Archived, entry.Archive("2026-12-01"));
            Assert.Empty(live.Read().Ledger!.Entries);
            Assert.Equal(GardenLandHarvestAttemptCoordinator.CoordinatorOutcome.LandDayAlreadyAttempted,
                entry.ReserveNext("2026-11-15", 1001, 2000, out var attemptId));
            Assert.Equal(0L, attemptId);
            Assert.Empty(live.Read().Ledger!.Entries);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void host_di_corrupt_shard_is_unavailable_and_live_unchanged()
    {
        var dir = Path.Combine(Path.GetTempPath(), "garden-land-harvest-host-" + Guid.NewGuid().ToString("N"));
        try
        {
            var (provider, _) = BuildHostProvider(dir);
            using var _ = provider;
            var live = provider.GetRequiredService<GardenLandHarvestAttemptFileStore>();
            var resolver = provider.GetRequiredService<IGardenLandHarvestAttemptArchiveResolver>();
            var entry = provider.GetRequiredService<GardenLandHarvestAttemptLocalEntry>();
            live.Write(Ledger(Entry(1, "2026-12-27", 1001, GardenLandHarvestAttemptPhase.Confirmed)));
            var before = File.ReadAllText(live.FullPath);
            File.WriteAllText(((GardenLandHarvestAttemptArchiveFileResolver)resolver).PathForMonth("2026-12"), "{not-json");
            Assert.Equal(GardenLandHarvestAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, entry.Archive("2026-12-28"));
            Assert.Equal(before, File.ReadAllText(live.FullPath));
            Assert.Equal(GardenLandHarvestAttemptCoordinator.CoordinatorOutcome.Unavailable,
                entry.ReserveNext("2026-12-28", 1002, 2000, out var attemptId));
            Assert.Equal(0L, attemptId);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void host_di_locked_shard_is_unavailable_and_live_unchanged()
    {
        var dir = Path.Combine(Path.GetTempPath(), "garden-land-harvest-host-" + Guid.NewGuid().ToString("N"));
        try
        {
            var (provider, _) = BuildHostProvider(dir);
            using var _ = provider;
            var live = provider.GetRequiredService<GardenLandHarvestAttemptFileStore>();
            var resolver = provider.GetRequiredService<IGardenLandHarvestAttemptArchiveResolver>();
            var entry = provider.GetRequiredService<GardenLandHarvestAttemptLocalEntry>();
            live.Write(Ledger(Entry(1, "2026-12-27", 1001, GardenLandHarvestAttemptPhase.Confirmed)));
            var before = File.ReadAllText(live.FullPath);
            using var held = resolver.ForMonth("2026-12").TryAcquireExclusiveLease(out var _heldError);
            Assert.NotNull(held);
            Assert.Equal(GardenLandHarvestAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, entry.Archive("2026-12-28"));
            Assert.Equal(before, File.ReadAllText(live.FullPath));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void host_di_registration_creates_no_files_until_explicit_use()
    {
        var dir = Path.Combine(Path.GetTempPath(), "garden-land-harvest-host-" + Guid.NewGuid().ToString("N"));
        try
        {
            var (provider, _) = BuildHostProvider(dir);
            using var _ = provider;
            Assert.NotNull(provider.GetService<GardenLandHarvestAttemptLocalEntry>());
            Assert.NotNull(provider.GetService<IGardenLandHarvestAttemptArchiveResolver>());
            Assert.False(Directory.Exists(dir));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }
}