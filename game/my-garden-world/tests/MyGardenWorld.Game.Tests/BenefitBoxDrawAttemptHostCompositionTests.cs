using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.BenefitBox;
using MyGardenWorld.Host;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class BenefitBoxDrawAttemptHostCompositionTests
{
    [Fact]
    public void registers_only_configuration_and_store_singleton()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "benefit-box-draw-attempts.json");
        var services = new ServiceCollection();
        services.AddMyGardenWorldBenefitBoxDrawAttempt(new BenefitBoxDrawAttemptHostConfiguration(path));
        using var provider = services.BuildServiceProvider();
        Assert.NotNull(provider.GetService<BenefitBoxDrawAttemptHostConfiguration>());
        Assert.NotNull(provider.GetService<BenefitBoxDrawAttemptFileStore>());
    }

    [Fact]
    public void rejects_blank_attempt_store_path() => Assert.Throws<ArgumentException>(() =>
        new ServiceCollection().AddMyGardenWorldBenefitBoxDrawAttempt(new BenefitBoxDrawAttemptHostConfiguration(" ")));
}
