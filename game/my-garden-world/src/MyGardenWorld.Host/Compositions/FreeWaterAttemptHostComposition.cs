using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.GardenWater;

namespace MyGardenWorld.Host;

/// <summary>Explicit caller-supplied inputs for the local-only free-water attempt ledger.</summary>
public sealed record FreeWaterAttemptHostConfiguration(string AttemptStorePath);

public static class FreeWaterAttemptHostComposition
{
    /// <summary>
    /// Registers only the local attempt file store and configuration. Deliberately does not register IStrategy,
    /// an executor, transport or receipt sender: reservation, pending, confirmation, unknown lock and rejection
    /// stay local and no free-water receive request is ever dispatched.
    /// </summary>
    public static IServiceCollection AddMyGardenWorldFreeWaterAttempt(this IServiceCollection services,
        FreeWaterAttemptHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.AttemptStorePath))
            throw new ArgumentException("Attempt store path must not be empty.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(storage => new FreeWaterAttemptFileStore(configuration.AttemptStorePath, storage), configuration.AttemptStorePath);
        return services;
    }
}
