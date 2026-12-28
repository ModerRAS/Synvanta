using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.Cultivation;
using MyGardenWorld.Host;
using Synvanta.Automation.Contracts.Decisions;

namespace MyGardenWorld.Host.Tests;

public sealed class CultivationActivityHostCompositionTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mgw-cultivation-host-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Registration_resolves_both_stores_without_strategy()
    {
        var attemptPath = Path.Combine(_directory, "attempt.json");
        var cooldownPath = Path.Combine(_directory, "cooldown.json");
        var configuration = new CultivationActivityHostConfiguration(attemptPath, cooldownPath);
        var services = new ServiceCollection();
        Assert.Same(services, services.AddMyGardenWorldCultivationActivity(configuration));
        using var provider = services.BuildServiceProvider();
        Assert.Same(configuration, provider.GetRequiredService<CultivationActivityHostConfiguration>());
        var attemptStore = provider.GetRequiredService<CultivationAttemptFileStore>();
        var cooldownStore = provider.GetRequiredService<CultivationCooldownFileStore>();
        Assert.Equal(Path.GetFullPath(attemptPath), attemptStore.FullPath);
        Assert.Equal(Path.GetFullPath(cooldownPath), cooldownStore.FullPath);
        Assert.Equal(CultivationAttemptFileStatus.Missing, attemptStore.Read().Status);
        Assert.Equal(CultivationCooldownFileStatus.Missing, cooldownStore.Read().Status);
        Assert.Empty(provider.GetServices<IStrategy>());
    }

    [Fact]
    public void Registration_rejects_null_or_blank_paths_without_adding_services()
    {
        var services = new ServiceCollection();
        Assert.Throws<ArgumentNullException>(() => CultivationActivityHostComposition.AddMyGardenWorldCultivationActivity(null!, new CultivationActivityHostConfiguration("a", "b")));
        Assert.Throws<ArgumentNullException>(() => services.AddMyGardenWorldCultivationActivity(null!));
        Assert.Throws<ArgumentException>(() => services.AddMyGardenWorldCultivationActivity(new CultivationActivityHostConfiguration("  ", "b")));
        Assert.Throws<ArgumentException>(() => services.AddMyGardenWorldCultivationActivity(new CultivationActivityHostConfiguration("a", "  ")));
        Assert.Empty(services);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

