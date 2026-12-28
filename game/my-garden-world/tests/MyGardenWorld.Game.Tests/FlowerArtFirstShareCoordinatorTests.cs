using MyGardenWorld.Game.FlowerRack;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class FlowerArtFirstShareCoordinatorTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mgw-first-share-" + Guid.NewGuid().ToString("N"));
    private readonly FlowerArtFirstShareFileStore _store;

    public FlowerArtFirstShareCoordinatorTests() => _store = new FlowerArtFirstShareFileStore(Path.Combine(_dir, "first-share.json"));

    public void Dispose() { try { if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true); } catch { } }

    [Fact]
    public void reserve_pending_confirm_persists_across_store_instances()
    {
        Assert.Equal(FlowerArtFirstShareCoordinator.CoordinatorOutcome.Reserved, FlowerArtFirstShareCoordinator.Reserve(_store, 1, "2026-12-28", 301722, 0));
        var reopened = new FlowerArtFirstShareFileStore(Path.Combine(_dir, "first-share.json"));
        Assert.Equal(FlowerArtFirstShareCoordinator.CoordinatorOutcome.Pending, FlowerArtFirstShareCoordinator.MarkPending(reopened, 1));
        Assert.Equal(FlowerArtFirstShareCoordinator.CoordinatorOutcome.Confirmed, FlowerArtFirstShareCoordinator.MarkConfirmed(reopened, 1));
        var read = reopened.Read();
        Assert.Equal(FlowerArtFirstShareFileStatus.Valid, read.Status);
        Assert.Equal(MyGardenWorld.Rules.FlowerRack.FlowerArtFirstSharePhase.Confirmed, read.Ledger!.Entries[0].Phase);
    }

    [Fact]
    public void duplicate_reserve_is_already_recorded_and_confirm_before_pending_is_not_pending()
    {
        Assert.Equal(FlowerArtFirstShareCoordinator.CoordinatorOutcome.Reserved, FlowerArtFirstShareCoordinator.Reserve(_store, 1, "2026-12-28", 301722, 0));
        Assert.Equal(FlowerArtFirstShareCoordinator.CoordinatorOutcome.AlreadyRecorded, FlowerArtFirstShareCoordinator.Reserve(_store, 2, "2026-12-28", 301722, 0));
        Assert.Equal(FlowerArtFirstShareCoordinator.CoordinatorOutcome.NotPending, FlowerArtFirstShareCoordinator.MarkConfirmed(_store, 1));
    }

    [Fact]
    public void held_lease_makes_coordinator_unavailable()
    {
        using var held = _store.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        Assert.Equal(FlowerArtFirstShareCoordinator.CoordinatorOutcome.Unavailable, FlowerArtFirstShareCoordinator.Reserve(_store, 1, "2026-12-28", 301722, 0));
        Assert.Equal(FlowerArtFirstShareFileStatus.Missing, _store.Read().Status);
    }

    [Fact]
    public void blank_path_rejected() => Assert.Throws<ArgumentException>(() => new FlowerArtFirstShareFileStore("  "));
}