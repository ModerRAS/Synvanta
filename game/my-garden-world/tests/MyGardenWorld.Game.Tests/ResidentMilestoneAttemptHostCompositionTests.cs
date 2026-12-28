using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.ResidentOrders;
using MyGardenWorld.Host;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class ResidentMilestoneAttemptHostCompositionTests
{
    [Fact]
    public void registers_only_configuration_and_store_singleton()
    {
        var services = new ServiceCollection();
        services.AddMyGardenWorldResidentMilestoneAttempt(new ResidentMilestoneAttemptHostConfiguration(Path.Combine(Path.GetTempPath(), "resident-milestone-attempt.json")));
        using var provider = services.BuildServiceProvider();
        Assert.NotNull(provider.GetService<ResidentMilestoneAttemptHostConfiguration>());
        Assert.NotNull(provider.GetService<ResidentMilestoneAttemptFileStore>());
    }

    [Fact]
    public void blank_path_rejected() => Assert.Throws<ArgumentException>(() =>
        new ServiceCollection().AddMyGardenWorldResidentMilestoneAttempt(new ResidentMilestoneAttemptHostConfiguration(" ")));
}
