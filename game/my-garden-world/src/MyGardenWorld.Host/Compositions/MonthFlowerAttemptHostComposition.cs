using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.VipTiming;

namespace MyGardenWorld.Host;

/// <summary>Explicit caller-supplied inputs for the local-only month-flower attempt ledger.</summary>
public sealed record MonthFlowerAttemptHostConfiguration(string AttemptStorePath);

public static class MonthFlowerAttemptHostComposition
{
    /// <summary>
    /// Registers only the local attempt file store and configuration. Deliberately does not register IStrategy,
    /// an executor, transport or receipt sender: reservation, pending, confirmation, unknown lock and rejection
    /// stay local and no month-flower request is ever dispatched.
    /// </summary>
    public static IServiceCollection AddMyGardenWorldMonthFlowerAttempt(this IServiceCollection services,
        MonthFlowerAttemptHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.AttemptStorePath))
            throw new ArgumentException("Attempt store path must not be empty.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(storage => new MonthFlowerAttemptFileStore(configuration.AttemptStorePath, storage), configuration.AttemptStorePath);
        return services;
    }
}