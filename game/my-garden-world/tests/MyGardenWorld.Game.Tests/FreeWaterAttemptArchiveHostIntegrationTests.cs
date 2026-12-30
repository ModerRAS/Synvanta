using System.Collections.Immutable;
using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.GardenWater;
using MyGardenWorld.Host;
using MyGardenWorld.Rules.GardenWater;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class FreeWaterAttemptArchiveHostIntegrationTests
{
    private static readonly string[] ExpectedTwoMonths = ["2026-11", "2026-12"];
    private static readonly string[] ExpectedSingleMonth = ["2026-11"];
    private static FreeWaterAttemptEntry Entry(long id, string dayKey, long slot, FreeWaterAttemptPhase phase, int rejection = FreeWaterAttemptRules.NoRejection)
        => new(id, dayKey, slot, 1000 + id, phase, rejection);

    private static FreeWaterAttemptLedger Ledger(params FreeWaterAttemptEntry[] entries) => new(entries.ToImmutableArray());

    private static (ServiceProvider Provider, string Directory, string LivePath) BuildHost()
    {
        var directory = Path.Combine(Path.GetTempPath(), "free-water-archive-host-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var livePath = Path.Combine(directory, "free-water.json");
        var services = new ServiceCollection();
        services.AddMyGardenWorldFreeWaterAttempt(new FreeWaterAttemptHostConfiguration(livePath));
        return (services.BuildServiceProvider(), directory, livePath);
    }

    [Fact]
    public void archive_store_path_for_month_matches_resolver_path()
    {
        var (provider, directory, livePath) = BuildHost();
        try
        {
            var configuration = provider.GetRequiredService<FreeWaterAttemptHostConfiguration>();
            var resolver = provider.GetRequiredService<IFreeWaterAttemptArchiveResolver>();
            var expected = Path.Combine(directory, "free-water-archive-2026-11.json");
            Assert.Equal(expected, configuration.ArchiveStorePathForMonth("2026-11"));
            Assert.Equal(expected, ((FreeWaterAttemptArchiveFileResolver)resolver).PathForMonth("2026-11"));
            Assert.Throws<ArgumentException>(() => configuration.ArchiveStorePathForMonth("2026-13"));
        }
        finally { provider.Dispose(); Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void di_registration_creates_no_files_and_resolves_singleton_local_entry()
    {
        var (provider, directory, _) = BuildHost();
        try
        {
            Assert.Empty(Directory.EnumerateFiles(directory));
            var entry = provider.GetRequiredService<FreeWaterAttemptLocalEntry>();
            Assert.Same(entry, provider.GetRequiredService<FreeWaterAttemptLocalEntry>());
            Assert.Empty(Directory.EnumerateFiles(directory));
        }
        finally { provider.Dispose(); Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void real_files_archive_prior_month_and_earlier_month_and_known_month_keys_discover()
    {
        var (provider, directory, livePath) = BuildHost();
        try
        {
            var store = provider.GetRequiredService<FreeWaterAttemptFileStore>();
            Assert.True(store.Write(Ledger(
                Entry(1, "2026-11-30", 1, FreeWaterAttemptPhase.Confirmed),
                Entry(2, "2026-12-27", 2, FreeWaterAttemptPhase.Rejected, (int)FreeWaterRejectionCategory.ServerRejected),
                Entry(3, "2026-12-28", 3, FreeWaterAttemptPhase.Confirmed))));
            var entry = provider.GetRequiredService<FreeWaterAttemptLocalEntry>();
            Assert.Equal(FreeWaterAttemptArchiveCoordinator.ArchiveOutcome.Archived, entry.Archive("2026-12-28"));
            var resolver = provider.GetRequiredService<IFreeWaterAttemptArchiveResolver>();
            Assert.Equal(ExpectedTwoMonths, resolver.KnownMonthKeys().ToArray());
            Assert.Equal(new long[] { 1 }, resolver.ForMonth("2026-11").Read().Ledger!.Entries.Select(e => e.AttemptId).ToArray());
            Assert.Equal(new long[] { 2 }, resolver.ForMonth("2026-12").Read().Ledger!.Entries.Select(e => e.AttemptId).ToArray());
            Assert.Equal(new long[] { 3 }, store.Read().Ledger!.Entries.Select(e => e.AttemptId).ToArray());
            Assert.True(File.Exists(Path.Combine(directory, "free-water-archive-2026-11.json")));
            Assert.True(File.Exists(Path.Combine(directory, "free-water-archive-2026-12.json")));
            Assert.Equal(livePath, store.FullPath);
        }
        finally { provider.Dispose(); Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void reserve_next_high_water_500_to_501_over_real_files()
    {
        var (provider, directory, _) = BuildHost();
        try
        {
            var resolver = provider.GetRequiredService<IFreeWaterAttemptArchiveResolver>();
            Assert.True(resolver.ForMonth("2026-11").Write(Ledger(Entry(500, "2026-11-30", 1, FreeWaterAttemptPhase.Confirmed))));
            var entry = provider.GetRequiredService<FreeWaterAttemptLocalEntry>();
            Assert.Equal(FreeWaterAttemptCoordinator.CoordinatorOutcome.Reserved, entry.ReserveNext("2026-12-28", 0, 2000, out var attemptId));
            Assert.Equal(501, attemptId);
        }
        finally { provider.Dispose(); Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void reserve_next_rejects_archived_business_key_and_live_zero_write()
    {
        var (provider, directory, livePath) = BuildHost();
        try
        {
            var resolver = provider.GetRequiredService<IFreeWaterAttemptArchiveResolver>();
            Assert.True(resolver.ForMonth("2026-11").Write(Ledger(Entry(1, "2026-11-30", 3, FreeWaterAttemptPhase.Confirmed))));
            var entry = provider.GetRequiredService<FreeWaterAttemptLocalEntry>();
            Assert.Equal(FreeWaterAttemptCoordinator.CoordinatorOutcome.SlotDayAlreadyAttempted,
                entry.ReserveNext("2026-11-30", 3, 2000, out var attemptId));
            Assert.Equal(0, attemptId);
            Assert.False(File.Exists(livePath));
        }
        finally { provider.Dispose(); Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void corrupt_or_locked_shard_makes_reserve_next_unavailable_over_real_files()
    {
        var (provider, directory, livePath) = BuildHost();
        try
        {
            var resolver = provider.GetRequiredService<IFreeWaterAttemptArchiveResolver>();
            var shardPath = ((FreeWaterAttemptArchiveFileResolver)resolver).PathForMonth("2026-11");
            File.WriteAllText(shardPath, "corrupt");
            var entry = provider.GetRequiredService<FreeWaterAttemptLocalEntry>();
            Assert.Equal(FreeWaterAttemptCoordinator.CoordinatorOutcome.Unavailable, entry.ReserveNext("2026-12-28", 0, 2000, out _));
            Assert.False(File.Exists(livePath));
            var shardStore = resolver.ForMonth("2026-11");
            using (shardStore.TryAcquireExclusiveLease(out _))
            {
                Assert.Equal(FreeWaterAttemptCoordinator.CoordinatorOutcome.Unavailable, entry.ReserveNext("2026-12-28", 0, 2000, out _));
            }
        }
        finally { provider.Dispose(); Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void known_month_keys_ignores_live_and_invalid_month_files()
    {
        var (provider, directory, _) = BuildHost();
        try
        {
            File.WriteAllText(Path.Combine(directory, "free-water-archive-2026-13.json"), "{}");
            File.WriteAllText(Path.Combine(directory, "free-water-archive-2026-2.json"), "{}");
            File.WriteAllText(Path.Combine(directory, "free-water-archive-2026-11.json"), "{}");
            File.WriteAllText(Path.Combine(directory, "free-water.json"), "{}");
            var resolver = provider.GetRequiredService<IFreeWaterAttemptArchiveResolver>();
            Assert.Equal(ExpectedSingleMonth, resolver.KnownMonthKeys().ToArray());
        }
        finally { provider.Dispose(); Directory.Delete(directory, recursive: true); }
    }
}
