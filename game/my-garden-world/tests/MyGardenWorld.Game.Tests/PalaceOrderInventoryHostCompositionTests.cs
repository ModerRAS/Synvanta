using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.PalaceOrders;
using MyGardenWorld.Host;
using Synvanta.Automation.Contracts.Decisions;

namespace MyGardenWorld.Host.Tests;

public sealed class PalaceOrderInventoryHostCompositionTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mgw-palace-order-host-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Registration_resolves_both_stores_without_strategy()
    {
        var reservationPath = Path.Combine(_directory, "reservation.json");
        var shortagePath = Path.Combine(_directory, "shortage.json");
        var configuration = new PalaceOrderInventoryHostConfiguration(reservationPath, shortagePath);
        var services = new ServiceCollection();
        Assert.Same(services, services.AddMyGardenWorldPalaceOrderInventory(configuration));
        using var provider = services.BuildServiceProvider();
        Assert.Same(configuration, provider.GetRequiredService<PalaceOrderInventoryHostConfiguration>());
        var reservationStore = provider.GetRequiredService<PalaceOrderReservationFileStore>();
        var shortageStore = provider.GetRequiredService<PalaceOrderShortageFileStore>();
        Assert.Equal(Path.GetFullPath(reservationPath), reservationStore.FullPath);
        Assert.Equal(Path.GetFullPath(shortagePath), shortageStore.FullPath);
        Assert.Equal(PalaceOrderReservationFileStatus.Missing, reservationStore.Read().Status);
        Assert.Equal(PalaceOrderShortageFileStatus.Missing, shortageStore.Read().Status);
        Assert.Empty(provider.GetServices<IStrategy>());
    }

    [Fact]
    public void Registration_rejects_null_or_blank_paths_without_adding_services()
    {
        var services = new ServiceCollection();
        Assert.Throws<ArgumentNullException>(() => PalaceOrderInventoryHostComposition.AddMyGardenWorldPalaceOrderInventory(null!, new PalaceOrderInventoryHostConfiguration("a", "b")));
        Assert.Throws<ArgumentNullException>(() => services.AddMyGardenWorldPalaceOrderInventory(null!));
        Assert.Throws<ArgumentException>(() => services.AddMyGardenWorldPalaceOrderInventory(new PalaceOrderInventoryHostConfiguration("  ", "b")));
        Assert.Throws<ArgumentException>(() => services.AddMyGardenWorldPalaceOrderInventory(new PalaceOrderInventoryHostConfiguration("a", "  ")));
        Assert.Empty(services);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
