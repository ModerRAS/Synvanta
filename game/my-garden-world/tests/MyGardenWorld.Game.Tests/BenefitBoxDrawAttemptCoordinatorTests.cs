using MyGardenWorld.Game.BenefitBox;
using MyGardenWorld.Rules.BenefitBox;
using Xunit;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class BenefitBoxDrawAttemptCoordinatorTests
{
    private static BenefitBoxDrawAttemptFileStore NewStore() => new(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "benefit-box-draw-attempts.json"), new FileSystemLedgerStorage());

    [Fact]
    public void reserve_pending_confirm_persists_across_instances()
    {
        var store = NewStore();
        Assert.Equal(BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Reserved, BenefitBoxDrawAttemptCoordinator.Reserve(store, 1, "2026-12-28", 1, 1000));
        Assert.Equal(BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Pending, BenefitBoxDrawAttemptCoordinator.MarkPending(store, 1));
        Assert.Equal(BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Confirmed, BenefitBoxDrawAttemptCoordinator.MarkConfirmed(store, 1));
        var reopened = new BenefitBoxDrawAttemptFileStore(store.FullPath, new FileSystemLedgerStorage());
        var read = reopened.Read();
        Assert.Equal(BenefitBoxDrawAttemptFileStatus.Valid, read.Status);
        Assert.Equal(BenefitBoxDrawAttemptPhase.Confirmed, read.Ledger!.Entries[0].Phase);
    }

    [Fact]
    public void duplicate_draw_day_is_already_attempted()
    {
        var store = NewStore();
        Assert.Equal(BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Reserved, BenefitBoxDrawAttemptCoordinator.Reserve(store, 1, "2026-12-28", 1, 1000));
        Assert.Equal(BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.DrawDayAlreadyAttempted, BenefitBoxDrawAttemptCoordinator.Reserve(store, 2, "2026-12-28", 1, 1001));
        Assert.Equal(BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Reserved, BenefitBoxDrawAttemptCoordinator.Reserve(store, 3, "2026-12-28", 2, 1001));
    }

    [Fact]
    public void reserve_is_unavailable_while_lease_held()
    {
        var store = NewStore();
        using var held = store.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        Assert.Equal(BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Unavailable, BenefitBoxDrawAttemptCoordinator.Reserve(store, 1, "2026-12-28", 1, 1000));
    }

    [Fact]
    public void rejection_and_locked_unknown_are_terminal()
    {
        var store = NewStore();
        Assert.Equal(BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Reserved, BenefitBoxDrawAttemptCoordinator.Reserve(store, 1, "2026-12-28", 1, 1000));
        Assert.Equal(BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Pending, BenefitBoxDrawAttemptCoordinator.MarkPending(store, 1));
        Assert.Equal(BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Rejected, BenefitBoxDrawAttemptCoordinator.MarkRejected(store, 1, BenefitBoxDrawRejectionCategory.EvidenceInsufficient));
        Assert.Equal(BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.NotPending, BenefitBoxDrawAttemptCoordinator.MarkConfirmed(store, 1));
        Assert.Equal(BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Reserved, BenefitBoxDrawAttemptCoordinator.Reserve(store, 2, "2026-12-28", 2, 1000));
        Assert.Equal(BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Pending, BenefitBoxDrawAttemptCoordinator.MarkPending(store, 2));
        Assert.Equal(BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.LockedUnknown, BenefitBoxDrawAttemptCoordinator.MarkLockedUnknown(store, 2));
    }
    [Fact]
    public void non_increasing_reserve_rejected_without_writing_bad_file()
    {
        var store = new BenefitBoxDrawAttemptFileStore(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "attempts.json"), new FileSystemLedgerStorage());
        Assert.Equal(BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Reserved, BenefitBoxDrawAttemptCoordinator.Reserve(store, 5, "2026-12-28", 1, 1000));
        var before = File.ReadAllText(store.FullPath);
        Assert.Equal(BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.IdNotIncreasing, BenefitBoxDrawAttemptCoordinator.Reserve(store, 2, "2026-12-28", 2, 1001));
        Assert.Equal(before, File.ReadAllText(store.FullPath));
        Assert.Equal(BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Reserved, BenefitBoxDrawAttemptCoordinator.Reserve(store, 6, "2026-12-28", 2, 1001));
        var read = store.Read();
        Assert.Equal(BenefitBoxDrawAttemptFileStatus.Valid, read.Status);
        Assert.Equal(new long[] { 5, 6 }, read.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

}
