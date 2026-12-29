using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.Waterwheel;

namespace MyGardenWorld.Host;

/// <summary>Explicit caller-supplied inputs for the local-only waterwheel bucket failure and generation stores.</summary>
public sealed record WaterwheelHostConfiguration(string BucketFailureStorePath, string BucketGenerationStorePath);

public static class WaterwheelHostComposition
{
    /// <summary>
    /// Registers only the local bucket failure and generation file stores and configuration. Deliberately does
    /// not register IStrategy, an executor, transport or any dispatcher: no bucket is claimed and no reward
    /// is selected.
    /// </summary>
    public static IServiceCollection AddMyGardenWorldWaterwheel(this IServiceCollection services,
        WaterwheelHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.BucketFailureStorePath) || string.IsNullOrWhiteSpace(configuration.BucketGenerationStorePath))
            throw new ArgumentException("Bucket failure and generation store paths must not be empty.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(storage => new WaterwheelBucketFailureStore(configuration.BucketFailureStorePath, storage), configuration.BucketFailureStorePath);
        services.RegisterFileStoreOnce(storage => new WaterwheelBucketGenerationFileStore(configuration.BucketGenerationStorePath, storage), configuration.BucketGenerationStorePath);
        return services;
    }
}

