using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.BenefitBox;
using MyGardenWorld.Host;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class BenefitBoxDrawAttemptHostCompositionTests
{
    [Fact]
    public void registers_only_configuration_and_store_singleton()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "benefit-box-draw-attempts.json");
        var services = new ServiceCollection();
        services.AddMyGardenWorldBenefitBoxDrawAttempt(new BenefitBoxDrawAttemptHostConfiguration(path));
        using var provider = services.BuildServiceProvider();
        Assert.NotNull(provider.GetService<BenefitBoxDrawAttemptHostConfiguration>());
        Assert.NotNull(provider.GetService<BenefitBoxDrawAttemptFileStore>());
    }

    [Fact]
    public void rejects_blank_attempt_store_path() => Assert.Throws<ArgumentException>(() =>
        new ServiceCollection().AddMyGardenWorldBenefitBoxDrawAttempt(new BenefitBoxDrawAttemptHostConfiguration(" ")));

    [Theory]
    [InlineData("C:\\games\\my-garden-world\\ledgers\\benefit-box-draw-attempts.json")]
    [InlineData("ledgers\\nested\\benefit-box-draw-attempts.json")]
    public void archive_store_path_preserves_parent_directory(string attemptStorePath)
    {
        var expectedDirectory = Path.GetDirectoryName(Path.GetFullPath(attemptStorePath))!;
        var configuration = new BenefitBoxDrawAttemptHostConfiguration(attemptStorePath);

        Assert.Equal(Path.Combine(expectedDirectory, "benefit-box-draw-attempts-archive.json"), configuration.ArchiveStorePath);
        Assert.Equal(Path.Combine(expectedDirectory, "benefit-box-draw-attempts-archive-2026-12.json"),
            configuration.ArchiveStorePathForMonth("2026-12"));
    }

    [Fact]
    public void archive_store_path_for_month_rejects_malformed_month_key()
    {
        var configuration = new BenefitBoxDrawAttemptHostConfiguration(
            Path.Combine(Path.GetTempPath(), "benefit-box-draw-attempts.json"));
        Assert.Throws<ArgumentException>(() => configuration.ArchiveStorePathForMonth("2026-13"));
        Assert.Throws<ArgumentException>(() => configuration.ArchiveStorePathForMonth("2026/12"));
    }

    [Fact]
    public void registers_resolver_and_local_entry_with_configuration_archive_path()
    {
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "ledgers");
        var path = Path.Combine(dir, "benefit-box-draw-attempts.json");
        var services = new ServiceCollection();
        services.AddMyGardenWorldBenefitBoxDrawAttempt(new BenefitBoxDrawAttemptHostConfiguration(path));
        using var provider = services.BuildServiceProvider();

        var archiveStore = provider.GetService<BenefitBoxDrawAttemptArchiveFileStore>();
        Assert.NotNull(archiveStore);
        Assert.Equal(Path.GetFullPath(Path.Combine(dir, "benefit-box-draw-attempts-archive.json")), archiveStore!.FullPath);
        Assert.NotNull(provider.GetService<IBenefitBoxDrawAttemptArchiveResolver>());
        Assert.NotNull(provider.GetService<BenefitBoxDrawAttemptLocalEntry>());
    }

}
