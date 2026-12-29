using MyGardenWorld.Game.Pearl;
using MyGardenWorld.Rules.Pearl;
using Xunit;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class PearlDailyFreeAttemptCoordinatorTests
{
    private static PearlDailyFreeAttemptFileStore NewStore() => new(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "pearl-daily-free-attempts.json"), new FileSystemLedgerStorage());

    [Fact]
    public void reserve_pending_confirm_persists_across_instances()
    {
        var store = NewStore();
        Assert.Equal(PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.Reserved, PearlDailyFreeAttemptCoordinator.Reserve(store, 1, "2026-12-28", 1000));
        Assert.Equal(PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.Pending, PearlDailyFreeAttemptCoordinator.MarkPending(store, 1));
        Assert.Equal(PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.Confirmed, PearlDailyFreeAttemptCoordinator.MarkConfirmed(store, 1));
        var reopened = new PearlDailyFreeAttemptFileStore(store.FullPath, new FileSystemLedgerStorage());
        var read = reopened.Read();
        Assert.Equal(PearlDailyFreeAttemptFileStatus.Valid, read.Status);
        Assert.Equal(PearlDailyFreeAttemptPhase.Confirmed, read.Ledger!.Entries[0].Phase);
    }

    [Fact]
    public void duplicate_day_is_already_attempted()
    {
        var store = NewStore();
        Assert.Equal(PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.Reserved, PearlDailyFreeAttemptCoordinator.Reserve(store, 1, "2026-12-28", 1000));
        Assert.Equal(PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.DayAlreadyAttempted, PearlDailyFreeAttemptCoordinator.Reserve(store, 2, "2026-12-28", 1001));
    }

    [Fact]
    public void held_lease_makes_reserve_unavailable()
    {
        var store = NewStore();
        using var held = store.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        Assert.Equal(PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.Unavailable, PearlDailyFreeAttemptCoordinator.Reserve(store, 1, "2026-12-28", 1000));
    }

    [Fact]
    public void rejected_and_locked_unknown_terminal_states()
    {
        var store = NewStore();
        PearlDailyFreeAttemptCoordinator.Reserve(store, 1, "2026-12-28", 1000);
        PearlDailyFreeAttemptCoordinator.Reserve(store, 2, "2026-12-29", 1000);
        PearlDailyFreeAttemptCoordinator.MarkPending(store, 1);
        PearlDailyFreeAttemptCoordinator.MarkPending(store, 2);
        Assert.Equal(PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.Rejected, PearlDailyFreeAttemptCoordinator.MarkRejected(store, 1, PearlDailyFreeRejectionCategory.EvidenceInsufficient));
        Assert.Equal(PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.LockedUnknown, PearlDailyFreeAttemptCoordinator.MarkLockedUnknown(store, 2));
        Assert.Equal(PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.NotPending, PearlDailyFreeAttemptCoordinator.MarkConfirmed(store, 1));
    }
    [Fact]
    public void non_increasing_reserve_rejected_without_writing_bad_file()
    {
        var store = new PearlDailyFreeAttemptFileStore(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "attempts.json"), new FileSystemLedgerStorage());
        Assert.Equal(PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.Reserved, PearlDailyFreeAttemptCoordinator.Reserve(store, 5, "2026-12-28", 1000));
        var before = File.ReadAllText(store.FullPath);
        Assert.Equal(PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.IdNotIncreasing, PearlDailyFreeAttemptCoordinator.Reserve(store, 2, "2026-12-29", 1001));
        Assert.Equal(before, File.ReadAllText(store.FullPath));
        Assert.Equal(PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.Reserved, PearlDailyFreeAttemptCoordinator.Reserve(store, 6, "2026-12-29", 1001));
        var read = store.Read();
        Assert.Equal(PearlDailyFreeAttemptFileStatus.Valid, read.Status);
        Assert.Equal(new long[] { 5, 6 }, read.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

}
