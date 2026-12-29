using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.FlowerRack;

namespace MyGardenWorld.Host;

/// <summary>Explicit caller-supplied inputs for the local-only flower-rack make attempt ledger.</summary>
public sealed record FlowerRackMakeAttemptHostConfiguration(string AttemptStorePath);

public static class FlowerRackMakeAttemptHostComposition
{
    /// <summary>
    /// Registers only the local attempt file store and configuration. Deliberately does not register IStrategy,
    /// an executor, transport or receipt sender: reservation, pending, confirmation, unknown lock and rejection
    /// stay local and no make request is ever dispatched.
    /// </summary>
    public static IServiceCollection AddMyGardenWorldFlowerRackMakeAttempt(this IServiceCollection services,
        FlowerRackMakeAttemptHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.AttemptStorePath))
            throw new ArgumentException("Attempt store path must not be empty.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(storage => new FlowerRackMakeAttemptFileStore(configuration.AttemptStorePath, storage), configuration.AttemptStorePath);
        return services;
    }
}