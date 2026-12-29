using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.PalaceOrders;

namespace MyGardenWorld.Host;

/// <summary>Explicit caller-supplied inputs for the local-only main-task reward attempt ledger.</summary>
public sealed record MainTaskRewardAttemptHostConfiguration(string AttemptStorePath);

public static class MainTaskRewardAttemptHostComposition
{
    /// <summary>
    /// Registers only the local attempt file store and configuration. Deliberately does not register IStrategy,
    /// an executor, transport or receipt sender: reservation, pending, confirmation, unknown lock and rejection
    /// stay local and no main-task reward request is ever dispatched.
    /// </summary>
    public static IServiceCollection AddMyGardenWorldMainTaskRewardAttempt(this IServiceCollection services,
        MainTaskRewardAttemptHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.AttemptStorePath))
            throw new ArgumentException("Attempt store path must not be empty.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(storage => new MainTaskRewardAttemptFileStore(configuration.AttemptStorePath, storage), configuration.AttemptStorePath);
        return services;
    }
}