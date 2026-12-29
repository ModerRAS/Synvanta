using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.FlowerUpgrade;

namespace MyGardenWorld.Host;

/// <summary>Explicit caller-supplied inputs for the local-only flower upgrade attempt.</summary>
public sealed record FlowerUpgradeAttemptHostConfiguration(string AttemptStorePath);

public static class FlowerUpgradeAttemptHostComposition
{
    /// <summary>
    /// Registers only the local attempt file store and configuration. Deliberately does not register IStrategy,
    /// an executor, transport or any dispatcher: the attempt is never dispatched or self-confirmed.
    /// </summary>
    public static IServiceCollection AddMyGardenWorldFlowerUpgradeAttempt(this IServiceCollection services,
        FlowerUpgradeAttemptHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.AttemptStorePath))
            throw new ArgumentException("Attempt store path must not be empty.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(storage => new FlowerUpgradeAttemptFileStore(configuration.AttemptStorePath, storage), configuration.AttemptStorePath);
        return services;
    }
}

