using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.ResidentOrders;
using MyGardenWorld.Host;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class ResidentOrderSubmitAttemptHostCompositionTests
{
    [Fact]
    public void registers_only_configuration_and_store_singleton()
    {
        var services = new ServiceCollection();
        services.AddMyGardenWorldResidentOrderSubmitAttempt(new ResidentOrderSubmitAttemptHostConfiguration(Path.Combine(Path.GetTempPath(), "resident-order-submit-attempt.json")));
        using var provider = services.BuildServiceProvider();
        Assert.NotNull(provider.GetService<ResidentOrderSubmitAttemptHostConfiguration>());
        Assert.NotNull(provider.GetService<ResidentOrderSubmitAttemptFileStore>());
    }

    [Fact]
    public void blank_path_rejected() => Assert.Throws<ArgumentException>(() =>
        new ServiceCollection().AddMyGardenWorldResidentOrderSubmitAttempt(new ResidentOrderSubmitAttemptHostConfiguration(" ")));
}