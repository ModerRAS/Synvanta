using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.TeamOrders;
using MyGardenWorld.Host;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class TeamOrderPaidRenewAttemptHostCompositionTests
{
    [Fact]
    public void registers_only_configuration_and_store_singleton()
    {
        var services = new ServiceCollection();
        services.AddMyGardenWorldTeamOrderPaidRenewAttempt(new TeamOrderPaidRenewAttemptHostConfiguration(Path.Combine(Path.GetTempPath(), "team-order-paid-renew-attempt.json")));
        using var provider = services.BuildServiceProvider();
        Assert.NotNull(provider.GetService<TeamOrderPaidRenewAttemptHostConfiguration>());
        Assert.NotNull(provider.GetService<TeamOrderPaidRenewAttemptFileStore>());
    }

    [Fact]
    public void blank_path_rejected() => Assert.Throws<ArgumentException>(() =>
        new ServiceCollection().AddMyGardenWorldTeamOrderPaidRenewAttempt(new TeamOrderPaidRenewAttemptHostConfiguration(" ")));
}