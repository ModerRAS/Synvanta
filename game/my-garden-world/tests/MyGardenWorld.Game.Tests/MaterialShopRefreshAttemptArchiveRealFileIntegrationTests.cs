using System.Collections.Immutable;
using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.MaterialShop;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Host;
using MyGardenWorld.Rules.MaterialShop;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class MaterialShopRefreshAttemptArchiveRealFileIntegrationTests : IDisposable
{
    private readonly string _directory;
    private readonly string _livePath;

    public MaterialShopRefreshAttemptArchiveRealFileIntegrationTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "mgw-refresh-archive-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
        _livePath = Path.Combine(_directory, "refresh-attempts.json");
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private ServiceProvider BuildProvider()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IAtomicLedgerStorage, FileSystemLedgerStorage>();
        services.AddMaterialShopRefreshAttempt(_livePath);
        return services.BuildServiceProvider();
    }

    private static MaterialShopRefreshAttemptLedger SeedLedger(params MaterialShopRefreshAttemptEntry[] entries) => new(entries.ToImmutableArray());

    private static MaterialShopRefreshAttemptEntry Entry(string dayKey, int refreshNo, MaterialShopRefreshAttemptPhase phase, MaterialShopRefreshRejection? rejection = null, int cost = 0, long mrAfter = 1)
        => new(dayKey, refreshNo, cost, mrAfter, phase, rejection);

    [Fact]
    public void ArchiveCreatesMonthShardsAndKnownMonthKeysDiscoversThem()
    {
        using var provider = BuildProvider();
        var store = provider.GetRequiredService<MaterialShopRefreshAttemptFileStore>();
        Assert.True(store.TryWrite(SeedLedger(
            Entry("2025-12-20", 1, MaterialShopRefreshAttemptPhase.Confirmed),
            Entry("2026-01-15", 1, MaterialShopRefreshAttemptPhase.Confirmed),
            Entry("2026-01-16", 1, MaterialShopRefreshAttemptPhase.Reserved),
            Entry("2026-02-01", 1, MaterialShopRefreshAttemptPhase.Rejected, MaterialShopRefreshRejection.ServerRejected))));
        var localEntry = provider.GetRequiredService<MaterialShopRefreshAttemptLocalEntry>();
        Assert.Equal(MaterialShopRefreshAttemptArchiveCoordinator.ArchiveOutcome.Archived, localEntry.Archive("2026-02-01"));
        var resolver = provider.GetRequiredService<IMaterialShopRefreshAttemptArchiveResolver>();
        var expectedMonths = new[] { "2025-12", "2026-01" };
        Assert.Equal(expectedMonths, resolver.KnownMonthKeys().OrderBy(k => k, StringComparer.Ordinal).ToArray());
        var configuration = provider.GetRequiredService<MaterialShopRefreshAttemptHostConfiguration>();
        Assert.Equal(configuration.ArchiveStorePathForMonth("2026-01"), resolver.PathForMonth("2026-01"));
        Assert.True(File.Exists(resolver.PathForMonth("2025-12")));
        Assert.True(File.Exists(resolver.PathForMonth("2026-01")));
        Assert.True(store.TryRead(out var remaining) == MaterialShopRefreshAttemptFileStoreReadStatus.Ok);
        Assert.Equal(new[] { ("2026-01-16", 1), ("2026-02-01", 1) }, remaining.Entries.Select(e => (e.DayKey, e.RefreshNo)).ToArray());
        Assert.True(resolver.ForMonth("2026-01").TryRead(out var jan) == MaterialShopRefreshAttemptFileStoreReadStatus.Ok);
        Assert.Equal(new[] { ("2026-01-15", 1) }, jan.Entries.Select(e => (e.DayKey, e.RefreshNo)).ToArray());
    }

    [Fact]
    public void TryReserveCheckedRejectsArchivedKeyWithLiveUntouchedAndAcceptsNewKey()
    {
        using var provider = BuildProvider();
        var store = provider.GetRequiredService<MaterialShopRefreshAttemptFileStore>();
        Assert.True(store.TryWrite(SeedLedger(Entry("2026-01-15", 1, MaterialShopRefreshAttemptPhase.Confirmed))));
        var localEntry = provider.GetRequiredService<MaterialShopRefreshAttemptLocalEntry>();
        Assert.Equal(MaterialShopRefreshAttemptArchiveCoordinator.ArchiveOutcome.Archived, localEntry.Archive("2026-02-01"));
        var liveBefore = File.ReadAllText(_livePath);
        Assert.False(localEntry.TryReserveChecked("2026-01-15", 1, 0, 1, out var reason));
        Assert.Equal("material-shop-refresh-attempt-duplicate-refresh-day", reason);
        Assert.Equal(liveBefore, File.ReadAllText(_livePath));
        Assert.True(localEntry.TryReserveChecked("2026-02-01", 1, 4, 7, out _));
        Assert.True(store.TryRead(out var ledger) == MaterialShopRefreshAttemptFileStoreReadStatus.Ok);
        Assert.Equal(new[] { ("2026-02-01", 1) }, ledger.Entries.Select(e => (e.DayKey, e.RefreshNo)).ToArray());
    }

    [Fact]
    public void TryReserveCheckedUnavailableWhenShardCorruptOrBusy()
    {
        using var provider = BuildProvider();
        var resolver = provider.GetRequiredService<IMaterialShopRefreshAttemptArchiveResolver>();
        File.WriteAllText(resolver.PathForMonth("2026-01"), "{ corrupt");
        var localEntry = provider.GetRequiredService<MaterialShopRefreshAttemptLocalEntry>();
        Assert.False(localEntry.TryReserveChecked("2026-02-01", 1, 0, 1, out _));
        File.Delete(resolver.PathForMonth("2026-01"));
        Assert.True(resolver.ForMonth("2026-01").TryWrite(SeedLedger(Entry("2026-01-05", 1, MaterialShopRefreshAttemptPhase.Confirmed))));
        var shard = resolver.ForMonth("2026-01");
        Assert.True(shard.TryAcquireExclusiveLease(out var held));
        try { Assert.False(localEntry.TryReserveChecked("2026-02-01", 1, 0, 1, out _)); }
        finally { held.Dispose(); }
        Assert.True(localEntry.TryReserveChecked("2026-02-01", 1, 0, 1, out _));
    }

    [Fact]
    public void TryReserveCheckedWorksWithFull500EntryShard()
    {
        using var provider = BuildProvider();
        var resolver = provider.GetRequiredService<IMaterialShopRefreshAttemptArchiveResolver>();
        var builder = ImmutableArray.CreateBuilder<MaterialShopRefreshAttemptEntry>();
        for (var i = 1; i <= MaterialShopRefreshAttemptRules.MaxArchivedAttemptsPerMonth; i++)
            builder.Add(Entry("2026-01-01", i, MaterialShopRefreshAttemptPhase.Confirmed));
        Assert.True(resolver.ForMonth("2026-01").TryWrite(new MaterialShopRefreshAttemptLedger(builder.ToImmutable())));
        var localEntry = provider.GetRequiredService<MaterialShopRefreshAttemptLocalEntry>();
        Assert.False(localEntry.TryReserveChecked("2026-01-01", 1, 0, 1, out _));
        Assert.True(localEntry.TryReserveChecked("2026-01-01", MaterialShopRefreshAttemptRules.MaxArchivedAttemptsPerMonth + 1, 0, 1, out _));
    }
}