using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.TeamOrders;

namespace MyGardenWorld.Host;

/// <summary>Explicit caller-supplied inputs for the local-only team-order paid-renew attempt ledger.</summary>
public sealed record TeamOrderPaidRenewAttemptHostConfiguration(string AttemptStorePath);

public static class TeamOrderPaidRenewAttemptHostComposition
{
    /// <summary>
    /// Registers only the local attempt file store and configuration. Deliberately does not register IStrategy,
    /// an executor, transport or receipt sender: reservation, pending, confirmation, unknown lock and rejection
    /// stay local and no paid-renew request is ever dispatched.
    /// </summary>
    public static IServiceCollection AddMyGardenWorldTeamOrderPaidRenewAttempt(this IServiceCollection services,
        TeamOrderPaidRenewAttemptHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.AttemptStorePath))
            throw new ArgumentException("Attempt store path must not be empty.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(storage => new TeamOrderPaidRenewAttemptFileStore(configuration.AttemptStorePath, storage), configuration.AttemptStorePath);
        return services;
    }
}