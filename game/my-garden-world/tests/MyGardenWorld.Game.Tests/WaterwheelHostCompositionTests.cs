using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.Waterwheel;
using MyGardenWorld.Host;
using Synvanta.Automation.Contracts.Decisions;

namespace MyGardenWorld.Host.Tests;

public sealed class WaterwheelHostCompositionTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mgw-waterwheel-host-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Registration_resolves_both_stores_without_strategy()
    {
        var failurePath = Path.Combine(_directory, "failure.json");
        var generationPath = Path.Combine(_directory, "generation.json");
        var configuration = new WaterwheelHostConfiguration(failurePath, generationPath);
        var services = new ServiceCollection();
        Assert.Same(services, services.AddMyGardenWorldWaterwheel(configuration));
        using var provider = services.BuildServiceProvider();
        Assert.Same(configuration, provider.GetRequiredService<WaterwheelHostConfiguration>());
        var failureStore = provider.GetRequiredService<WaterwheelBucketFailureStore>();
        var generationStore = provider.GetRequiredService<WaterwheelBucketGenerationFileStore>();
        Assert.Equal(Path.GetFullPath(failurePath), failureStore.FullPath);
        Assert.Equal(Path.GetFullPath(generationPath), generationStore.FullPath);
        Assert.Equal(WaterwheelBucketFailureFileStatus.Missing, failureStore.Read().Status);
        Assert.Equal(WaterwheelBucketGenerationFileStatus.Missing, generationStore.Read().Status);
        Assert.Empty(provider.GetServices<IStrategy>());
    }

    [Fact]
    public void Registration_rejects_null_or_blank_paths_without_adding_services()
    {
        var services = new ServiceCollection();
        Assert.Throws<ArgumentNullException>(() => WaterwheelHostComposition.AddMyGardenWorldWaterwheel(null!, new WaterwheelHostConfiguration("a", "b")));
        Assert.Throws<ArgumentNullException>(() => services.AddMyGardenWorldWaterwheel(null!));
        Assert.Throws<ArgumentException>(() => services.AddMyGardenWorldWaterwheel(new WaterwheelHostConfiguration("  ", "b")));
        Assert.Throws<ArgumentException>(() => services.AddMyGardenWorldWaterwheel(new WaterwheelHostConfiguration("a", "  ")));
        Assert.Empty(services);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

