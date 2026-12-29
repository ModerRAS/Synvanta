using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.FlowerRack;

namespace MyGardenWorld.Host;

/// <summary>Explicit caller-supplied inputs for the local-only flower-art first-share ledger.</summary>
public sealed record FlowerArtFirstShareHostConfiguration(string AttemptStorePath);

public static class FlowerArtFirstShareHostComposition
{
    /// <summary>
    /// Registers only the local attempt file store and configuration. Deliberately does not register IStrategy,
    /// an executor, transport or receipt sender: reservation, pending and confirmation stay local and the
    /// share is never dispatched.
    /// </summary>
    public static IServiceCollection AddMyGardenWorldFlowerArtFirstShare(this IServiceCollection services,
        FlowerArtFirstShareHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.AttemptStorePath))
            throw new ArgumentException("Attempt store path must not be empty.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(storage => new FlowerArtFirstShareFileStore(configuration.AttemptStorePath, storage), configuration.AttemptStorePath);
        return services;
    }
}