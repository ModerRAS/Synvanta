using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.MaterialShop;

namespace MyGardenWorld.Host;

/// <summary>Explicit caller-supplied inputs for the local-only material-shop purchase attempt ledger.</summary>
public sealed record MaterialShopPurchaseAttemptHostConfiguration(string AttemptStorePath);

public static class MaterialShopPurchaseAttemptHostComposition
{
    /// <summary>
    /// Registers only the local attempt file store and configuration. Deliberately does not register IStrategy,
    /// an executor, transport or receipt sender: reservation, pending, confirmation, unknown lock and rejection
    /// stay local and no purchase request is ever dispatched.
    /// </summary>
    public static IServiceCollection AddMyGardenWorldMaterialShopPurchaseAttempt(this IServiceCollection services,
        MaterialShopPurchaseAttemptHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.AttemptStorePath))
            throw new ArgumentException("Attempt store path must not be empty.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(storage => new MaterialShopPurchaseAttemptFileStore(configuration.AttemptStorePath, storage), configuration.AttemptStorePath);
        return services;
    }
}