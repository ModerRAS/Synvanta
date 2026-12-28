using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Host;
using Synvanta.Automation.Contracts.Decisions;

namespace MyGardenWorld.Host.Tests;

public sealed class CyclicNoteRewardEvidenceHostCompositionTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mgw-cyclic-note-evidence-host-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Registration_resolves_store_without_strategy()
    {
        var path = Path.Combine(_directory, "evidence.json");
        var configuration = new CyclicNoteRewardEvidenceHostConfiguration(path);
        var services = new ServiceCollection();
        Assert.Same(services, services.AddMyGardenWorldCyclicNoteRewardEvidence(configuration));
        using var provider = services.BuildServiceProvider();
        Assert.Same(configuration, provider.GetRequiredService<CyclicNoteRewardEvidenceHostConfiguration>());
        var store = provider.GetRequiredService<CyclicNoteRewardEvidenceFileStore>();
        Assert.Equal(Path.GetFullPath(path), store.FullPath);
        Assert.Equal(CyclicNoteRewardEvidenceFileStatus.Missing, store.Read().Status);
        Assert.Empty(provider.GetServices<IStrategy>());
    }

    [Fact]
    public void Registration_rejects_null_or_blank_paths_without_adding_services()
    {
        var services = new ServiceCollection();
        Assert.Throws<ArgumentNullException>(() => CyclicNoteRewardEvidenceHostComposition.AddMyGardenWorldCyclicNoteRewardEvidence(null!, new CyclicNoteRewardEvidenceHostConfiguration("a")));
        Assert.Throws<ArgumentNullException>(() => services.AddMyGardenWorldCyclicNoteRewardEvidence(null!));
        Assert.Throws<ArgumentException>(() => services.AddMyGardenWorldCyclicNoteRewardEvidence(new CyclicNoteRewardEvidenceHostConfiguration("  ")));
        Assert.Empty(services);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
