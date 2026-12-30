using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.ResidentOrders;
using MyGardenWorld.Host;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class ResidentOrderSubmitAttemptHostCompositionTests
{
    [Fact]
    public void registers_only_configuration_and_store_singleton()
    {
        var services = new ServiceCollection();
        services.AddMyGardenWorldResidentOrderSubmitAttempt(new ResidentOrderSubmitAttemptHostConfiguration(Path.Combine(Path.GetTempPath(), "resident-order-submit-attempt.json")));
        using var provider = services.BuildServiceProvider();
        Assert.NotNull(provider.GetService<ResidentOrderSubmitAttemptHostConfiguration>());
        Assert.NotNull(provider.GetService<ResidentOrderSubmitAttemptFileStore>());
    }

    [Fact]
    public void blank_path_rejected() => Assert.Throws<ArgumentException>(() =>
        new ServiceCollection().AddMyGardenWorldResidentOrderSubmitAttempt(new ResidentOrderSubmitAttemptHostConfiguration(" ")));

    [Theory]
    [InlineData("C:\\games\\my-garden-world\\ledgers\\resident-order-submit-attempts.json")]
    [InlineData("ledgers\\nested\\resident-order-submit-attempts.json")]
    public void archive_store_path_for_month_preserves_parent_directory(string attemptStorePath)
    {
        var expectedDirectory = Path.GetDirectoryName(Path.GetFullPath(attemptStorePath))!;
        var configuration = new ResidentOrderSubmitAttemptHostConfiguration(attemptStorePath);
        Assert.Equal(Path.Combine(expectedDirectory, "resident-order-submit-attempts-archive-2026-12.json"),
            configuration.ArchiveStorePathForMonth("2026-12"));
    }

    [Fact]
    public void archive_store_path_for_month_rejects_malformed_month_key()
    {
        var configuration = new ResidentOrderSubmitAttemptHostConfiguration(
            Path.Combine(Path.GetTempPath(), "resident-order-submit-attempts.json"));
        Assert.Throws<ArgumentException>(() => configuration.ArchiveStorePathForMonth("2026-13"));
        Assert.Throws<ArgumentException>(() => configuration.ArchiveStorePathForMonth("2026/12"));
        Assert.Throws<ArgumentException>(() => configuration.ArchiveStorePathForMonth("2026-2"));
    }

    [Fact]
    public void registers_resolver_and_local_entry_without_creating_files()
    {
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "ledgers");
        var path = Path.Combine(dir, "resident-order-submit-attempts.json");
        var services = new ServiceCollection();
        services.AddMyGardenWorldResidentOrderSubmitAttempt(new ResidentOrderSubmitAttemptHostConfiguration(path));
        using var provider = services.BuildServiceProvider();
        Assert.NotNull(provider.GetService<IResidentOrderSubmitAttemptArchiveResolver>());
        Assert.NotNull(provider.GetService<ResidentOrderSubmitAttemptLocalEntry>());
        Assert.False(Directory.Exists(dir));
    }
}