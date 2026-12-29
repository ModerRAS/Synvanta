using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Rules.MaterialShop;

namespace MyGardenWorld.Host;

public static class MaterialShopHostComposition
{
    /// <summary>
    /// Registers only the caller-supplied material shop cycle policy. Deliberately does not register IStrategy,
    /// an executor, transport or any write path: the cycle planner stays a read-only preflight and enter/buy/refresh
    /// are never dispatched.
    /// </summary>
    public static IServiceCollection AddMyGardenWorldMaterialShop(this IServiceCollection services,
        MaterialShopCyclePolicy policy)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(policy);
        services.AddSingleton(policy);
        return services;
    }
}
