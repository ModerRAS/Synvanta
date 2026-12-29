using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.ActivityRewards;

namespace MyGardenWorld.Host;

/// <summary>Explicit caller-supplied inputs for the local-only yz call attempt ledger.</summary>
public sealed record YzCallAttemptHostConfiguration(string AttemptStorePath);

public static class YzCallAttemptHostComposition
{
    /// <summary>
    /// Registers only the local attempt file store and configuration. Deliberately does not register IStrategy,
    /// an executor, transport or receipt sender: reservation, pending, confirmation, unknown lock and rejection
    /// stay local and no yz call request is ever dispatched.
    /// </summary>
    public static IServiceCollection AddMyGardenWorldYzCallAttempt(this IServiceCollection services,
        YzCallAttemptHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.AttemptStorePath))
            throw new ArgumentException("Attempt store path must not be empty.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(storage => new YzCallAttemptFileStore(configuration.AttemptStorePath, storage), configuration.AttemptStorePath);
        return services;
    }
}