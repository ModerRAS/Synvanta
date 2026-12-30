using System.Collections.Immutable;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.MaterialShop;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Host;
using MyGardenWorld.Rules.MaterialShop;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class MaterialShopPurchaseAttemptArchiveIntegrationTests : IDisposable
{
    private static readonly string[] ExpectedKnownMonthKeys = ["2026-10", "2026-12"];

    private readonly string _dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "synvanta-material-shop-archive-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (System.IO.Directory.Exists(_dir)) System.IO.Directory.Delete(_dir, recursive: true);
    }

    private MaterialShopPurchaseAttemptHostConfiguration _configuration = null!;

    private ServiceProvider BuildProvider()
    {
        System.IO.Directory.CreateDirectory(_dir);
        var services = new ServiceCollection();
        services.AddSingleton<IAtomicLedgerStorage, FileSystemLedgerStorage>();
        _configuration = new MaterialShopPurchaseAttemptHostConfiguration(
            System.IO.Path.Combine(_dir, "material-shop-purchase-attempts.json"));
        services.AddMyGardenWorldMaterialShopPurchaseAttempt(_configuration);
        return services.BuildServiceProvider();
    }

    private static MaterialShopPurchaseAttemptEntry Entry(long id, string day, long shop, MaterialShopPurchaseAttemptPhase phase, int rejection = -1) =>
        MaterialShopPurchaseAttemptArchiveTestData.Entry(id, day, shop, phase, rejection);

    [Fact]
    public void host_di_resolver_discovers_months_and_reserve_next_uses_high_water()
    {
        using var provider = BuildProvider();
        var live = provider.GetRequiredService<MaterialShopPurchaseAttemptFileStore>();
        var resolver = provider.GetRequiredService<IMaterialShopPurchaseAttemptArchiveResolver>();
        var entry = provider.GetRequiredService<MaterialShopPurchaseAttemptLocalEntry>();
        Assert.Equal(
            System.IO.Path.Combine(_dir, "material-shop-purchase-attempts-archive-2026-12.json"),
            _configuration.ArchiveStorePathForMonth("2026-12"));
        Assert.Empty(resolver.KnownMonthKeys());
        var archive = provider.GetRequiredService<IMaterialShopPurchaseAttemptArchiveResolver>();
        Assert.Same(resolver, archive);

        // Seed live: 2 terminal old entries + 1 live reserved entry.
        live.Write(new MaterialShopPurchaseAttemptLedger(ImmutableArray.Create(new[]
        {
            Entry(1, "2026-10-31", 1, MaterialShopPurchaseAttemptPhase.Confirmed),
            Entry(2, "2026-12-27", 2, MaterialShopPurchaseAttemptPhase.Rejected, (int)MaterialShopPurchaseRejectionCategory.InsufficientGold),
            Entry(3, "2026-12-28", 3, MaterialShopPurchaseAttemptPhase.Reserved)
        })));
        Assert.Equal(MaterialShopPurchaseAttemptArchiveCoordinator.ArchiveOutcome.Archived, entry.Archive("2026-12-28"));
        Assert.Equal(ExpectedKnownMonthKeys, resolver.KnownMonthKeys());
        Assert.Equal(new long[] { 3 }, live.Read().Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 1 }, resolver.ForMonth("2026-10").Read().Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 2 }, resolver.ForMonth("2026-12").Read().Ledger!.Entries.Select(e => e.AttemptId).ToArray());

        // Archived business key is refused and live is untouched.
        var before = live.Read().Ledger;
        Assert.Equal(MaterialShopPurchaseAttemptCoordinator.CoordinatorOutcome.ShopDayAlreadyAttempted,
            entry.ReserveNext("2026-12-27", 2, 100, 200, out var attemptId));
        Assert.Equal(0, attemptId);
        Assert.True(live.Read().Ledger!.Equals(before));

        // High water: grow 2026-11 shard to 500 entries with ids 4..503, then next id is 504.
        resolver.ForMonth("2026-11").Write(new MaterialShopPurchaseAttemptLedger(ImmutableArray.Create(
            Enumerable.Range(4, 500).Select(i => Entry(i, "2026-11-01", i, MaterialShopPurchaseAttemptPhase.Confirmed)).ToArray())));
        Assert.Equal(MaterialShopPurchaseAttemptCoordinator.CoordinatorOutcome.Reserved,
            entry.ReserveNext("2026-12-28", 4, 100, 300, out attemptId));
        Assert.Equal(504, attemptId);
    }

    [Fact]
    public void host_di_corrupt_shard_blocks_archive_and_reserve()
    {
        using var provider = BuildProvider();
        var live = provider.GetRequiredService<MaterialShopPurchaseAttemptFileStore>();
        var resolver = provider.GetRequiredService<IMaterialShopPurchaseAttemptArchiveResolver>();
        var entry = provider.GetRequiredService<MaterialShopPurchaseAttemptLocalEntry>();
        live.Write(new MaterialShopPurchaseAttemptLedger(ImmutableArray.Create(new[]
        {
            Entry(1, "2026-12-27", 1, MaterialShopPurchaseAttemptPhase.Confirmed),
            Entry(2, "2026-12-28", 2, MaterialShopPurchaseAttemptPhase.Reserved)
        })));
        System.IO.File.WriteAllText(_configuration.ArchiveStorePathForMonth("2026-12"), "{ this is not json");
        var before = live.Read().Ledger;
        Assert.Equal(MaterialShopPurchaseAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, entry.Archive("2026-12-28"));
        Assert.True(live.Read().Ledger!.Equals(before));
        Assert.Equal(MaterialShopPurchaseAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext("2026-12-28", 3, 100, 100, out var attemptId));
        Assert.Equal(0, attemptId);
        Assert.True(live.Read().Ledger!.Equals(before));
    }

    [Fact]
    public void host_di_busy_shard_blocks_archive()
    {
        using var provider = BuildProvider();
        var live = provider.GetRequiredService<MaterialShopPurchaseAttemptFileStore>();
        var resolver = provider.GetRequiredService<IMaterialShopPurchaseAttemptArchiveResolver>();
        var entry = provider.GetRequiredService<MaterialShopPurchaseAttemptLocalEntry>();
        live.Write(new MaterialShopPurchaseAttemptLedger(ImmutableArray.Create(new[]
        {
            Entry(1, "2026-12-27", 1, MaterialShopPurchaseAttemptPhase.Confirmed),
            Entry(2, "2026-12-28", 2, MaterialShopPurchaseAttemptPhase.Reserved)
        })));
        // The shard file must exist on disk so KnownMonthKeys discovers it before the lease is held.
        resolver.ForMonth("2026-12").Write(new MaterialShopPurchaseAttemptLedger(ImmutableArray.Create(new[]
        {
            Entry(9, "2026-12-20", 9, MaterialShopPurchaseAttemptPhase.Confirmed)
        })));
        using var held = resolver.ForMonth("2026-12").TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        var before = live.Read().Ledger;
        Assert.Equal(MaterialShopPurchaseAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, entry.Archive("2026-12-28"));
        Assert.True(live.Read().Ledger!.Equals(before));
        Assert.Equal(MaterialShopPurchaseAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext("2026-12-28", 3, 100, 100, out var attemptId));
        Assert.Equal(0, attemptId);
    }

    [Fact]
    public void host_di_registration_has_no_side_effects()
    {
        using var provider = BuildProvider();
        Assert.Empty(System.IO.Directory.GetFiles(_dir));
        var entry = provider.GetRequiredService<MaterialShopPurchaseAttemptLocalEntry>();
        Assert.NotNull(entry);
        Assert.Empty(System.IO.Directory.GetFiles(_dir));
    }

    [Fact]
    public void host_configuration_path_for_month_keeps_directory_and_extension()
    {
        var configuration = new MaterialShopPurchaseAttemptHostConfiguration("state\\material-shop-purchase-attempts.json");
        Assert.Equal(
            System.IO.Path.Combine(System.IO.Path.GetFullPath("state"), "material-shop-purchase-attempts-archive-2026-12.json"),
            configuration.ArchiveStorePathForMonth("2026-12"));
        Assert.Throws<ArgumentException>(() => configuration.ArchiveStorePathForMonth("2026-13"));
        Assert.Throws<ArgumentException>(() => configuration.ArchiveStorePathForMonth("2026-2"));
    }

    [Fact]
    public void archive_shard_file_uses_json_v1_and_oversize_shard_is_unavailable()
    {
        using var provider = BuildProvider();
        var live = provider.GetRequiredService<MaterialShopPurchaseAttemptFileStore>();
        var resolver = provider.GetRequiredService<IMaterialShopPurchaseAttemptArchiveResolver>();
        var entry = provider.GetRequiredService<MaterialShopPurchaseAttemptLocalEntry>();
        live.Write(new MaterialShopPurchaseAttemptLedger(ImmutableArray.Create(new[]
        {
            Entry(1, "2026-12-27", 1, MaterialShopPurchaseAttemptPhase.Confirmed),
            Entry(2, "2026-12-28", 2, MaterialShopPurchaseAttemptPhase.Reserved)
        })));
        Assert.Equal(MaterialShopPurchaseAttemptArchiveCoordinator.ArchiveOutcome.Archived, entry.Archive("2026-12-28"));
        var text = System.IO.File.ReadAllText(_configuration.ArchiveStorePathForMonth("2026-12"), Encoding.UTF8);
        Assert.Contains("\"version\":1", text);
        Assert.Contains("\"attemptId\":1", text);
        // A shard over 1 MiB is treated as Invalid by the file store.
        System.IO.File.WriteAllText(_configuration.ArchiveStorePathForMonth("2026-11"), new string(' ', 1_048_577));
        Assert.Equal(MaterialShopPurchaseAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext("2026-12-28", 3, 100, 100, out var attemptId));
        Assert.Equal(0, attemptId);
    }
}
