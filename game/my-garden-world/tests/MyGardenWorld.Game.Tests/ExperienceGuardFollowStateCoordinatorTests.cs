using MyGardenWorld.Game.ExperienceGuard;
using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Host.Tests;

public sealed class ExperienceGuardFollowStateCoordinatorTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mgw-experience-guard-follow-" + Guid.NewGuid().ToString("N"));

    private ExperienceGuardFollowStateStore Store() => new(Path.Combine(_directory, "follow.json"), new FileSystemLedgerStorage());

    [Fact]
    public void Held_lease_makes_transitions_unavailable_without_writing()
    {
        var store = Store();
        var held = store.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        var observed = ExperienceGuardFollowStateCoordinator.ApplyAuthoritativeObservation(store, 1, null, null, null, null);
        Assert.Equal(ExperienceGuardFollowStateCoordinator.CoordinatorOutcome.Unavailable, observed.Outcome);
        Assert.Null(observed.Transition);
        var rearm = ExperienceGuardFollowStateCoordinator.TryManualRearm(store, true, 10);
        Assert.Equal(ExperienceGuardFollowStateCoordinator.CoordinatorOutcome.Unavailable, rearm.Outcome);
        Assert.Null(rearm.Transition);
        Assert.False(File.Exists(store.FullPath));
        held.Dispose();
        var after = ExperienceGuardFollowStateCoordinator.ApplyAuthoritativeObservation(store, 1, null, null, null, null);
        Assert.NotEqual(ExperienceGuardFollowStateCoordinator.CoordinatorOutcome.Unavailable, after.Outcome);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
