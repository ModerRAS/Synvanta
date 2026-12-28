using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.FlowerUpgrade;
using MyGardenWorld.Host;
using Synvanta.Automation.Contracts.Decisions;

namespace MyGardenWorld.Host.Tests;

public sealed class FlowerUpgradeGuardPersistenceHostCompositionTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mgw-flower-guard-host-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Registration_resolves_both_stores_without_strategy()
    {
        var ledgerPath = Path.Combine(_directory, "ledger.json");
        var cooldownPath = Path.Combine(_directory, "cooldown.json");
        var configuration = new FlowerUpgradeGuardPersistenceHostConfiguration(ledgerPath, cooldownPath);
        var services = new ServiceCollection();
        Assert.Same(services, services.AddMyGardenWorldFlowerUpgradeGuardPersistence(configuration));
        using var provider = services.BuildServiceProvider();
        Assert.Same(configuration, provider.GetRequiredService<FlowerUpgradeGuardPersistenceHostConfiguration>());
        var ledgerStore = provider.GetRequiredService<FlowerUpgradeGuardLedgerFileStore>();
        var cooldownStore = provider.GetRequiredService<FlowerUpgradeGuardCooldownFileStore>();
        Assert.Equal(Path.GetFullPath(ledgerPath), ledgerStore.FullPath);
        Assert.Equal(Path.GetFullPath(cooldownPath), cooldownStore.FullPath);
        Assert.Equal(FlowerUpgradeLedgerFileStatus.Missing, ledgerStore.Read().Status);
        Assert.Equal(FlowerUpgradeCooldownFileStatus.Missing, cooldownStore.Read().Status);
        Assert.Empty(provider.GetServices<IStrategy>());
    }

    [Fact]
    public void Registration_rejects_null_or_blank_paths_without_adding_services()
    {
        var services = new ServiceCollection();
        Assert.Throws<ArgumentNullException>(() => FlowerUpgradeGuardPersistenceHostComposition.AddMyGardenWorldFlowerUpgradeGuardPersistence(null!, new FlowerUpgradeGuardPersistenceHostConfiguration("a", "b")));
        Assert.Throws<ArgumentNullException>(() => services.AddMyGardenWorldFlowerUpgradeGuardPersistence(null!));
        Assert.Throws<ArgumentException>(() => services.AddMyGardenWorldFlowerUpgradeGuardPersistence(new FlowerUpgradeGuardPersistenceHostConfiguration("  ", "b")));
        Assert.Throws<ArgumentException>(() => services.AddMyGardenWorldFlowerUpgradeGuardPersistence(new FlowerUpgradeGuardPersistenceHostConfiguration("a", "  ")));
        Assert.Empty(services);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
