using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.Pearl;
using MyGardenWorld.Host;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class PearlHireHostCompositionTests
{
    [Fact]
    public void Composition_registers_only_configuration_and_attempt_store()
    {
        var path = Path.Combine(Path.GetTempPath(), "pearl-hire-host-" + Guid.NewGuid().ToString("N") + ".json");
        var services = new ServiceCollection();
        services.AddMyGardenWorldPearlHire(new PearlHireHostConfiguration(path));
        using var provider = services.BuildServiceProvider();
        Assert.NotNull(provider.GetService<PearlHireAttemptFileStore>());
        Assert.NotNull(provider.GetService<PearlHireHostConfiguration>());
    }

    [Fact]
    public void Composition_rejects_a_blank_attempt_store_path()
    {
        Assert.Throws<ArgumentException>(() => new ServiceCollection().AddMyGardenWorldPearlHire(new PearlHireHostConfiguration("  ")));
    }
}