using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.GardenWater;

namespace MyGardenWorld.Host;

/// <summary>Explicit caller-supplied inputs for the local-only waterwheel bucket attempt ledger.</summary>
public sealed record WaterwheelBucketAttemptHostConfiguration(string AttemptStorePath);

public static class WaterwheelBucketAttemptHostComposition
{
    /// <summary>
    /// Registers only the local attempt file store and configuration. Deliberately does not register IStrategy,
    /// an executor, transport or receipt sender: reservation, pending, confirmation, unknown lock and rejection
    /// stay local and no waterwheel receive request is ever dispatched.
    /// </summary>
    public static IServiceCollection AddMyGardenWorldWaterwheelBucketAttempt(this IServiceCollection services,
        WaterwheelBucketAttemptHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.AttemptStorePath))
            throw new ArgumentException("Attempt store path must not be empty.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(storage => new WaterwheelBucketAttemptFileStore(configuration.AttemptStorePath, storage), configuration.AttemptStorePath);
        return services;
    }
}
