using MyGardenWorld.Game.CustomerOrders;
using MyGardenWorld.Rules.CustomerOrders;
using Xunit;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class CustomerOrderSubmitAttemptCoordinatorTests
{
    private static CustomerOrderSubmitAttemptFileStore NewStore() => new(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "customer-order-submit-attempts.json"), new FileSystemLedgerStorage());

    [Fact]
    public void reserve_pending_confirm_persists_across_instances()
    {
        var store = NewStore();
        Assert.Equal(CustomerOrderSubmitAttemptCoordinator.CoordinatorOutcome.Reserved, CustomerOrderSubmitAttemptCoordinator.Reserve(store, 1, "2026-12-28", 7, "fp-9", 1000));
        Assert.Equal(CustomerOrderSubmitAttemptCoordinator.CoordinatorOutcome.Pending, CustomerOrderSubmitAttemptCoordinator.MarkPending(store, 1));
        Assert.Equal(CustomerOrderSubmitAttemptCoordinator.CoordinatorOutcome.Confirmed, CustomerOrderSubmitAttemptCoordinator.MarkConfirmed(store, 1));
        var reopened = new CustomerOrderSubmitAttemptFileStore(store.FullPath, new FileSystemLedgerStorage());
        var read = reopened.Read();
        Assert.Equal(CustomerOrderSubmitAttemptFileStatus.Valid, read.Status);
        Assert.Equal(CustomerOrderSubmitAttemptPhase.Confirmed, read.Ledger!.Entries[0].Phase);
    }

    [Fact]
    public void duplicate_npc_day_fingerprint_is_already_attempted()
    {
        var store = NewStore();
        Assert.Equal(CustomerOrderSubmitAttemptCoordinator.CoordinatorOutcome.Reserved, CustomerOrderSubmitAttemptCoordinator.Reserve(store, 1, "2026-12-28", 7, "fp-9", 1000));
        Assert.Equal(CustomerOrderSubmitAttemptCoordinator.CoordinatorOutcome.NpcDayAlreadyAttempted, CustomerOrderSubmitAttemptCoordinator.Reserve(store, 2, "2026-12-28", 7, "fp-9", 1001));
    }

    [Fact]
    public void held_lease_makes_reserve_unavailable()
    {
        var store = NewStore();
        using var held = store.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        Assert.Equal(CustomerOrderSubmitAttemptCoordinator.CoordinatorOutcome.Unavailable, CustomerOrderSubmitAttemptCoordinator.Reserve(store, 1, "2026-12-28", 7, "fp-9", 1000));
    }

    [Fact]
    public void rejected_and_locked_unknown_terminal_states()
    {
        var store = NewStore();
        CustomerOrderSubmitAttemptCoordinator.Reserve(store, 1, "2026-12-28", 7, "fp-9", 1000);
        CustomerOrderSubmitAttemptCoordinator.Reserve(store, 2, "2026-12-28", 8, "fp-10", 1000);
        CustomerOrderSubmitAttemptCoordinator.MarkPending(store, 1);
        CustomerOrderSubmitAttemptCoordinator.MarkPending(store, 2);
        Assert.Equal(CustomerOrderSubmitAttemptCoordinator.CoordinatorOutcome.Rejected, CustomerOrderSubmitAttemptCoordinator.MarkRejected(store, 1, CustomerOrderSubmitRejectionCategory.DoubleGoldGate));
        Assert.Equal(CustomerOrderSubmitAttemptCoordinator.CoordinatorOutcome.LockedUnknown, CustomerOrderSubmitAttemptCoordinator.MarkLockedUnknown(store, 2));
        Assert.Equal(CustomerOrderSubmitAttemptCoordinator.CoordinatorOutcome.NotPending, CustomerOrderSubmitAttemptCoordinator.MarkConfirmed(store, 1));
    }
    [Fact]
    public void non_increasing_reserve_rejected_without_writing_bad_file()
    {
        var store = new CustomerOrderSubmitAttemptFileStore(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "attempts.json"), new FileSystemLedgerStorage());
        Assert.Equal(CustomerOrderSubmitAttemptCoordinator.CoordinatorOutcome.Reserved, CustomerOrderSubmitAttemptCoordinator.Reserve(store, 5, "2026-12-28", 7, "fp-9", 1000));
        var before = File.ReadAllText(store.FullPath);
        Assert.Equal(CustomerOrderSubmitAttemptCoordinator.CoordinatorOutcome.IdNotIncreasing, CustomerOrderSubmitAttemptCoordinator.Reserve(store, 2, "2026-12-28", 8, "fp-10", 1001));
        Assert.Equal(before, File.ReadAllText(store.FullPath));
        Assert.Equal(CustomerOrderSubmitAttemptCoordinator.CoordinatorOutcome.Reserved, CustomerOrderSubmitAttemptCoordinator.Reserve(store, 6, "2026-12-28", 8, "fp-10", 1001));
        var read = store.Read();
        Assert.Equal(CustomerOrderSubmitAttemptFileStatus.Valid, read.Status);
        Assert.Equal(new long[] { 5, 6 }, read.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

}
