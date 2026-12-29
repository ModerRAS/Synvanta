using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.ResidentOrders;

namespace MyGardenWorld.Host;

/// <summary>Explicit caller-supplied inputs for the local-only resident-milestone attempt ledger.</summary>
public sealed record ResidentMilestoneAttemptHostConfiguration(string AttemptStorePath);

public static class ResidentMilestoneAttemptHostComposition
{
    /// <summary>
    /// Registers only the local attempt file store and configuration. Deliberately does not register IStrategy,
    /// an executor, transport or receipt sender: reservation, pending, confirmation and rejection stay local
    /// and no milestone claim request is ever dispatched.
    /// </summary>
    public static IServiceCollection AddMyGardenWorldResidentMilestoneAttempt(this IServiceCollection services,
        ResidentMilestoneAttemptHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.AttemptStorePath))
            throw new ArgumentException("Attempt store path must not be empty.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(storage => new ResidentMilestoneAttemptFileStore(configuration.AttemptStorePath, storage), configuration.AttemptStorePath);
        return services;
    }
}
