using System.Collections.Immutable;
using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.FlowerRack;
using MyGardenWorld.Host;
using MyGardenWorld.Rules.FlowerRack;
using Xunit;

namespace MyGardenWorld.Game.Tests;

/// <summary>Real-file regressions for the flower-rack archive resolvers. Unlike the in-memory
/// resolver fakes used elsewhere, these tests build the resolver through Host DI against real
/// files, so a resolver that scans the wrong prefix (or a Host that passes the wrong base path)
/// fails here instead of being masked by a fake.</summary>
public sealed class FlowerRackArchiveRealFileIntegrationTests
{
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "fr-real-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void make_real_resolver_discovers_archived_months_and_reserve_next_uses_archived_high_water()
    {
        var dir = TempDir();
        try
        {
            var livePath = Path.Combine(dir, "flower-rack-make-attempt.json");
            var services = new ServiceCollection();
            services.AddMyGardenWorldFlowerRackMakeAttempt(new FlowerRackMakeAttemptHostConfiguration(livePath));
            using var provider = services.BuildServiceProvider();
            var live = provider.GetRequiredService<FlowerRackMakeAttemptFileStore>();
            var resolver = provider.GetRequiredService<IFlowerRackMakeAttemptArchiveResolver>();
            var entry = provider.GetRequiredService<FlowerRackMakeAttemptLocalEntry>();
            var configuration = provider.GetRequiredService<FlowerRackMakeAttemptHostConfiguration>();

            var entries = new List<FlowerRackMakeAttemptEntry>();
            for (var id = 1; id <= 499; id++)
                entries.Add(new(id, "2026-11-15", id, 1000 + id, FlowerRackMakeAttemptPhase.Confirmed, FlowerRackMakeAttemptRules.NoRejection));
            entries.Add(new(500, "2026-10-31", 900001, 2000, FlowerRackMakeAttemptPhase.Rejected, (int)FlowerRackMakeRejectionCategory.NoMaterial));
            live.Write(new FlowerRackMakeAttemptLedger(ImmutableArray.CreateRange(entries)));

            Assert.Equal(FlowerRackMakeAttemptArchiveCoordinator.ArchiveOutcome.Archived, entry.Archive("2026-12-28"));
            Assert.Equal("2026-10,2026-11", string.Join(",", resolver.KnownMonthKeys()));
            Assert.Equal(configuration.ArchiveStorePathForMonth("2026-11"), ((FlowerRackMakeAttemptArchiveFileStore)resolver.ForMonth("2026-11")).FullPath);
            Assert.Equal(configuration.ArchiveStorePathForMonth("2026-10"), ((FlowerRackMakeAttemptArchiveFileStore)resolver.ForMonth("2026-10")).FullPath);

            // Archived max is 500; the next reservation must be 501, never reused from 1.
            Assert.Equal(FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.Reserved,
                entry.ReserveNext("2026-12-28", 42, 3000, out var attemptId));
            Assert.Equal(501L, attemptId);

            // An archived business key must stay rejected even after the live ledger was emptied.
            Assert.Equal(FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.ArtDayAlreadyAttempted,
                entry.ReserveNext("2026-11-15", 1, 3000, out _));
            Assert.Equal(new long[] { 501 }, live.Read().Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void make_real_resolver_ignores_live_file_and_invalid_month_files()
    {
        var dir = TempDir();
        try
        {
            Directory.CreateDirectory(dir);
            var livePath = Path.Combine(dir, "flower-rack-make-attempt.json");
            File.WriteAllText(livePath, "{}");
            File.WriteAllText(Path.Combine(dir, "flower-rack-make-attempt-archive-2026-11.json"), "{}");
            File.WriteAllText(Path.Combine(dir, "flower-rack-make-attempt-archive-2026-13.json"), "{}");
            File.WriteAllText(Path.Combine(dir, "flower-rack-make-attempt-archive-2026-1.json"), "{}");
            File.WriteAllText(Path.Combine(dir, "flower-rack-make-attempt-archive-2026-12.txt"), "{}");
            File.WriteAllText(Path.Combine(dir, "flower-rack-make-attempt-archive-2026-12.json.bak"), "{}");
            var resolver = new FlowerRackMakeAttemptArchiveFileResolver(livePath,
                new MyGardenWorld.Game.Persistence.FileSystemLedgerStorage(),
                path => new FlowerRackMakeAttemptArchiveFileStore(path, new MyGardenWorld.Game.Persistence.FileSystemLedgerStorage()));
            Assert.Equal("2026-11", string.Join(",", resolver.KnownMonthKeys()));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void make_reserve_next_unavailable_on_corrupt_or_locked_real_shard_without_writing_live()
    {
        var dir = TempDir();
        try
        {
            var livePath = Path.Combine(dir, "flower-rack-make-attempt.json");
            var services = new ServiceCollection();
            services.AddMyGardenWorldFlowerRackMakeAttempt(new FlowerRackMakeAttemptHostConfiguration(livePath));
            using var provider = services.BuildServiceProvider();
            var live = provider.GetRequiredService<FlowerRackMakeAttemptFileStore>();
            var resolver = provider.GetRequiredService<IFlowerRackMakeAttemptArchiveResolver>();
            var entry = provider.GetRequiredService<FlowerRackMakeAttemptLocalEntry>();

            live.Write(new FlowerRackMakeAttemptLedger(ImmutableArray.Create(new FlowerRackMakeAttemptEntry(
                1, "2026-11-15", 1, 1000, FlowerRackMakeAttemptPhase.Confirmed, FlowerRackMakeAttemptRules.NoRejection))));
            Assert.Equal(FlowerRackMakeAttemptArchiveCoordinator.ArchiveOutcome.Archived, entry.Archive("2026-12-28"));
            Assert.True(File.Exists(Path.Combine(dir, "flower-rack-make-attempt-archive-2026-11.json")));

            // Corrupt shard: Unavailable and live stays empty.
            File.WriteAllText(Path.Combine(dir, "flower-rack-make-attempt-archive-2026-11.json"), "{not json");
            Assert.Equal(FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.Unavailable,
                entry.ReserveNext("2026-12-28", 42, 3000, out _));
            Assert.Empty(live.Read().Ledger!.Entries);

            // Locked shard: Unavailable and live stays empty; release and retry succeeds.
            File.WriteAllText(Path.Combine(dir, "flower-rack-make-attempt-archive-2026-11.json"),
                FlowerRackMakeAttemptCodec.Serialize(new FlowerRackMakeAttemptLedger(ImmutableArray.Create(
                    new FlowerRackMakeAttemptEntry(1, "2026-11-15", 1, 1000, FlowerRackMakeAttemptPhase.Confirmed, FlowerRackMakeAttemptRules.NoRejection)))));
            using var held = resolver.ForMonth("2026-11").TryAcquireExclusiveLease(out _);
            Assert.NotNull(held);
            Assert.Equal(FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.Unavailable,
                entry.ReserveNext("2026-12-28", 42, 3000, out _));
            Assert.Empty(live.Read().Ledger!.Entries);
            held!.Dispose();
            Assert.Equal(FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.Reserved,
                entry.ReserveNext("2026-12-28", 42, 3000, out var attemptId));
            Assert.Equal(2L, attemptId);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void goldcollect_real_resolver_discovers_months_and_reserve_next_uses_archived_high_water()
    {
        var dir = TempDir();
        try
        {
            var livePath = Path.Combine(dir, "flower-rack-gold-collect-attempt.json");
            var services = new ServiceCollection();
            services.AddMyGardenWorldFlowerRackGoldCollectAttempt(new FlowerRackGoldCollectAttemptHostConfiguration(livePath));
            using var provider = services.BuildServiceProvider();
            var live = provider.GetRequiredService<FlowerRackGoldCollectAttemptFileStore>();
            var resolver = provider.GetRequiredService<IFlowerRackGoldCollectAttemptArchiveResolver>();
            var entry = provider.GetRequiredService<FlowerRackGoldCollectAttemptLocalEntry>();
            var configuration = provider.GetRequiredService<FlowerRackGoldCollectAttemptHostConfiguration>();

            var entries = new List<FlowerRackGoldCollectAttemptEntry>();
            for (var id = 1; id <= 500; id++)
                entries.Add(new(id, "2026-11-15", "collect-" + id, 10, 1000 + id, FlowerRackGoldCollectAttemptPhase.Confirmed, FlowerRackGoldCollectAttemptRules.NoRejection));
            live.Write(new FlowerRackGoldCollectAttemptLedger(ImmutableArray.CreateRange(entries)));

            Assert.Equal(FlowerRackGoldCollectAttemptLocalEntry.EntryOutcome.Archived, entry.Archive("2026-12-28"));
            Assert.Equal("2026-11", string.Join(",", resolver.KnownMonthKeys()));
            Assert.Equal(FlowerRackGoldCollectAttemptHostConfiguration.ArchiveStorePathForMonth(livePath, "2026-11"), ((FlowerRackGoldCollectAttemptFileStore)resolver.ForMonth("2026-11")).FullPath);
            Assert.Equal(FlowerRackGoldCollectAttemptLocalEntry.EntryOutcome.Reserved,
                entry.ReserveNext("2026-12-28", "collect-new", 5, 3000, out var attemptId));
            Assert.Equal(501L, attemptId);
            Assert.Equal(FlowerRackGoldCollectAttemptLocalEntry.EntryOutcome.CollectDayAlreadyAttempted,
                entry.ReserveNext("2026-11-15", "collect-1", 5, 3000, out _));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void sell_real_resolver_discovers_months_and_reserve_next_uses_archived_high_water()
    {
        var dir = TempDir();
        try
        {
            var livePath = Path.Combine(dir, "flower-rack-sell-attempt.json");
            var services = new ServiceCollection();
            services.AddMyGardenWorldFlowerRackSellAttempt(new FlowerRackSellAttemptHostConfiguration(livePath));
            using var provider = services.BuildServiceProvider();
            var live = provider.GetRequiredService<FlowerRackSellAttemptFileStore>();
            var resolver = provider.GetRequiredService<IFlowerRackSellAttemptArchiveResolver>();
            var entry = provider.GetRequiredService<FlowerRackSellAttemptLocalEntry>();
            var configuration = provider.GetRequiredService<FlowerRackSellAttemptHostConfiguration>();

            var entries = new List<FlowerRackSellAttemptEntry>();
            for (var id = 1; id <= 500; id++)
                entries.Add(new(id, "2026-11-15", "sell-" + id, 3, 1000 + id, FlowerRackSellAttemptPhase.Confirmed, FlowerRackSellAttemptRules.NoRejection));
            live.Write(new FlowerRackSellAttemptLedger(ImmutableArray.CreateRange(entries)));

            Assert.Equal(FlowerRackSellAttemptArchiveCoordinator.ArchiveOutcome.Archived, entry.Archive("2026-12-28"));
            Assert.Equal("2026-11", string.Join(",", resolver.KnownMonthKeys()));
            Assert.Equal(configuration.ArchiveStorePathForMonth("2026-11"), ((FlowerRackSellAttemptArchiveFileStore)resolver.ForMonth("2026-11")).FullPath);
            Assert.Equal(FlowerRackSellAttemptCoordinator.CoordinatorOutcome.Reserved,
                entry.ReserveNext("2026-12-28", "sell-new", 2, 3000, out var attemptId));
            Assert.Equal(501L, attemptId);
            Assert.Equal(FlowerRackSellAttemptCoordinator.CoordinatorOutcome.SellDayAlreadyAttempted,
                entry.ReserveNext("2026-11-15", "sell-1", 2, 3000, out _));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }
}
