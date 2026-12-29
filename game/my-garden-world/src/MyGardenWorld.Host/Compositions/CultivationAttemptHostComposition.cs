using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.Cultivation;

namespace MyGardenWorld.Host;

/// <summary>Explicit caller-supplied inputs for the local-only cultivation attempt ledger.</summary>
public sealed record CultivationAttemptHostConfiguration(string AttemptStorePath);

public static class CultivationAttemptHostComposition
{
    /// <summary>
    /// Registers only the local attempt file store and configuration. Deliberately does not register IStrategy,
    /// an executor, transport or receipt sender: reservation, pending, confirmation, unknown lock and rejection
    /// stay local and no cultivation request is ever dispatched.
    /// </summary>
    public static IServiceCollection AddMyGardenWorldCultivationAttempt(this IServiceCollection services,
        CultivationAttemptHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.AttemptStorePath))
            throw new ArgumentException("Attempt store path must not be empty.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(storage => new CultivationAttemptFileStore(configuration.AttemptStorePath, storage), configuration.AttemptStorePath);
        return services;
    }
}