using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.CustomerOrders;
using MyGardenWorld.Game.SpecialOrders;

namespace MyGardenWorld.Host;

/// <summary>Explicit caller-supplied inputs for the local-only special-order and customer-order stores.</summary>
public sealed record SpecialOrderHostConfiguration(
    string HandinAttemptStorePath,
    string VideoFailureCooldownStorePath,
    string StockFreezeStorePath,
    string CustomerOrderRejectCooldownStorePath);

public static class SpecialOrderHostComposition
{
    /// <summary>
    /// Registers only the local attempt, cooldown and freeze file stores and configuration. Deliberately does
    /// not register IStrategy, an executor, transport or any dispatcher: attempts are never dispatched and
    /// freezes never confirm a hand-in.
    /// </summary>
    public static IServiceCollection AddMyGardenWorldSpecialOrder(this IServiceCollection services,
        SpecialOrderHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.HandinAttemptStorePath)
            || string.IsNullOrWhiteSpace(configuration.VideoFailureCooldownStorePath)
            || string.IsNullOrWhiteSpace(configuration.StockFreezeStorePath)
            || string.IsNullOrWhiteSpace(configuration.CustomerOrderRejectCooldownStorePath))
            throw new ArgumentException("All store paths must not be empty.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(storage => new SpecialOrderHandinAttemptFileStore(configuration.HandinAttemptStorePath, storage), configuration.HandinAttemptStorePath);
        services.RegisterFileStoreOnce(storage => new SpecialOrderVideoFailureCooldownFileStore(configuration.VideoFailureCooldownStorePath, storage), configuration.VideoFailureCooldownStorePath);
        services.RegisterFileStoreOnce(storage => new SpecialOrderStockFreezeFileStore(configuration.StockFreezeStorePath, storage), configuration.StockFreezeStorePath);
        services.RegisterFileStoreOnce(storage => new CustomerOrderRejectCooldownFileStore(configuration.CustomerOrderRejectCooldownStorePath, storage), configuration.CustomerOrderRejectCooldownStorePath);
        return services;
    }
}

