using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.ExperienceGuard;
using MyGardenWorld.Host;
using Synvanta.Automation.Contracts.Decisions;

namespace MyGardenWorld.Host.Tests;

public sealed class ExperienceGuardFollowStateHostCompositionTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mgw-experience-guard-host-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Registration_resolves_store_without_strategy()
    {
        var path = Path.Combine(_directory, "follow.json");
        var configuration = new ExperienceGuardFollowStateHostConfiguration(path);
        var services = new ServiceCollection();
        Assert.Same(services, services.AddMyGardenWorldExperienceGuardFollowState(configuration));
        using var provider = services.BuildServiceProvider();
        Assert.Same(configuration, provider.GetRequiredService<ExperienceGuardFollowStateHostConfiguration>());
        var store = provider.GetRequiredService<ExperienceGuardFollowStateStore>();
        Assert.Equal(Path.GetFullPath(path), store.FullPath);
        Assert.Equal(ExperienceGuardFollowStateFileStatus.Missing, store.Read().Status);
        Assert.Empty(provider.GetServices<IStrategy>());
    }

    [Fact]
    public void Registration_rejects_null_or_blank_paths_without_adding_services()
    {
        var services = new ServiceCollection();
        Assert.Throws<ArgumentNullException>(() => ExperienceGuardFollowStateHostComposition.AddMyGardenWorldExperienceGuardFollowState(null!, new ExperienceGuardFollowStateHostConfiguration("a")));
        Assert.Throws<ArgumentNullException>(() => services.AddMyGardenWorldExperienceGuardFollowState(null!));
        Assert.Throws<ArgumentException>(() => services.AddMyGardenWorldExperienceGuardFollowState(new ExperienceGuardFollowStateHostConfiguration("  ")));
        Assert.Empty(services);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
