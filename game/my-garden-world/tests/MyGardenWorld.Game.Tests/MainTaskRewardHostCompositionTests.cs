using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.PalaceOrders;
using MyGardenWorld.Host;
using Synvanta.Automation.Contracts.Decisions;

namespace MyGardenWorld.Host.Tests;

public sealed class MainTaskRewardHostCompositionTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mgw-main-task-host-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Registration_resolves_both_stores_without_strategy()
    {
        var attemptPath = Path.Combine(_directory, "attempt.json");
        var roundPath = Path.Combine(_directory, "round.json");
        var configuration = new MainTaskRewardHostConfiguration(attemptPath, roundPath);
        var services = new ServiceCollection();
        Assert.Same(services, services.AddMyGardenWorldMainTaskReward(configuration));
        using var provider = services.BuildServiceProvider();
        Assert.Same(configuration, provider.GetRequiredService<MainTaskRewardHostConfiguration>());
        var attemptStore = provider.GetRequiredService<MainTaskRewardAttemptFileStore>();
        var roundStore = provider.GetRequiredService<MainTaskRewardRoundFileStore>();
        Assert.Equal(Path.GetFullPath(attemptPath), attemptStore.FullPath);
        Assert.Equal(Path.GetFullPath(roundPath), roundStore.FullPath);
        Assert.Equal(MainTaskAttemptLedgerFileStatus.Missing, attemptStore.Read().Status);
        Assert.Equal(MainTaskRewardRoundFileStatus.Missing, roundStore.Read().Status);
        Assert.Empty(provider.GetServices<IStrategy>());
    }

    [Fact]
    public void Registration_rejects_null_or_blank_paths_without_adding_services()
    {
        var services = new ServiceCollection();
        Assert.Throws<ArgumentNullException>(() => MainTaskRewardHostComposition.AddMyGardenWorldMainTaskReward(null!, new MainTaskRewardHostConfiguration("a", "b")));
        Assert.Throws<ArgumentNullException>(() => services.AddMyGardenWorldMainTaskReward(null!));
        Assert.Throws<ArgumentException>(() => services.AddMyGardenWorldMainTaskReward(new MainTaskRewardHostConfiguration("  ", "b")));
        Assert.Throws<ArgumentException>(() => services.AddMyGardenWorldMainTaskReward(new MainTaskRewardHostConfiguration("a", "  ")));
        Assert.Empty(services);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

