using MyGardenWorld.Game.ResidentOrders;
using MyGardenWorld.Rules.ResidentOrders;
using Xunit;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class ResidentOrderSubmitAttemptCoordinatorTests
{
    private static ResidentOrderSubmitAttemptFileStore NewStore() => new(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "resident-order-submit-attempts.json"), new FileSystemLedgerStorage());

    [Fact]
    public void reserve_pending_confirm_persists_across_instances()
    {
        var store = NewStore();
        Assert.Equal(ResidentOrderSubmitAttemptCoordinator.CoordinatorOutcome.Reserved, ResidentOrderSubmitAttemptCoordinator.Reserve(store, 1, "2026-12-28", 3, "ord-9", 1000));
        Assert.Equal(ResidentOrderSubmitAttemptCoordinator.CoordinatorOutcome.Pending, ResidentOrderSubmitAttemptCoordinator.MarkPending(store, 1));
        Assert.Equal(ResidentOrderSubmitAttemptCoordinator.CoordinatorOutcome.Confirmed, ResidentOrderSubmitAttemptCoordinator.MarkConfirmed(store, 1));
        var reopened = new ResidentOrderSubmitAttemptFileStore(store.FullPath, new FileSystemLedgerStorage());
        var read = reopened.Read();
        Assert.Equal(ResidentOrderSubmitAttemptFileStatus.Valid, read.Status);
        Assert.Equal(ResidentOrderSubmitAttemptPhase.Confirmed, read.Ledger!.Entries[0].Phase);
    }

    [Fact]
    public void duplicate_order_instance_is_already_attempted()
    {
        var store = NewStore();
        Assert.Equal(ResidentOrderSubmitAttemptCoordinator.CoordinatorOutcome.Reserved, ResidentOrderSubmitAttemptCoordinator.Reserve(store, 1, "2026-12-28", 3, "ord-9", 1000));
        Assert.Equal(ResidentOrderSubmitAttemptCoordinator.CoordinatorOutcome.OrderDayAlreadyAttempted, ResidentOrderSubmitAttemptCoordinator.Reserve(store, 2, "2026-12-28", 3, "ord-9", 1001));
    }

    [Fact]
    public void non_increasing_reserve_rejected_without_writing_bad_file()
    {
        var store = NewStore();
        Assert.Equal(ResidentOrderSubmitAttemptCoordinator.CoordinatorOutcome.Reserved, ResidentOrderSubmitAttemptCoordinator.Reserve(store, 5, "2026-12-28", 3, "ord-9", 1000));
        var before = File.ReadAllText(store.FullPath);
        Assert.Equal(ResidentOrderSubmitAttemptCoordinator.CoordinatorOutcome.IdNotIncreasing, ResidentOrderSubmitAttemptCoordinator.Reserve(store, 2, "2026-12-28", 3, "ord-10", 1001));
        Assert.Equal(before, File.ReadAllText(store.FullPath));
        Assert.Equal(ResidentOrderSubmitAttemptCoordinator.CoordinatorOutcome.Reserved, ResidentOrderSubmitAttemptCoordinator.Reserve(store, 6, "2026-12-28", 3, "ord-10", 1001));
        var read = store.Read();
        Assert.Equal(ResidentOrderSubmitAttemptFileStatus.Valid, read.Status);
        Assert.Equal(new long[] { 5, 6 }, read.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void held_lease_makes_reserve_unavailable()
    {
        var store = NewStore();
        using var held = store.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        Assert.Equal(ResidentOrderSubmitAttemptCoordinator.CoordinatorOutcome.Unavailable, ResidentOrderSubmitAttemptCoordinator.Reserve(store, 1, "2026-12-28", 3, "ord-9", 1000));
    }

    [Fact]
    public void rejected_and_locked_unknown_terminal_states()
    {
        var store = NewStore();
        ResidentOrderSubmitAttemptCoordinator.Reserve(store, 1, "2026-12-28", 3, "ord-9", 1000);
        ResidentOrderSubmitAttemptCoordinator.Reserve(store, 2, "2026-12-28", 3, "ord-10", 1000);
        ResidentOrderSubmitAttemptCoordinator.MarkPending(store, 1);
        ResidentOrderSubmitAttemptCoordinator.MarkPending(store, 2);
        Assert.Equal(ResidentOrderSubmitAttemptCoordinator.CoordinatorOutcome.Rejected, ResidentOrderSubmitAttemptCoordinator.MarkRejected(store, 1, ResidentOrderSubmitRejectionCategory.BoxUnavailable));
        Assert.Equal(ResidentOrderSubmitAttemptCoordinator.CoordinatorOutcome.LockedUnknown, ResidentOrderSubmitAttemptCoordinator.MarkLockedUnknown(store, 2));
        Assert.Equal(ResidentOrderSubmitAttemptCoordinator.CoordinatorOutcome.NotPending, ResidentOrderSubmitAttemptCoordinator.MarkConfirmed(store, 1));
    }
}