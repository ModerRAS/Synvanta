using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.SpecialOrders;

namespace MyGardenWorld.Host;

/// <summary>Explicit caller-supplied inputs for the local-only special-order hand-in attempt ledger.</summary>
public sealed record SpecialOrderHandinAttemptHostConfiguration(string AttemptStorePath);

public static class SpecialOrderHandinAttemptHostComposition
{
    /// <summary>
    /// Registers only the local attempt file store and configuration. Deliberately does not register IStrategy,
    /// an executor, transport or receipt sender: reservation, pending, confirmation, unknown lock and rejection
    /// stay local and no hand-in request is ever dispatched.
    /// </summary>
    public static IServiceCollection AddMyGardenWorldSpecialOrderHandinAttempt(this IServiceCollection services,
        SpecialOrderHandinAttemptHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.AttemptStorePath))
            throw new ArgumentException("Attempt store path must not be empty.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(storage => new SpecialOrderHandinAttemptFileStore(configuration.AttemptStorePath, storage), configuration.AttemptStorePath);
        return services;
    }
}