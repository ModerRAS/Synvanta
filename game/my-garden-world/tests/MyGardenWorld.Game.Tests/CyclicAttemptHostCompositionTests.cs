using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Host;
using Synvanta.Automation.Contracts.Decisions;

namespace MyGardenWorld.Host.Tests;

public sealed class CyclicAttemptHostCompositionTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mgw-cyclic-attempt-host-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Registration_resolves_both_attempt_stores_without_strategy()
    {
        var storyPath = Path.Combine(_directory, "story-attempts.json");
        var notePath = Path.Combine(_directory, "note-attempts.json");
        var configuration = new CyclicAttemptHostConfiguration(storyPath, notePath);
        var services = new ServiceCollection();
        Assert.Same(services, services.AddMyGardenWorldCyclicAttempts(configuration));
        using var provider = services.BuildServiceProvider();
        Assert.Same(configuration, provider.GetRequiredService<CyclicAttemptHostConfiguration>());
        var story = provider.GetRequiredService<CyclicStoryAttemptFileStore>();
        Assert.Equal(Path.GetFullPath(storyPath), story.FullPath);
        Assert.Equal(CyclicStoryAttemptFileStatus.Missing, story.Read().Status);
        var note = provider.GetRequiredService<CyclicNoteAttemptFileStore>();
        Assert.Equal(Path.GetFullPath(notePath), note.FullPath);
        Assert.Equal(CyclicNoteAttemptFileStatus.Missing, note.Read().Status);
        Assert.Empty(provider.GetServices<IStrategy>());
    }

    [Fact]
    public void Registration_rejects_null_or_blank_paths_without_adding_services()
    {
        var services = new ServiceCollection();
        Assert.Throws<ArgumentNullException>(() => CyclicAttemptHostComposition.AddMyGardenWorldCyclicAttempts(null!, new CyclicAttemptHostConfiguration("a", "b")));
        Assert.Throws<ArgumentNullException>(() => services.AddMyGardenWorldCyclicAttempts(null!));
        Assert.Throws<ArgumentException>(() => services.AddMyGardenWorldCyclicAttempts(new CyclicAttemptHostConfiguration("  ", "b")));
        Assert.Throws<ArgumentException>(() => services.AddMyGardenWorldCyclicAttempts(new CyclicAttemptHostConfiguration("a", "")));
        Assert.Empty(services);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}