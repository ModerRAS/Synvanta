using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Game.ResidentOrders;
using MyGardenWorld.Host;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class ResidentMilestoneAttemptHostCompositionTests
{
    [Fact]
    public void registers_only_configuration_and_store_singleton()
    {
        var services = new ServiceCollection();
        services.AddMyGardenWorldResidentMilestoneAttempt(new ResidentMilestoneAttemptHostConfiguration(Path.Combine(Path.GetTempPath(), "resident-milestone-attempt.json")));
        using var provider = services.BuildServiceProvider();
        Assert.NotNull(provider.GetService<ResidentMilestoneAttemptHostConfiguration>());
        Assert.NotNull(provider.GetService<ResidentMilestoneAttemptFileStore>());
    }

    [Fact]
    public void blank_path_rejected() => Assert.Throws<ArgumentException>(() =>
        new ServiceCollection().AddMyGardenWorldResidentMilestoneAttempt(new ResidentMilestoneAttemptHostConfiguration(" ")));

    [Fact]
    public void registers_archive_resolver_and_local_entry_without_side_effects()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "attempts.json");
        var services = new ServiceCollection();
        services.AddSingleton<IAtomicLedgerStorage, FileSystemLedgerStorage>();
        services.AddMyGardenWorldResidentMilestoneAttempt(new ResidentMilestoneAttemptHostConfiguration(path));
        using var provider = services.BuildServiceProvider();
        Assert.NotNull(provider.GetService<IResidentMilestoneAttemptArchiveResolver>());
        Assert.NotNull(provider.GetService<ResidentMilestoneAttemptLocalEntry>());
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void archive_store_path_for_month_keeps_parent_and_extension()
    {
        var live = Path.Combine("ledgers", "attempts.json");
        Assert.Equal(Path.Combine("ledgers", "attempts-archive-2026-12.json"),
            new ResidentMilestoneAttemptHostConfiguration(live).ArchiveStorePathForMonth("2026-12"));
    }

    [Fact]
    public void archive_store_path_for_month_rejects_invalid_month() =>
        Assert.Throws<ArgumentException>(() => new ResidentMilestoneAttemptHostConfiguration("attempts.json").ArchiveStorePathForMonth("2026-13"));
}
