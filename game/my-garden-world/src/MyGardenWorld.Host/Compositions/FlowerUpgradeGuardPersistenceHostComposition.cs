using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.FlowerUpgrade;

namespace MyGardenWorld.Host;

/// <summary>Explicit caller-supplied inputs for the local-only flower-upgrade guard ledger and cooldown stores.</summary>
public sealed record FlowerUpgradeGuardPersistenceHostConfiguration(string GuardLedgerStorePath, string GuardCooldownStorePath);

public static class FlowerUpgradeGuardPersistenceHostComposition
{
    /// <summary>
    /// Registers only the local guard ledger and cooldown file stores and configuration. Deliberately does
    /// not register IStrategy, an executor, transport or any dispatcher: no upgrade is sent and no
    /// rejection is recorded.
    /// </summary>
    public static IServiceCollection AddMyGardenWorldFlowerUpgradeGuardPersistence(this IServiceCollection services,
        FlowerUpgradeGuardPersistenceHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.GuardLedgerStorePath) || string.IsNullOrWhiteSpace(configuration.GuardCooldownStorePath))
            throw new ArgumentException("Guard ledger and cooldown store paths must not be empty.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(storage => new FlowerUpgradeGuardLedgerFileStore(configuration.GuardLedgerStorePath, storage), configuration.GuardLedgerStorePath);
        services.RegisterFileStoreOnce(storage => new FlowerUpgradeGuardCooldownFileStore(configuration.GuardCooldownStorePath, storage), configuration.GuardCooldownStorePath);
        return services;
    }
}
