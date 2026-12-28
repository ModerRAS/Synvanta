using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.ActivityRewards;
using MyGardenWorld.Game.Cultivation;
using MyGardenWorld.Game.Mail;
using MyGardenWorld.Game.PalaceOrders;
using MyGardenWorld.Game.Pearl;
using MyGardenWorld.Game.ResidentOrders;
using MyGardenWorld.Game.ShareRewards;
using MyGardenWorld.Game.SpecialOrders;
using MyGardenWorld.Game.VipTiming;
using MyGardenWorld.Host;
using MyGardenWorld.Rules.ActivityRewards;
using MyGardenWorld.Rules.Mail;
using Xunit;

namespace MyGardenWorld.Game.Tests;

/// <summary>
/// Paired Activity/Host and Attempt compositions register the same file store type. The second
/// registration with the same path must be a no-op resolving one instance; a different path is a
/// configuration conflict and must throw instead of shadowing the first store.
/// </summary>
public sealed class HostFileStoreRegistrationTests
{
    private static string PathFor(string name) => Path.Combine(Path.GetTempPath(), "mgw-host-store-" + name + ".json");

    [Fact]
    public void cultivation_pair_same_path_resolves_single_store()
    {
        var path = PathFor("cultivation");
        var services = new ServiceCollection();
        services.AddMyGardenWorldCultivationActivity(new CultivationActivityHostConfiguration(path, PathFor("cultivation-cooldown")));
        services.AddMyGardenWorldCultivationAttempt(new CultivationAttemptHostConfiguration(path));
        using var provider = services.BuildServiceProvider();
        var first = provider.GetRequiredService<CultivationAttemptFileStore>();
        var second = provider.GetRequiredService<CultivationAttemptFileStore>();
        Assert.Same(first, second);
        Assert.Equal(Path.GetFullPath(path), first.FullPath);
    }

    [Fact]
    public void cultivation_pair_different_paths_throw()
    {
        var services = new ServiceCollection();
        services.AddMyGardenWorldCultivationActivity(new CultivationActivityHostConfiguration(PathFor("cultivation-a"), PathFor("cultivation-cooldown")));
        Assert.Throws<InvalidOperationException>(() =>
            services.AddMyGardenWorldCultivationAttempt(new CultivationAttemptHostConfiguration(PathFor("cultivation-b"))));
    }

    [Fact]
    public void mail_pair_same_path_resolves_single_store()
    {
        var path = PathFor("mail");
        var services = new ServiceCollection();
        services.AddMyGardenWorldMailActivity(new MailActivityHostConfiguration(new MailClaimPreflightPolicy(true), path));
        services.AddMyGardenWorldMailAttempt(new MailAttemptHostConfiguration(path));
        using var provider = services.BuildServiceProvider();
        var first = provider.GetRequiredService<MailAttemptFileStore>();
        Assert.Same(first, provider.GetRequiredService<MailAttemptFileStore>());
        Assert.Equal(Path.GetFullPath(path), first.FullPath);
    }

    [Fact]
    public void mail_pair_different_paths_throw()
    {
        var services = new ServiceCollection();
        services.AddMyGardenWorldMailActivity(new MailActivityHostConfiguration(new MailClaimPreflightPolicy(true), PathFor("mail-a")));
        Assert.Throws<InvalidOperationException>(() =>
            services.AddMyGardenWorldMailAttempt(new MailAttemptHostConfiguration(PathFor("mail-b"))));
    }

    [Fact]
    public void main_task_reward_pair_same_path_resolves_single_store()
    {
        var path = PathFor("main-task");
        var services = new ServiceCollection();
        services.AddMyGardenWorldMainTaskReward(new MainTaskRewardHostConfiguration(path, PathFor("main-task-round")));
        services.AddMyGardenWorldMainTaskRewardAttempt(new MainTaskRewardAttemptHostConfiguration(path));
        using var provider = services.BuildServiceProvider();
        var first = provider.GetRequiredService<MainTaskRewardAttemptFileStore>();
        Assert.Same(first, provider.GetRequiredService<MainTaskRewardAttemptFileStore>());
        Assert.Equal(Path.GetFullPath(path), first.FullPath);
    }

