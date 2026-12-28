using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.CustomerOrders;
using MyGardenWorld.Game.SpecialOrders;
using MyGardenWorld.Host;
using Synvanta.Automation.Contracts.Decisions;

namespace MyGardenWorld.Host.Tests;

public sealed class SpecialOrderHostCompositionTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mgw-specialorder-host-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Registration_resolves_all_stores_without_strategy()
    {
        var handinPath = Path.Combine(_directory, "handin.json");
        var videoPath = Path.Combine(_directory, "video.json");
        var freezePath = Path.Combine(_directory, "freeze.json");
        var rejectPath = Path.Combine(_directory, "reject.json");
        var configuration = new SpecialOrderHostConfiguration(handinPath, videoPath, freezePath, rejectPath);
        var services = new ServiceCollection();
        Assert.Same(services, services.AddMyGardenWorldSpecialOrder(configuration));
        using var provider = services.BuildServiceProvider();
        Assert.Same(configuration, provider.GetRequiredService<SpecialOrderHostConfiguration>());
        Assert.Equal(Path.GetFullPath(handinPath), provider.GetRequiredService<SpecialOrderHandinAttemptFileStore>().FullPath);
        Assert.Equal(Path.GetFullPath(videoPath), provider.GetRequiredService<SpecialOrderVideoFailureCooldownFileStore>().FullPath);
        Assert.Equal(Path.GetFullPath(freezePath), provider.GetRequiredService<SpecialOrderStockFreezeFileStore>().FullPath);
        Assert.Equal(Path.GetFullPath(rejectPath), provider.GetRequiredService<CustomerOrderRejectCooldownFileStore>().FullPath);
        Assert.Equal(SpecialOrderHandinAttemptFileStatus.Missing, provider.GetRequiredService<SpecialOrderHandinAttemptFileStore>().Read().Status);
        Assert.Equal(SpecialOrderVideoFailureCooldownFileStatus.Missing, provider.GetRequiredService<SpecialOrderVideoFailureCooldownFileStore>().Read().Status);
        Assert.Equal(SpecialOrderStockFreezeFileStatus.Missing, provider.GetRequiredService<SpecialOrderStockFreezeFileStore>().Read().Status);
        Assert.Equal(CustomerOrderRejectCooldownFileStatus.Missing, provider.GetRequiredService<CustomerOrderRejectCooldownFileStore>().Read().Status);
        Assert.Empty(provider.GetServices<IStrategy>());
    }

    [Fact]
    public void Registration_rejects_null_or_blank_paths_without_adding_services()
    {
        var services = new ServiceCollection();
        Assert.Throws<ArgumentNullException>(() => SpecialOrderHostComposition.AddMyGardenWorldSpecialOrder(null!, new SpecialOrderHostConfiguration("a", "b", "c", "d")));
        Assert.Throws<ArgumentNullException>(() => services.AddMyGardenWorldSpecialOrder(null!));
        Assert.Throws<ArgumentException>(() => services.AddMyGardenWorldSpecialOrder(new SpecialOrderHostConfiguration("  ", "b", "c", "d")));
        Assert.Throws<ArgumentException>(() => services.AddMyGardenWorldSpecialOrder(new SpecialOrderHostConfiguration("a", "  ", "c", "d")));
        Assert.Throws<ArgumentException>(() => services.AddMyGardenWorldSpecialOrder(new SpecialOrderHostConfiguration("a", "b", "  ", "d")));
        Assert.Throws<ArgumentException>(() => services.AddMyGardenWorldSpecialOrder(new SpecialOrderHostConfiguration("a", "b", "c", "  ")));
        Assert.Empty(services);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

