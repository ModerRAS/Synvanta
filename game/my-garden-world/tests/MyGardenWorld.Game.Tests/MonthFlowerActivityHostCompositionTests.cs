using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.VipTiming;
using MyGardenWorld.Host;
using Synvanta.Automation.Contracts.Decisions;

namespace MyGardenWorld.Host.Tests;

public sealed class MonthFlowerActivityHostCompositionTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mgw-monthflower-host-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Registration_resolves_store_without_strategy()
    {
        var attemptPath = Path.Combine(_directory, "attempt.json");
        var configuration = new MonthFlowerActivityHostConfiguration(attemptPath);
        var services = new ServiceCollection();
        Assert.Same(services, services.AddMyGardenWorldMonthFlowerActivity(configuration));
        using var provider = services.BuildServiceProvider();
        Assert.Same(configuration, provider.GetRequiredService<MonthFlowerActivityHostConfiguration>());
        var store = provider.GetRequiredService<MonthFlowerAttemptFileStore>();
        Assert.Equal(Path.GetFullPath(attemptPath), store.FullPath);
        Assert.Equal(MonthFlowerAttemptFileStatus.Missing, store.Read().Status);
        Assert.Empty(provider.GetServices<IStrategy>());
    }

    [Fact]
    public void Registration_rejects_null_or_blank_path_without_adding_services()
    {
        var services = new ServiceCollection();
        Assert.Throws<ArgumentNullException>(() => MonthFlowerActivityHostComposition.AddMyGardenWorldMonthFlowerActivity(null!, new MonthFlowerActivityHostConfiguration("a")));
        Assert.Throws<ArgumentNullException>(() => services.AddMyGardenWorldMonthFlowerActivity(null!));
        Assert.Throws<ArgumentException>(() => services.AddMyGardenWorldMonthFlowerActivity(new MonthFlowerActivityHostConfiguration("  ")));
        Assert.Empty(services);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