    [Fact]
    public void main_task_reward_pair_different_paths_throw()
    {
        var services = new ServiceCollection();
        services.AddMyGardenWorldMainTaskReward(new MainTaskRewardHostConfiguration(PathFor("main-task-a"), PathFor("main-task-round")));
        Assert.Throws<InvalidOperationException>(() =>
            services.AddMyGardenWorldMainTaskRewardAttempt(new MainTaskRewardAttemptHostConfiguration(PathFor("main-task-b"))));
    }

    [Fact]
    public void month_flower_pair_same_path_resolves_single_store()
    {
        var path = PathFor("month-flower");
        var services = new ServiceCollection();
        services.AddMyGardenWorldMonthFlowerActivity(new MonthFlowerActivityHostConfiguration(path));
        services.AddMyGardenWorldMonthFlowerAttempt(new MonthFlowerAttemptHostConfiguration(path));
        using var provider = services.BuildServiceProvider();
        var first = provider.GetRequiredService<MonthFlowerAttemptFileStore>();
        Assert.Same(first, provider.GetRequiredService<MonthFlowerAttemptFileStore>());
        Assert.Equal(Path.GetFullPath(path), first.FullPath);
    }

    [Fact]
    public void month_flower_pair_different_paths_throw()
    {
        var services = new ServiceCollection();
        services.AddMyGardenWorldMonthFlowerActivity(new MonthFlowerActivityHostConfiguration(PathFor("month-flower-a")));
        Assert.Throws<InvalidOperationException>(() =>
            services.AddMyGardenWorldMonthFlowerAttempt(new MonthFlowerAttemptHostConfiguration(PathFor("month-flower-b"))));
    }

    [Fact]
    public void pearl_hire_pair_same_path_resolves_single_store()
    {
        var path = PathFor("pearl-hire");
        var services = new ServiceCollection();
        services.AddMyGardenWorldPearlHire(new PearlHireHostConfiguration(path));
        services.AddMyGardenWorldPearlHireAttempt(new PearlHireAttemptHostConfiguration(path));
        using var provider = services.BuildServiceProvider();
        var first = provider.GetRequiredService<PearlHireAttemptFileStore>();
        Assert.Same(first, provider.GetRequiredService<PearlHireAttemptFileStore>());
        Assert.Equal(Path.GetFullPath(path), first.FullPath);
    }

    [Fact]
    public void pearl_hire_pair_different_paths_throw()
    {
        var services = new ServiceCollection();
        services.AddMyGardenWorldPearlHire(new PearlHireHostConfiguration(PathFor("pearl-hire-a")));
        Assert.Throws<InvalidOperationException>(() =>
            services.AddMyGardenWorldPearlHireAttempt(new PearlHireAttemptHostConfiguration(PathFor("pearl-hire-b"))));
    }

    [Fact]
    public void resident_milestone_pair_same_path_resolves_single_store()
    {
        var path = PathFor("resident-milestone");
        var services = new ServiceCollection();
        services.AddMyGardenWorldResidentMilestone(new ResidentMilestoneHostConfiguration(path));
        services.AddMyGardenWorldResidentMilestoneAttempt(new ResidentMilestoneAttemptHostConfiguration(path));
        using var provider = services.BuildServiceProvider();
        var first = provider.GetRequiredService<ResidentMilestoneAttemptFileStore>();
        Assert.Same(first, provider.GetRequiredService<ResidentMilestoneAttemptFileStore>());
        Assert.Equal(Path.GetFullPath(path), first.FullPath);
    }

    [Fact]
    public void resident_milestone_pair_different_paths_throw()
    {
        var services = new ServiceCollection();
        services.AddMyGardenWorldResidentMilestone(new ResidentMilestoneHostConfiguration(PathFor("resident-milestone-a")));
        Assert.Throws<InvalidOperationException>(() =>
            services.AddMyGardenWorldResidentMilestoneAttempt(new ResidentMilestoneAttemptHostConfiguration(PathFor("resident-milestone-b"))));
    }

