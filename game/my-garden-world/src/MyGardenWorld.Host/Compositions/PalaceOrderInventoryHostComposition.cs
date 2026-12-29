using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.PalaceOrders;

namespace MyGardenWorld.Host;

/// <summary>Explicit caller-supplied inputs for the local-only palace order reservation and shortage stores.</summary>
public sealed record PalaceOrderInventoryHostConfiguration(string ReservationStorePath, string ShortageStorePath);

public static class PalaceOrderInventoryHostComposition
{
    /// <summary>
    /// Registers only the local reservation and shortage file stores and configuration. Deliberately does
    /// not register IStrategy, an executor, transport or any dispatcher: no order is submitted and no
    /// hand-in is confirmed.
    /// </summary>
    public static IServiceCollection AddMyGardenWorldPalaceOrderInventory(this IServiceCollection services,
        PalaceOrderInventoryHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.ReservationStorePath) || string.IsNullOrWhiteSpace(configuration.ShortageStorePath))
            throw new ArgumentException("Reservation and shortage store paths must not be empty.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(() => new PalaceOrderReservationFileStore(configuration.ReservationStorePath), configuration.ReservationStorePath);
        services.RegisterFileStoreOnce(() => new PalaceOrderShortageFileStore(configuration.ShortageStorePath), configuration.ShortageStorePath);
        return services;
    }
}
