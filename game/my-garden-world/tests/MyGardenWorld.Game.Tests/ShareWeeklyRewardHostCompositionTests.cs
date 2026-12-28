using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.ShareRewards;
using MyGardenWorld.Game.WeeklyRewards;
using MyGardenWorld.Host;
using Synvanta.Automation.Contracts.Decisions;

namespace MyGardenWorld.Host.Tests;

public sealed class ShareWeeklyRewardHostCompositionTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mgw-shareweekly-host-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Registration_resolves_all_stores_without_strategy()
    {
        var shareAttemptPath = Path.Combine(_directory, "share-attempt.json");
        var shareCooldownPath = Path.Combine(_directory, "share-cooldown.json");
        var weeklyCooldownPath = Path.Combine(_directory, "weekly-cooldown.json");
        var weeklyBudgetPath = Path.Combine(_directory, "weekly-budget.json");
        var configuration = new ShareWeeklyRewardHostConfiguration(shareAttemptPath, shareCooldownPath, weeklyCooldownPath, weeklyBudgetPath);
        var services = new ServiceCollection();
        Assert.Same(services, services.AddMyGardenWorldShareWeeklyReward(configuration));
        using var provider = services.BuildServiceProvider();
        Assert.Same(configuration, provider.GetRequiredService<ShareWeeklyRewardHostConfiguration>());
        Assert.Equal(Path.GetFullPath(shareAttemptPath), provider.GetRequiredService<ShareRewardAttemptFileStore>().FullPath);
        Assert.Equal(Path.GetFullPath(shareCooldownPath), provider.GetRequiredService<ShareRewardCultivationCooldownFileStore>().FullPath);
        Assert.Equal(Path.GetFullPath(weeklyCooldownPath), provider.GetRequiredService<WeeklyRewardActionCooldownFileStore>().FullPath);
        Assert.Equal(Path.GetFullPath(weeklyBudgetPath), provider.GetRequiredService<WeeklyRewardRoundBudgetFileStore>().FullPath);
        Assert.Equal(ShareRewardAttemptFileStatus.Missing, provider.GetRequiredService<ShareRewardAttemptFileStore>().Read().Status);
        Assert.Equal(ShareRewardCooldownFileStatus.Missing, provider.GetRequiredService<ShareRewardCultivationCooldownFileStore>().Read().Status);
        Assert.Equal(WeeklyRewardActionCooldownFileStatus.Missing, provider.GetRequiredService<WeeklyRewardActionCooldownFileStore>().Read().Status);
        Assert.Equal(WeeklyRewardRoundBudgetFileStatus.Missing, provider.GetRequiredService<WeeklyRewardRoundBudgetFileStore>().Read().Status);
        Assert.Empty(provider.GetServices<IStrategy>());
    }

    [Fact]
    public void Registration_rejects_null_or_blank_paths_without_adding_services()
    {
        var services = new ServiceCollection();
        Assert.Throws<ArgumentNullException>(() => ShareWeeklyRewardHostComposition.AddMyGardenWorldShareWeeklyReward(null!, new ShareWeeklyRewardHostConfiguration("a", "b", "c", "d")));
        Assert.Throws<ArgumentNullException>(() => services.AddMyGardenWorldShareWeeklyReward(null!));
        Assert.Throws<ArgumentException>(() => services.AddMyGardenWorldShareWeeklyReward(new ShareWeeklyRewardHostConfiguration("  ", "b", "c", "d")));
        Assert.Throws<ArgumentException>(() => services.AddMyGardenWorldShareWeeklyReward(new ShareWeeklyRewardHostConfiguration("a", "  ", "c", "d")));
        Assert.Throws<ArgumentException>(() => services.AddMyGardenWorldShareWeeklyReward(new ShareWeeklyRewardHostConfiguration("a", "b", "  ", "d")));
        Assert.Throws<ArgumentException>(() => services.AddMyGardenWorldShareWeeklyReward(new ShareWeeklyRewardHostConfiguration("a", "b", "c", "  ")));
        Assert.Empty(services);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

