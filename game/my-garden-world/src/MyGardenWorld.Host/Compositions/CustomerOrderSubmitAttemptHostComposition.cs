using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.CustomerOrders;

namespace MyGardenWorld.Host;

/// <summary>Explicit caller-supplied inputs for the local-only customer-order submit attempt ledger.</summary>
public sealed record CustomerOrderSubmitAttemptHostConfiguration(string AttemptStorePath);

public static class CustomerOrderSubmitAttemptHostComposition
{
    /// <summary>
    /// Registers only the local attempt file store and configuration. Deliberately does not register IStrategy,
    /// an executor, transport or receipt sender: reservation, pending, confirmation, unknown lock and rejection
    /// stay local and no customer-order submit request is ever dispatched.
    /// </summary>
    public static IServiceCollection AddMyGardenWorldCustomerOrderSubmitAttempt(this IServiceCollection services,
        CustomerOrderSubmitAttemptHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.AttemptStorePath))
            throw new ArgumentException("Attempt store path must not be empty.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(storage => new CustomerOrderSubmitAttemptFileStore(configuration.AttemptStorePath, storage), configuration.AttemptStorePath);
        return services;
    }
}
