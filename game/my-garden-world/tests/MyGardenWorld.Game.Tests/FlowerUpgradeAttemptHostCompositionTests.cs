using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.FlowerUpgrade;
using MyGardenWorld.Host;
using MyGardenWorld.Rules.FlowerUpgrade;
using Synvanta.Automation.Contracts.Decisions;

namespace MyGardenWorld.Host.Tests;

public sealed class FlowerUpgradeAttemptHostCompositionTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mgw-flower-attempt-host-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Registration_resolves_store_without_strategy_and_attempt_starts_missing()
    {
        var path = Path.Combine(_directory, "attempt.json");
        var configuration = new FlowerUpgradeAttemptHostConfiguration(path);
        var services = new ServiceCollection();
        Assert.Same(services, services.AddMyGardenWorldFlowerUpgradeAttempt(configuration));
        using var provider = services.BuildServiceProvider();
        Assert.Same(configuration, provider.GetRequiredService<FlowerUpgradeAttemptHostConfiguration>());
        var store = provider.GetRequiredService<FlowerUpgradeAttemptFileStore>();
        Assert.Equal(Path.GetFullPath(path), store.FullPath);
        var read = store.Read();
        Assert.Equal(FlowerUpgradeAttemptFileStatus.Missing, read.Status);
        Assert.Null(read.Attempt);
        Assert.Empty(provider.GetServices<IStrategy>());
    }

    [Fact]
    public void Registration_rejects_null_or_blank_path_without_adding_services()
    {
        var services = new ServiceCollection();
        Assert.Throws<ArgumentNullException>(() => FlowerUpgradeAttemptHostComposition.AddMyGardenWorldFlowerUpgradeAttempt(null!, new FlowerUpgradeAttemptHostConfiguration("x")));
        Assert.Throws<ArgumentNullException>(() => services.AddMyGardenWorldFlowerUpgradeAttempt(null!));
        Assert.Throws<ArgumentException>(() => services.AddMyGardenWorldFlowerUpgradeAttempt(new FlowerUpgradeAttemptHostConfiguration("  ")));
        Assert.Empty(services);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

