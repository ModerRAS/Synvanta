using MyGardenWorld.Game.PalaceOrders;
using MyGardenWorld.Rules.PalaceOrders;
using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Host.Tests;

public sealed class MainTaskRewardRoundCoordinatorTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mgw-main-task-round-" + Guid.NewGuid().ToString("N"));

    private MainTaskRewardRoundFileStore Store() => new(Path.Combine(_directory, "round.json"), new FileSystemLedgerStorage());

    [Fact]
    public void Codec_round_trips_empty_and_pending_and_rejects_bad_shapes()
    {
        Assert.True(MainTaskRewardRoundCodec.TryDeserialize(MainTaskRewardRoundCodec.Serialize(MainTaskRewardRoundRules.Empty), out var emptyBack, out _));
        Assert.Equal(MainTaskRewardRoundRules.Empty, emptyBack);
        var pending = new MainTaskRewardRoundState(1, 77L, MainTaskRewardRoundPhase.Pending);
        Assert.True(MainTaskRewardRoundCodec.TryDeserialize(MainTaskRewardRoundCodec.Serialize(pending), out var back, out _));
        Assert.Equal(pending, back);
        Assert.False(MainTaskRewardRoundCodec.TryDeserialize(@"{""version"":2,""attemptsStarted"":0,""activeTaskId"":null,""phase"":0}", out _, out _));
        Assert.False(MainTaskRewardRoundCodec.TryDeserialize(@"{""version"":1,""attemptsStarted"":0,""activeTaskId"":77,""phase"":0}", out _, out _));
        Assert.False(MainTaskRewardRoundCodec.TryDeserialize(@"{""version"":1,""attemptsStarted"":1,""activeTaskId"":null,""phase"":1}", out _, out _));
        Assert.False(MainTaskRewardRoundCodec.TryDeserialize(@"{""version"":1,""attemptsStarted"":11,""activeTaskId"":77,""phase"":1}", out _, out _));
    }

    [Fact]
    public void Reserve_in_flight_settle_and_roll_persist_full_cycle()
    {
        var store = Store();
        Assert.Equal(MainTaskRewardRoundCoordinator.CoordinatorOutcome.Applied, MainTaskRewardRoundCoordinator.Reserve(store, 77));
        Assert.Equal(new MainTaskRewardRoundState(1, 77L, MainTaskRewardRoundPhase.Pending), store.Read().State);
        Assert.Equal(MainTaskRewardRoundCoordinator.CoordinatorOutcome.Rejected, MainTaskRewardRoundCoordinator.Reserve(store, 78));
        Assert.Equal(MainTaskRewardRoundCoordinator.CoordinatorOutcome.Applied, MainTaskRewardRoundCoordinator.MarkInFlight(store));
        Assert.Equal(MainTaskRewardRoundCoordinator.CoordinatorOutcome.Applied, MainTaskRewardRoundCoordinator.Settle(store, MainTaskRewardRoundOutcome.Confirmed));
        Assert.Equal(new MainTaskRewardRoundState(1, null, MainTaskRewardRoundPhase.Ready), store.Read().State);
        Assert.Equal(MainTaskRewardRoundCoordinator.CoordinatorOutcome.Applied, MainTaskRewardRoundCoordinator.RollToNextRound(store));
        Assert.Equal(MainTaskRewardRoundRules.Empty, store.Read().State);
    }

    [Fact]
    public void Leased_cycle_applies_and_busy_lease_fails_closed()
    {
        var store = Store();
        Assert.Equal(MainTaskRewardRoundCoordinator.CoordinatorOutcome.Applied, MainTaskRewardRoundCoordinator.Reserve(store, 77));
        using var held = store.TryAcquireExclusiveLease(out var holdError);
        Assert.NotNull(held); Assert.Null(holdError);
        Assert.Equal(MainTaskRewardRoundCoordinator.CoordinatorOutcome.Unavailable, MainTaskRewardRoundCoordinator.MarkInFlight(store));
        Assert.Equal(MainTaskRewardRoundCoordinator.CoordinatorOutcome.Unavailable, MainTaskRewardRoundCoordinator.Settle(store, MainTaskRewardRoundOutcome.Confirmed));
        Assert.Equal(MainTaskRewardRoundCoordinator.CoordinatorOutcome.Unavailable, MainTaskRewardRoundCoordinator.RollToNextRound(store));
        held.Dispose();
        Assert.Equal(MainTaskRewardRoundCoordinator.CoordinatorOutcome.Applied, MainTaskRewardRoundCoordinator.MarkInFlight(store));
    }

    [Fact]
    public void Corrupt_store_is_unavailable_and_file_is_unchanged()
    {
        var store = Store();
        Directory.CreateDirectory(_directory);
        File.WriteAllText(store.FullPath, @"{""version"":1,""attemptsStarted"":0,""activeTaskId"":77,""phase"":0}");
        Assert.Equal(MainTaskRewardRoundFileStatus.Invalid, store.Read().Status);
        Assert.Equal(MainTaskRewardRoundCoordinator.CoordinatorOutcome.Unavailable, MainTaskRewardRoundCoordinator.Reserve(store, 77));
        Assert.Equal(MainTaskRewardRoundCoordinator.CoordinatorOutcome.Unavailable, MainTaskRewardRoundCoordinator.RollToNextRound(store));
        Assert.Equal(@"{""version"":1,""attemptsStarted"":0,""activeTaskId"":77,""phase"":0}", File.ReadAllText(store.FullPath));
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}