    [Fact]
    public void share_pair_same_path_resolves_single_store()
    {
        var path = PathFor("share");
        var services = new ServiceCollection();
        services.AddMyGardenWorldShareWeeklyReward(new ShareWeeklyRewardHostConfiguration(path, PathFor("share-cooldown"), PathFor("weekly-action"), PathFor("weekly-budget")));
        services.AddMyGardenWorldShareRewardAttempt(new ShareRewardAttemptHostConfiguration(path));
        using var provider = services.BuildServiceProvider();
        var first = provider.GetRequiredService<ShareRewardAttemptFileStore>();
        Assert.Same(first, provider.GetRequiredService<ShareRewardAttemptFileStore>());
        Assert.Equal(Path.GetFullPath(path), first.FullPath);
    }

    [Fact]
    public void share_pair_different_paths_throw()
    {
        var services = new ServiceCollection();
        services.AddMyGardenWorldShareWeeklyReward(new ShareWeeklyRewardHostConfiguration(PathFor("share-a"), PathFor("share-cooldown"), PathFor("weekly-action"), PathFor("weekly-budget")));
        Assert.Throws<InvalidOperationException>(() =>
            services.AddMyGardenWorldShareRewardAttempt(new ShareRewardAttemptHostConfiguration(PathFor("share-b"))));
    }

    [Fact]
    public void special_order_pair_same_path_resolves_single_store()
    {
        var path = PathFor("special-order");
        var services = new ServiceCollection();
        services.AddMyGardenWorldSpecialOrder(new SpecialOrderHostConfiguration(path, PathFor("video-cooldown"), PathFor("stock-freeze"), PathFor("reject-cooldown")));
        services.AddMyGardenWorldSpecialOrderHandinAttempt(new SpecialOrderHandinAttemptHostConfiguration(path));
        using var provider = services.BuildServiceProvider();
        var first = provider.GetRequiredService<SpecialOrderHandinAttemptFileStore>();
        Assert.Same(first, provider.GetRequiredService<SpecialOrderHandinAttemptFileStore>());
        Assert.Equal(Path.GetFullPath(path), first.FullPath);
    }

    [Fact]
    public void special_order_pair_different_paths_throw()
    {
        var services = new ServiceCollection();
        services.AddMyGardenWorldSpecialOrder(new SpecialOrderHostConfiguration(PathFor("special-order-a"), PathFor("video-cooldown"), PathFor("stock-freeze"), PathFor("reject-cooldown")));
        Assert.Throws<InvalidOperationException>(() =>
            services.AddMyGardenWorldSpecialOrderHandinAttempt(new SpecialOrderHandinAttemptHostConfiguration(PathFor("special-order-b"))));
    }

    [Fact]
    public void yzcall_pair_same_path_resolves_single_store()
    {
        var path = PathFor("yzcall");
        var services = new ServiceCollection();
        services.AddMyGardenWorldYzCallActivity(new YzCallActivityHostConfiguration(new YzCallDailyPolicy(true), path));
        services.AddMyGardenWorldYzCallAttempt(new YzCallAttemptHostConfiguration(path));
        using var provider = services.BuildServiceProvider();
        var first = provider.GetRequiredService<YzCallAttemptFileStore>();
        Assert.Same(first, provider.GetRequiredService<YzCallAttemptFileStore>());
        Assert.Equal(Path.GetFullPath(path), first.FullPath);
    }

    [Fact]
    public void yzcall_pair_different_paths_throw()
    {
        var services = new ServiceCollection();
        services.AddMyGardenWorldYzCallActivity(new YzCallActivityHostConfiguration(new YzCallDailyPolicy(true), PathFor("yzcall-a")));
        Assert.Throws<InvalidOperationException>(() =>
            services.AddMyGardenWorldYzCallAttempt(new YzCallAttemptHostConfiguration(PathFor("yzcall-b"))));
    }
}
