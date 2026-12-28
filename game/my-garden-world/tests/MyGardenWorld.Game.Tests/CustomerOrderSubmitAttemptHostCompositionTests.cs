using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.CustomerOrders;
using MyGardenWorld.Host;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class CustomerOrderSubmitAttemptHostCompositionTests
{
    [Fact]
    public void registers_only_configuration_and_store_singleton()
    {
        var services = new ServiceCollection();
        services.AddMyGardenWorldCustomerOrderSubmitAttempt(new CustomerOrderSubmitAttemptHostConfiguration(Path.Combine(Path.GetTempPath(), "customer-order-submit-attempt.json")));
        using var provider = services.BuildServiceProvider();
        Assert.NotNull(provider.GetService<CustomerOrderSubmitAttemptHostConfiguration>());
        Assert.NotNull(provider.GetService<CustomerOrderSubmitAttemptFileStore>());
    }

    [Fact]
    public void blank_path_rejected() => Assert.Throws<ArgumentException>(() =>
        new ServiceCollection().AddMyGardenWorldCustomerOrderSubmitAttempt(new CustomerOrderSubmitAttemptHostConfiguration(" ")));
}
