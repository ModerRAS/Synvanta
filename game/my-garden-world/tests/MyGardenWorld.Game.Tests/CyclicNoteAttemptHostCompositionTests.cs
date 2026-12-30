using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Host;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class CyclicNoteAttemptHostCompositionTests
{
    [Fact]
    public void registers_configuration_store_resolver_and_local_entry()
    {
        var services = new ServiceCollection();
        services.AddMyGardenWorldCyclicNoteAttempt(new CyclicNoteAttemptHostConfiguration(Path.Combine(Path.GetTempPath(), "cyclic-note-attempt.json")));
        using var provider = services.BuildServiceProvider();
        Assert.NotNull(provider.GetService<CyclicNoteAttemptHostConfiguration>());
        Assert.NotNull(provider.GetService<CyclicNoteAttemptFileStore>());
        Assert.NotNull(provider.GetService<ICyclicNoteAttemptArchiveResolver>());
        Assert.NotNull(provider.GetService<CyclicNoteAttemptLocalEntry>());
    }

    [Fact]
    public void blank_path_rejected() => Assert.Throws<ArgumentException>(() =>
        new ServiceCollection().AddMyGardenWorldCyclicNoteAttempt(new CyclicNoteAttemptHostConfiguration(" ")));

    [Fact]
    public void ArchiveStorePathForPeriod_keeps_parent_and_extension_with_hex_stem()
    {
        var config = new CyclicNoteAttemptHostConfiguration(Path.Combine("data", "cyclic-note-attempt.json"));
        Assert.Equal(Path.Combine("data", "cyclic-note-attempt-archive-706572696f642d31.json"), config.ArchiveStorePathForPeriod("period-1"));
        Assert.Equal(Path.Combine("data", "cyclic-note-attempt-archive-506572696f642d31.json"), config.ArchiveStorePathForPeriod("Period-1"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public void ArchiveStorePathForPeriod_rejects_invalid_period_keys(string periodKey)
    {
        var config = new CyclicNoteAttemptHostConfiguration("cyclic-note-attempt.json");
        Assert.Throws<ArgumentException>(() => config.ArchiveStorePathForPeriod(periodKey));
    }

    [Fact]
    public void ArchiveStorePathForPeriod_rejects_null_period_key()
    {
        var config = new CyclicNoteAttemptHostConfiguration("cyclic-note-attempt.json");
        Assert.Throws<ArgumentException>(() => config.ArchiveStorePathForPeriod(null!));
    }

    [Fact]
    public void registration_creates_no_files_without_invocation()
    {
        var dir = Path.Combine(Path.GetTempPath(), "mgw-cyclic-note-archive-host-" + Guid.NewGuid().ToString("N"));
        try
        {
            var services = new ServiceCollection();
            var livePath = Path.Combine(dir, "cyclic-note-attempt.json");
            services.AddMyGardenWorldCyclicNoteAttempt(new CyclicNoteAttemptHostConfiguration(livePath));
            using var provider = services.BuildServiceProvider();
            Assert.NotNull(provider.GetService<CyclicNoteAttemptLocalEntry>());
            Assert.False(File.Exists(livePath));
            Assert.False(Directory.Exists(dir));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }
}
