using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.GardenLand;

namespace MyGardenWorld.Host;

/// <summary>Explicit caller-supplied inputs for the local-only garden-land harvest attempt ledger.</summary>
public sealed record GardenLandHarvestAttemptHostConfiguration(string AttemptStorePath);

public static class GardenLandHarvestAttemptHostComposition
{
    /// <summary>
    /// Registers only the local attempt file store and configuration. Deliberately does not register IStrategy,
    /// an executor, transport or receipt sender: reservation, pending, confirmation, unknown lock and rejection
    /// stay local and no harvest request is ever dispatched.
    /// </summary>
    public static IServiceCollection AddMyGardenWorldGardenLandHarvestAttempt(this IServiceCollection services,
        GardenLandHarvestAttemptHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.AttemptStorePath))
            throw new ArgumentException("Attempt store path must not be empty.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(storage => new GardenLandHarvestAttemptFileStore(configuration.AttemptStorePath, storage), configuration.AttemptStorePath);
        return services;
    }
}