using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.FlowerRack;
using MyGardenWorld.Host;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class FlowerRackGoldCollectAttemptHostCompositionTests
{
    [Fact]
    public void registers_configuration_live_store_resolver_and_local_entry_without_side_effects()
    {
        var dir = Path.Combine(Path.GetTempPath(), "flower-rack-gold-collect-" + Guid.NewGuid().ToString("N"));
        try
        {
            var services = new ServiceCollection();
            services.AddMyGardenWorldFlowerRackGoldCollectAttempt(new FlowerRackGoldCollectAttemptHostConfiguration(Path.Combine(dir, "flower-rack-gold-collect-attempt.json")));
            using var provider = services.BuildServiceProvider();
            Assert.NotNull(provider.GetService<FlowerRackGoldCollectAttemptHostConfiguration>());
            Assert.NotNull(provider.GetService<FlowerRackGoldCollectAttemptFileStore>());
            var resolver = provider.GetService<IFlowerRackGoldCollectAttemptArchiveResolver>();
            Assert.NotNull(resolver);
            Assert.Equal(Path.Combine(dir, "flower-rack-gold-collect-attempt-archive-2026-12.json"),
                FlowerRackGoldCollectAttemptHostConfiguration.ArchiveStorePathForMonth(Path.Combine(dir, "flower-rack-gold-collect-attempt.json"), "2026-12"));
            Assert.NotNull(provider.GetService<FlowerRackGoldCollectAttemptLocalEntry>());
            Assert.False(Directory.Exists(dir));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void blank_path_rejected() => Assert.Throws<ArgumentException>(() =>
        new ServiceCollection().AddMyGardenWorldFlowerRackGoldCollectAttempt(new FlowerRackGoldCollectAttemptHostConfiguration(" ")));
}
