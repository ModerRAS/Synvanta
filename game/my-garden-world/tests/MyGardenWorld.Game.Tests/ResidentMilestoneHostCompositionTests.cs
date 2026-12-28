using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.ResidentOrders;
using MyGardenWorld.Host;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class ResidentMilestoneHostCompositionTests
{
    [Fact]
    public void registers_only_configuration_and_store()
    {
        var path = Path.Combine(Path.GetTempPath(), "mgw-host-" + Guid.NewGuid().ToString("N"), "attempts.json");
        var services = new ServiceCollection();
        services.AddMyGardenWorldResidentMilestone(new ResidentMilestoneHostConfiguration(path));
        using var provider = services.BuildServiceProvider();
        var config = provider.GetRequiredService<ResidentMilestoneHostConfiguration>();
        Assert.Equal(path, config.AttemptStorePath);
        Assert.NotNull(provider.GetRequiredService<ResidentMilestoneAttemptFileStore>());
    }

    [Fact]
    public void blank_path_rejected()
    {
        Assert.Throws<ArgumentException>(() => new ServiceCollection().AddMyGardenWorldResidentMilestone(new ResidentMilestoneHostConfiguration(" ")));
    }
}