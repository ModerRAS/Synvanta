using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.ResidentOrders;

namespace MyGardenWorld.Host;

/// <summary>Explicit caller-supplied inputs for the local-only resident-order submit attempt ledger.</summary>
public sealed record ResidentOrderSubmitAttemptHostConfiguration(string AttemptStorePath);

public static class ResidentOrderSubmitAttemptHostComposition
{
    /// <summary>
    /// Registers only the local attempt file store and configuration. Deliberately does not register IStrategy,
    /// an executor, transport or receipt sender: reservation, pending, confirmation, unknown lock and rejection
    /// stay local and no order submit request is ever dispatched.
    /// </summary>
    public static IServiceCollection AddMyGardenWorldResidentOrderSubmitAttempt(this IServiceCollection services,
        ResidentOrderSubmitAttemptHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.AttemptStorePath))
            throw new ArgumentException("Attempt store path must not be empty.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(storage => new ResidentOrderSubmitAttemptFileStore(configuration.AttemptStorePath, storage), configuration.AttemptStorePath);
        return services;
    }
}