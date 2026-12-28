using MyGardenWorld.Game.ExperienceGuard;
using MyGardenWorld.Rules.ExperienceGuard;

namespace MyGardenWorld.Host.Tests;

public sealed class ExperienceGuardFollowStateStoreTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mgw-eg-follow-" + Guid.NewGuid().ToString("N"));

    private ExperienceGuardFollowStateStore Store() => new(Path.Combine(_directory, "follow-state.json"));

    [Fact]
    public void Codec_round_trips_all_field_shapes()
    {
        var state = new ExperienceGuardFollowState(12, false, null, 12, 340.5m);
        Assert.True(ExperienceGuardFollowStateCodec.TryDeserialize(ExperienceGuardFollowStateCodec.Serialize(state), out var back, out _));
        Assert.Equal(state, back);
        var initial = ExperienceGuardFollowState.Initial();
        Assert.True(ExperienceGuardFollowStateCodec.TryDeserialize(ExperienceGuardFollowStateCodec.Serialize(initial), out var initialBack, out _));
        Assert.Equal(initial, initialBack);
        Assert.False(ExperienceGuardFollowStateCodec.TryDeserialize("{\"version\":2,\"ceilingLevel\":null,\"breached\":false,\"breachReason\":null,\"lastAuthoritativeLevel\":null,\"lastAuthoritativeExp\":null}", out _, out _));
        Assert.False(ExperienceGuardFollowStateCodec.TryDeserialize("{\"version\":1,\"ceilingLevel\":-1,\"breached\":false,\"breachReason\":null,\"lastAuthoritativeLevel\":null,\"lastAuthoritativeExp\":null}", out _, out _));
        Assert.False(ExperienceGuardFollowStateCodec.TryDeserialize("{\"version\":1,\"ceilingLevel\":null,\"breached\":true,\"breachReason\":null,\"lastAuthoritativeLevel\":null,\"lastAuthoritativeExp\":null}", out _, out _));
    }

    [Fact]
    public void Coordinator_persists_followed_ceiling_advance_and_unchanged_observation_writes_nothing()
    {
        var store = Store();
        var (outcome, transition) = ExperienceGuardFollowStateCoordinator.TryManualRearm(store, confirmed: true, ceilingLevel: 10);
        Assert.Equal(ExperienceGuardFollowStateCoordinator.CoordinatorOutcome.Applied, outcome);
        Assert.Equal(FollowStateOutcome.NoCeiling, transition!.Outcome);
        var (secondOutcome, secondTransition) = ExperienceGuardFollowStateCoordinator.ApplyAuthoritativeObservation(store, observedLevel: 11, observedCurrentExp: 5m, observedRequiredExp: 100m, actualExpDelta: null, deduplicatedDelta: null);
        Assert.Equal(ExperienceGuardFollowStateCoordinator.CoordinatorOutcome.Applied, secondOutcome);
        Assert.Equal(FollowStateOutcome.Followed, secondTransition!.Outcome);
        var stored = store.Read();
        Assert.Equal(11, stored.State!.CeilingLevel);
        var (thirdOutcome, _) = ExperienceGuardFollowStateCoordinator.ApplyAuthoritativeObservation(store, observedLevel: 11, observedCurrentExp: 6m, observedRequiredExp: 100m, actualExpDelta: null, deduplicatedDelta: null);
        Assert.Equal(ExperienceGuardFollowStateCoordinator.CoordinatorOutcome.Applied, thirdOutcome); // lastExp changed
        var before = File.ReadAllText(store.FullPath);
        var (fourthOutcome, _) = ExperienceGuardFollowStateCoordinator.ApplyAuthoritativeObservation(store, observedLevel: 11, observedCurrentExp: 6m, observedRequiredExp: 100m, actualExpDelta: null, deduplicatedDelta: null);
        Assert.Equal(ExperienceGuardFollowStateCoordinator.CoordinatorOutcome.Unchanged, fourthOutcome);
        Assert.Equal(before, File.ReadAllText(store.FullPath));
    }

    [Fact]
    public void Invalid_stored_state_is_unavailable_and_untouched()
    {
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, "follow-state.json");
        File.WriteAllText(path, "{not-json");
        var store = Store();
        var (outcome, transition) = ExperienceGuardFollowStateCoordinator.ApplyAuthoritativeObservation(store, 11, 5m, 100m, null, null);
        Assert.Equal(ExperienceGuardFollowStateCoordinator.CoordinatorOutcome.Unavailable, outcome);
        Assert.Null(transition);
        Assert.Equal("{not-json", File.ReadAllText(path));
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
