using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.MaterialShop;

namespace MyGardenWorld.Host;

/// <summary>Registers only the material-shop refresh attempt ledger store and coordinator; no executor, transport, or dispatch is registered.</summary>
public static class MaterialShopRefreshAttemptHostComposition
{
    public static IServiceCollection AddMaterialShopRefreshAttempt(this IServiceCollection services, string ledgerPath)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (string.IsNullOrWhiteSpace(ledgerPath)) throw new ArgumentException("Ledger path must not be blank.", nameof(ledgerPath));
        services.RegisterFileStoreOnce(storage => new MaterialShopRefreshAttemptFileStore(ledgerPath, storage), ledgerPath);
        if (!services.Any(d => d.ServiceType == typeof(MaterialShopRefreshAttemptCoordinator)))
            services.AddSingleton(sp => new MaterialShopRefreshAttemptCoordinator(sp.GetRequiredService<MaterialShopRefreshAttemptFileStore>()));
        return services;
    }
}
