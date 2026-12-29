using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.Pearl;

namespace MyGardenWorld.Host;

/// <summary>Explicit caller-supplied inputs for the local-only pearl daily-free attempt ledger.</summary>
public sealed record PearlDailyFreeAttemptHostConfiguration(string AttemptStorePath);

public static class PearlDailyFreeAttemptHostComposition
{
    /// <summary>
    /// Registers only the local attempt file store and configuration. Deliberately does not register IStrategy,
    /// an executor, transport or receipt sender: reservation, pending, confirmation, unknown lock and rejection
    /// stay local and no daily-free claim request is ever dispatched.
    /// </summary>
    public static IServiceCollection AddMyGardenWorldPearlDailyFreeAttempt(this IServiceCollection services,
        PearlDailyFreeAttemptHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.AttemptStorePath))
            throw new ArgumentException("Attempt store path must not be empty.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(storage => new PearlDailyFreeAttemptFileStore(configuration.AttemptStorePath, storage), configuration.AttemptStorePath);
        return services;
    }
}
