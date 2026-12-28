using MyGardenWorld.Game.ResidentOrders;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class ResidentMilestoneAttemptCoordinatorTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mgw-resident-milestone-" + Guid.NewGuid().ToString("N"));
    private readonly ResidentMilestoneAttemptFileStore _store;

    public ResidentMilestoneAttemptCoordinatorTests() => _store = new(Path.Combine(_dir, "milestone-attempts.json"));

    public void Dispose() { try { Directory.Delete(_dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

    [Fact]
    public void reserve_pending_confirm_round_trip()
    {
        Assert.Equal(ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.Reserved, ResidentMilestoneAttemptCoordinator.Reserve(_store, 1, 2));
        Assert.Equal(ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.AlreadyRecorded, ResidentMilestoneAttemptCoordinator.Reserve(_store, 2, 2));
        Assert.Equal(ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.NotPending, ResidentMilestoneAttemptCoordinator.MarkConfirmed(_store, 1));
        Assert.Equal(ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.Pending, ResidentMilestoneAttemptCoordinator.MarkPending(_store, 1));
        Assert.Equal(ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.Confirmed, ResidentMilestoneAttemptCoordinator.MarkConfirmed(_store, 1));
        var read = _store.Read();
        Assert.Equal(ResidentMilestoneAttemptFileStatus.Valid, read.Status);
    }

    [Fact]
    public void held_lease_blocks_all_transitions()
    {
        Assert.Equal(ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.Reserved, ResidentMilestoneAttemptCoordinator.Reserve(_store, 1, 1));
        using var lease = _store.TryAcquireExclusiveLease(out var error);
        Assert.NotNull(lease); Assert.Null(error);
        Assert.Equal(ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.Unavailable, ResidentMilestoneAttemptCoordinator.MarkPending(_store, 1));
        Assert.Equal(ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.Unavailable, ResidentMilestoneAttemptCoordinator.Reserve(_store, 2, 2));
    }
}