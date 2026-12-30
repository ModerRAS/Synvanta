using System.Collections.Immutable;
using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.GardenLand;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Host;
using MyGardenWorld.Rules.GardenLand;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class GardenLandActionAttemptLocalEntryTests
{
    private static GardenLandActionAttemptEntry Entry(long id, string dayKey, GardenLandActionKind action, long landId, long flowerId, GardenLandActionAttemptPhase phase, int rejection = GardenLandActionAttemptRules.NoRejection)
        => new(id, dayKey, action, landId, flowerId, 1000 + id, phase, rejection);

    private static GardenLandActionAttemptLedger Ledger(params GardenLandActionAttemptEntry[] entries)
        => new(ImmutableArray.Create(entries));

    [Fact]
    public void reserve_next_without_archive_starts_at_one()
    {
        var entry = new GardenLandActionAttemptLocalEntry(new InMemoryActionAttemptStore(), new FakeResolver());
        Assert.Equal(GardenLandActionAttemptCoordinator.CoordinatorOutcome.Reserved,
            entry.ReserveNext("2026-12-28", GardenLandActionKind.Water, 5, 0, 1000, out var attemptId));
        Assert.Equal(1L, attemptId);
    }

    [Fact]
    public void reserve_next_uses_archived_high_water_mark_across_months()
    {
        var resolver = new FakeResolver();
        resolver.Shards["2026-11"] = new InMemoryActionAttemptStore(Ledger(Entry(300, "2026-11-30", GardenLandActionKind.Water, 1, 0, GardenLandActionAttemptPhase.Confirmed)));
        resolver.Shards["2026-12"] = new InMemoryActionAttemptStore(Ledger(Entry(500, "2026-12-27", GardenLandActionKind.Water, 2, 0, GardenLandActionAttemptPhase.Confirmed)));
        var entry = new GardenLandActionAttemptLocalEntry(new InMemoryActionAttemptStore(), resolver);
        Assert.Equal(GardenLandActionAttemptCoordinator.CoordinatorOutcome.Reserved,
            entry.ReserveNext("2026-12-28", GardenLandActionKind.Water, 5, 0, 1000, out var attemptId));
        Assert.Equal(501L, attemptId);
    }

    [Fact]
    public void reserve_next_rejects_archived_business_key_without_writing_live()
    {
        var resolver = new FakeResolver();
        resolver.Shards["2026-12"] = new InMemoryActionAttemptStore(Ledger(Entry(7, "2026-12-28", GardenLandActionKind.Water, 5, 0, GardenLandActionAttemptPhase.Confirmed)));
        var live = new InMemoryActionAttemptStore();
        var entry = new GardenLandActionAttemptLocalEntry(live, resolver);
        Assert.Equal(GardenLandActionAttemptCoordinator.CoordinatorOutcome.LandActionDayAlreadyAttempted,
            entry.ReserveNext("2026-12-28", GardenLandActionKind.Water, 5, 0, 1000, out var attemptId));
        Assert.Equal(0L, attemptId);
        Assert.False(live.Wrote);
    }

    [Fact]
    public void reserve_next_rejects_live_business_key()
    {
        var live = new InMemoryActionAttemptStore(Ledger(Entry(1, "2026-12-28", GardenLandActionKind.Plant, 5, 42, GardenLandActionAttemptPhase.Reserved)));
        var entry = new GardenLandActionAttemptLocalEntry(live, new FakeResolver());
        Assert.Equal(GardenLandActionAttemptCoordinator.CoordinatorOutcome.LandActionDayAlreadyAttempted,
            entry.ReserveNext("2026-12-28", GardenLandActionKind.Plant, 5, 42, 1000, out var attemptId));
        Assert.Equal(0L, attemptId);
    }

    [Fact]
    public void reserve_next_rejects_non_terminal_shard_without_writing()
    {
        var resolver = new FakeResolver();
        resolver.Shards["2026-12"] = new InMemoryActionAttemptStore(Ledger(Entry(1, "2026-12-27", GardenLandActionKind.Water, 1, 0, GardenLandActionAttemptPhase.Reserved)));
        var live = new InMemoryActionAttemptStore();
        var entry = new GardenLandActionAttemptLocalEntry(live, resolver);
        Assert.Equal(GardenLandActionAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext("2026-12-28", GardenLandActionKind.Water, 5, 0, 1000, out var attemptId));
        Assert.Equal(0L, attemptId);
        Assert.False(live.Wrote);
    }

    [Fact]
    public void reserve_next_rejects_oversized_shard_without_writing()
    {
        var builder = ImmutableArray.CreateBuilder<GardenLandActionAttemptEntry>();
        for (var i = 1; i <= GardenLandActionAttemptRules.MaxArchivedAttemptsPerMonth + 1; i++)
            builder.Add(Entry(i, "2026-12-27", GardenLandActionKind.Water, i, 0, GardenLandActionAttemptPhase.Confirmed));
        var resolver = new FakeResolver();
        resolver.Shards["2026-12"] = new InMemoryActionAttemptStore(new GardenLandActionAttemptLedger(builder.ToImmutable()));
        var live = new InMemoryActionAttemptStore();
        var entry = new GardenLandActionAttemptLocalEntry(live, resolver);
        Assert.Equal(GardenLandActionAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext("2026-12-28", GardenLandActionKind.Water, 5, 0, 1000, out var attemptId));
        Assert.Equal(0L, attemptId);
        Assert.False(live.Wrote);
    }

    [Fact]
    public void reserve_next_rejects_invalid_shard_read_and_locked_shard()
    {
        var invalidResolver = new FakeResolver();
        invalidResolver.Shards["2026-12"] = new InMemoryActionAttemptStore { ReturnInvalid = true };
        var live = new InMemoryActionAttemptStore();
        Assert.Equal(GardenLandActionAttemptCoordinator.CoordinatorOutcome.Unavailable,
            new GardenLandActionAttemptLocalEntry(live, invalidResolver).ReserveNext("2026-12-28", GardenLandActionKind.Water, 5, 0, 1000, out var attemptId));
        Assert.Equal(0L, attemptId);
        Assert.False(live.Wrote);

        var lockedResolver = new FakeResolver();
        var shard = new InMemoryActionAttemptStore();
        lockedResolver.Shards["2026-12"] = shard;
        using var held = shard.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        Assert.Equal(GardenLandActionAttemptCoordinator.CoordinatorOutcome.Unavailable,
            new GardenLandActionAttemptLocalEntry(live, lockedResolver).ReserveNext("2026-12-28", GardenLandActionKind.Water, 5, 0, 1000, out attemptId));
        Assert.Equal(0L, attemptId);
    }

    [Theory]
    [InlineData("2026-2-3")]
    [InlineData("2026-02-30")]
    [InlineData(" ")]
    public void reserve_next_rejects_invalid_inputs(string dayKey)
    {
        var entry = new GardenLandActionAttemptLocalEntry(new InMemoryActionAttemptStore(), new FakeResolver());
        Assert.Equal(GardenLandActionAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext(dayKey, GardenLandActionKind.Water, 5, 0, 1000, out var attemptId));
        Assert.Equal(0L, attemptId);
        Assert.Equal(GardenLandActionAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext("2026-12-28", GardenLandActionKind.Plant, 5, 0, 1000, out attemptId));
        Assert.Equal(0L, attemptId);
        Assert.Equal(GardenLandActionAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext("2026-12-28", GardenLandActionKind.Water, 5, 42, 1000, out attemptId));
        Assert.Equal(0L, attemptId);
    }

    [Fact]
    public void archive_via_local_entry_moves_prior_day_terminal_entries()
    {
        var live = new InMemoryActionAttemptStore(Ledger(
            Entry(1, "2026-12-27", GardenLandActionKind.Water, 1, 0, GardenLandActionAttemptPhase.Confirmed),
            Entry(2, "2026-12-28", GardenLandActionKind.Water, 2, 0, GardenLandActionAttemptPhase.Reserved)));
        var resolver = new FakeResolver();
        var entry = new GardenLandActionAttemptLocalEntry(live, resolver);
        Assert.Equal(GardenLandActionAttemptArchiveCoordinator.ArchiveOutcome.Archived, entry.Archive("2026-12-28"));
        Assert.Equal(new long[] { 2 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 1 }, resolver.Shards["2026-12"].Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(GardenLandActionAttemptArchiveCoordinator.ArchiveOutcome.NoArchivableEntries, entry.Archive("2026-12-28"));
    }

    [Fact]
    public void reserve_next_concurrent_real_files_have_unique_ids()
    {
        var dir = Path.Combine(Path.GetTempPath(), "garden-land-entry-" + Guid.NewGuid().ToString("N"));
        try
        {
            var storage = new FileSystemLedgerStorage();
            var live = new GardenLandActionAttemptFileStore(Path.Combine(dir, "live.json"), storage);
            var resolver = new GardenLandActionAttemptArchiveFileResolver(Path.Combine(dir, "live.json"), storage,
                path => new GardenLandActionAttemptArchiveFileStore(path, storage));
            var entry = new GardenLandActionAttemptLocalEntry(live, resolver);
            var outcomes = new GardenLandActionAttemptCoordinator.CoordinatorOutcome[8];
            var ids = new long[8];
            System.Threading.Tasks.Parallel.For(0, 8, i =>
            {
                // Exclusive leases do not wait: retry Unavailable until the lease is free.
                for (var attempt = 0; attempt < 200; attempt++)
                {
                    outcomes[i] = entry.ReserveNext("2026-12-28", GardenLandActionKind.Water, 100 + i, 0, 1000, out var id);
                    if (outcomes[i] != GardenLandActionAttemptCoordinator.CoordinatorOutcome.Unavailable) { ids[i] = id; break; }
                    System.Threading.Thread.Sleep(5);
                }
            });
            Assert.All(outcomes, o => Assert.Equal(GardenLandActionAttemptCoordinator.CoordinatorOutcome.Reserved, o));
            Assert.Equal(8, ids.Distinct().Count());
            Assert.Equal(8, live.Read().Ledger!.Entries.Length);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    // ----- Real-disk integration through Host DI and real configuration -----

    private static (ServiceProvider Provider, string Dir, GardenLandActionAttemptHostConfiguration Config) BuildHostProvider(string dir)
    {
        Directory.CreateDirectory(dir);
        var config = new GardenLandActionAttemptHostConfiguration(Path.Combine(dir, "garden-land-action-attempts.json"));
        var services = new ServiceCollection();
        services.AddMyGardenWorldGardenLandActionAttempt(config);
        return (services.BuildServiceProvider(), dir, config);
    }

    [Fact]
    public void host_di_archive_discovers_earlier_months_and_reserve_next_uses_high_water_mark()
    {
        var dir = Path.Combine(Path.GetTempPath(), "garden-land-host-" + Guid.NewGuid().ToString("N"));
        try
        {
            var (provider, _, config) = BuildHostProvider(dir);
            using var _ = provider;
            var live = provider.GetRequiredService<GardenLandActionAttemptFileStore>();
            var resolver = provider.GetRequiredService<IGardenLandActionAttemptArchiveResolver>();
            var entry = provider.GetRequiredService<GardenLandActionAttemptLocalEntry>();
            var fileResolver = (GardenLandActionAttemptArchiveFileResolver)resolver;
            Assert.Equal(fileResolver.PathForMonth("2026-12"), config.ArchiveStorePathForMonth("2026-12"));
            Assert.Equal(GardenLandActionAttemptFileStatus.Missing, resolver.ForMonth("2026-12").Read().Status);

            var builder = ImmutableArray.CreateBuilder<GardenLandActionAttemptEntry>();
            for (var i = 1; i <= GardenLandActionAttemptRules.MaxKeptAttempts - 2; i++)
                builder.Add(Entry(i, "2026-11-30", GardenLandActionKind.Water, i, 0, GardenLandActionAttemptPhase.Confirmed));
            builder.Add(Entry(499, "2026-12-27", GardenLandActionKind.Water, 499, 0, GardenLandActionAttemptPhase.Confirmed));
            builder.Add(Entry(500, "2026-12-28", GardenLandActionKind.Water, 500, 0, GardenLandActionAttemptPhase.Reserved));
            live.Write(new GardenLandActionAttemptLedger(builder.ToImmutable()));

            Assert.Equal(GardenLandActionAttemptArchiveCoordinator.ArchiveOutcome.Archived, entry.Archive("2026-12-28"));
            var known = resolver.KnownMonthKeys();
            Assert.Equal(2, known.Count); Assert.Equal("2026-11", known[0]); Assert.Equal("2026-12", known[1]);
            Assert.Equal(GardenLandActionAttemptRules.MaxKeptAttempts - 2, resolver.ForMonth("2026-11").Read().Ledger!.Entries.Length);
            Assert.Single(resolver.ForMonth("2026-12").Read().Ledger!.Entries);
            Assert.Equal(new long[] { 500 }, live.Read().Ledger!.Entries.Select(e => e.AttemptId).ToArray());

            Assert.Equal(GardenLandActionAttemptCoordinator.CoordinatorOutcome.Reserved,
                entry.ReserveNext("2026-12-28", GardenLandActionKind.Water, 999, 0, 2000, out var attemptId));
            Assert.Equal(501L, attemptId);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void host_di_reserve_next_rejects_archived_business_key_and_live_stays_empty()
    {
        var dir = Path.Combine(Path.GetTempPath(), "garden-land-host-" + Guid.NewGuid().ToString("N"));
        try
        {
            var (provider, _, _) = BuildHostProvider(dir);
            using var _ = provider;
            var live = provider.GetRequiredService<GardenLandActionAttemptFileStore>();
            var entry = provider.GetRequiredService<GardenLandActionAttemptLocalEntry>();
            live.Write(Ledger(Entry(1, "2026-11-15", GardenLandActionKind.Water, 5, 0, GardenLandActionAttemptPhase.Confirmed)));
            Assert.Equal(GardenLandActionAttemptArchiveCoordinator.ArchiveOutcome.Archived, entry.Archive("2026-12-01"));
            Assert.Empty(live.Read().Ledger!.Entries);
            Assert.Equal(GardenLandActionAttemptCoordinator.CoordinatorOutcome.LandActionDayAlreadyAttempted,
                entry.ReserveNext("2026-11-15", GardenLandActionKind.Water, 5, 0, 2000, out var attemptId));
            Assert.Equal(0L, attemptId);
            Assert.Empty(live.Read().Ledger!.Entries);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void host_di_corrupt_shard_is_unavailable_and_live_unchanged()
    {
        var dir = Path.Combine(Path.GetTempPath(), "garden-land-host-" + Guid.NewGuid().ToString("N"));
        try
        {
            var (provider, _, _) = BuildHostProvider(dir);
            using var _ = provider;
            var live = provider.GetRequiredService<GardenLandActionAttemptFileStore>();
            var resolver = provider.GetRequiredService<IGardenLandActionAttemptArchiveResolver>();
            var entry = provider.GetRequiredService<GardenLandActionAttemptLocalEntry>();
            live.Write(Ledger(Entry(1, "2026-12-27", GardenLandActionKind.Water, 1, 0, GardenLandActionAttemptPhase.Confirmed)));
            var before = File.ReadAllText(live.FullPath);
            File.WriteAllText(((GardenLandActionAttemptArchiveFileResolver)resolver).PathForMonth("2026-12"), "{not-json");
            Assert.Equal(GardenLandActionAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, entry.Archive("2026-12-28"));
            Assert.Equal(before, File.ReadAllText(live.FullPath));
            Assert.Equal(GardenLandActionAttemptCoordinator.CoordinatorOutcome.Unavailable,
                entry.ReserveNext("2026-12-28", GardenLandActionKind.Water, 5, 0, 2000, out var attemptId));
            Assert.Equal(0L, attemptId);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void host_di_locked_shard_is_unavailable_and_live_unchanged()
    {
        var dir = Path.Combine(Path.GetTempPath(), "garden-land-host-" + Guid.NewGuid().ToString("N"));
        try
        {
            var (provider, _, _) = BuildHostProvider(dir);
            using var _ = provider;
            var live = provider.GetRequiredService<GardenLandActionAttemptFileStore>();
            var resolver = provider.GetRequiredService<IGardenLandActionAttemptArchiveResolver>();
            var entry = provider.GetRequiredService<GardenLandActionAttemptLocalEntry>();
            live.Write(Ledger(Entry(1, "2026-12-27", GardenLandActionKind.Water, 1, 0, GardenLandActionAttemptPhase.Confirmed)));
            var before = File.ReadAllText(live.FullPath);
            using var held = resolver.ForMonth("2026-12").TryAcquireExclusiveLease(out var _heldError);
            Assert.NotNull(held);
            Assert.Equal(GardenLandActionAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, entry.Archive("2026-12-28"));
            Assert.Equal(before, File.ReadAllText(live.FullPath));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void host_di_registration_creates_no_files_until_explicit_use()
    {
        var dir = Path.Combine(Path.GetTempPath(), "garden-land-host-" + Guid.NewGuid().ToString("N"));
        try
        {
            var (provider, _, _) = BuildHostProvider(dir);
            using var _ = provider;
            Directory.CreateDirectory(dir);
            Assert.NotNull(provider.GetService<GardenLandActionAttemptLocalEntry>());
            Assert.NotNull(provider.GetService<IGardenLandActionAttemptArchiveResolver>());
            Assert.Empty(Directory.GetFiles(dir));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    private sealed class FakeResolver : IGardenLandActionAttemptArchiveResolver
    {
        public Dictionary<string, InMemoryActionAttemptStore> Shards { get; } = new(StringComparer.Ordinal);
        public IGardenLandActionAttemptStore ForMonth(string monthKey)
            => Shards.TryGetValue(monthKey, out var shard) ? shard : Shards[monthKey] = new InMemoryActionAttemptStore();
        public IReadOnlyList<string> KnownMonthKeys() => Shards.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray();
    }

    private sealed class InMemoryActionAttemptStore : IGardenLandActionAttemptStore
    {
        private GardenLandActionAttemptLedger? _ledger;
        private bool _leaseHeld;
        public bool Wrote { get; private set; }
        public bool ReturnInvalid { get; set; }
        public GardenLandActionAttemptLedger? Ledger => _ledger;
        public InMemoryActionAttemptStore(GardenLandActionAttemptLedger? ledger = null) => _ledger = ledger;
        public GardenLandActionAttemptFileRead Read() => ReturnInvalid
            ? new(GardenLandActionAttemptFileStatus.Invalid, null, "substitute-invalid")
            : _ledger is null
                ? new(GardenLandActionAttemptFileStatus.Missing, null, null)
                : new(GardenLandActionAttemptFileStatus.Valid, _ledger, null);
        public void Write(GardenLandActionAttemptLedger ledger) { Wrote = true; _ledger = ledger; }
        public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage)
        {
            if (_leaseHeld) { errorMessage = "substitute lease held"; return null; }
            _leaseHeld = true; errorMessage = null;
            return new SubstituteLease(() => _leaseHeld = false);
        }
        private sealed class SubstituteLease(Action release) : ILedgerLease
        {
            private Action? _release = release;
            public void Dispose() => Interlocked.Exchange(ref _release, null)?.Invoke();
        }
    }
}
