using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.GardenLand;

namespace MyGardenWorld.Host;

/// <summary>Explicit caller-supplied inputs for the local-only garden-land action attempt ledger.</summary>
public sealed record GardenLandActionAttemptHostConfiguration(string AttemptStorePath);

public static class GardenLandActionAttemptHostComposition
{
    /// <summary>
    /// Registers only the local attempt file store and configuration. Deliberately does not register IStrategy,
    /// an executor, transport or receipt sender: reservation, pending, confirmation, unknown lock and rejection
    /// stay local and no water/plant/speedup request is ever dispatched.
    /// </summary>
    public static IServiceCollection AddMyGardenWorldGardenLandActionAttempt(this IServiceCollection services,
        GardenLandActionAttemptHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.AttemptStorePath))
            throw new ArgumentException("Attempt store path must not be empty.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(storage => new GardenLandActionAttemptFileStore(configuration.AttemptStorePath, storage), configuration.AttemptStorePath);
        return services;
    }
}