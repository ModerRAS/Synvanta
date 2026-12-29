using MyGardenWorld.Game.WeeklyRewards;
using MyGardenWorld.Rules.WeeklyRewards;
using Xunit;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class WeeklyRewardClaimAttemptCoordinatorTests
{
    private static WeeklyRewardClaimAttemptFileStore NewStore() => new(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "weekly-claim-attempts.json"), new FileSystemLedgerStorage());

    [Fact]
    public void reserve_pending_confirm_persists_across_instances()
    {
        var store = NewStore();
        Assert.Equal(WeeklyRewardClaimAttemptCoordinator.CoordinatorOutcome.Reserved, WeeklyRewardClaimAttemptCoordinator.Reserve(store, 1, "2026-W52", WeeklyRewardClaimFamily.WeeklyActivity, "task:42", 1000));
        Assert.Equal(WeeklyRewardClaimAttemptCoordinator.CoordinatorOutcome.Pending, WeeklyRewardClaimAttemptCoordinator.MarkPending(store, 1));
        Assert.Equal(WeeklyRewardClaimAttemptCoordinator.CoordinatorOutcome.Confirmed, WeeklyRewardClaimAttemptCoordinator.MarkConfirmed(store, 1));
        var reopened = new WeeklyRewardClaimAttemptFileStore(store.FullPath, new FileSystemLedgerStorage());
        var read = reopened.Read();
        Assert.Equal(WeeklyRewardClaimAttemptFileStatus.Valid, read.Status);
        Assert.Equal(WeeklyRewardClaimAttemptPhase.Confirmed, read.Ledger!.Entries[0].Phase);
    }

    [Fact]
    public void duplicate_claim_week_is_claim_week_already_attempted()
    {
        var store = NewStore();
        Assert.Equal(WeeklyRewardClaimAttemptCoordinator.CoordinatorOutcome.Reserved, WeeklyRewardClaimAttemptCoordinator.Reserve(store, 1, "2026-W52", WeeklyRewardClaimFamily.ScoreBox, "box:2", 1000));
        Assert.Equal(WeeklyRewardClaimAttemptCoordinator.CoordinatorOutcome.ClaimWeekAlreadyAttempted, WeeklyRewardClaimAttemptCoordinator.Reserve(store, 2, "2026-W52", WeeklyRewardClaimFamily.SysLevel, "box:2", 1001));
    }

    [Fact]
    public void held_lease_makes_reserve_unavailable()
    {
        var store = NewStore();
        using var held = store.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        Assert.Equal(WeeklyRewardClaimAttemptCoordinator.CoordinatorOutcome.Unavailable, WeeklyRewardClaimAttemptCoordinator.Reserve(store, 1, "2026-W52", WeeklyRewardClaimFamily.RoadNode, "road:9", 1000));
    }

    [Fact]
    public void rejected_and_locked_unknown_terminal_states()
    {
        var store = NewStore();
        WeeklyRewardClaimAttemptCoordinator.Reserve(store, 1, "2026-W52", WeeklyRewardClaimFamily.SysLevel, "sys:1:10", 1000);
        WeeklyRewardClaimAttemptCoordinator.Reserve(store, 2, "2026-W52", WeeklyRewardClaimFamily.RoadNode, "road:9", 1000);
        WeeklyRewardClaimAttemptCoordinator.MarkPending(store, 1);
        WeeklyRewardClaimAttemptCoordinator.MarkPending(store, 2);
        Assert.Equal(WeeklyRewardClaimAttemptCoordinator.CoordinatorOutcome.Rejected, WeeklyRewardClaimAttemptCoordinator.MarkRejected(store, 1, WeeklyRewardClaimRejectionCategory.NotReached));
        Assert.Equal(WeeklyRewardClaimAttemptCoordinator.CoordinatorOutcome.LockedUnknown, WeeklyRewardClaimAttemptCoordinator.MarkLockedUnknown(store, 2));
        Assert.Equal(WeeklyRewardClaimAttemptCoordinator.CoordinatorOutcome.NotPending, WeeklyRewardClaimAttemptCoordinator.MarkConfirmed(store, 1));
    }
    [Fact]
    public void non_increasing_reserve_rejected_without_writing_bad_file()
    {
        var store = new WeeklyRewardClaimAttemptFileStore(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "attempts.json"), new FileSystemLedgerStorage());
        Assert.Equal(WeeklyRewardClaimAttemptCoordinator.CoordinatorOutcome.Reserved, WeeklyRewardClaimAttemptCoordinator.Reserve(store, 5, "2026-W52", WeeklyRewardClaimFamily.WeeklyActivity, "task:42", 1000));
        var before = File.ReadAllText(store.FullPath);
        Assert.Equal(WeeklyRewardClaimAttemptCoordinator.CoordinatorOutcome.IdNotIncreasing, WeeklyRewardClaimAttemptCoordinator.Reserve(store, 2, "2026-W52", WeeklyRewardClaimFamily.WeeklyActivity, "task:43", 1001));
        Assert.Equal(before, File.ReadAllText(store.FullPath));
        Assert.Equal(WeeklyRewardClaimAttemptCoordinator.CoordinatorOutcome.Reserved, WeeklyRewardClaimAttemptCoordinator.Reserve(store, 6, "2026-W52", WeeklyRewardClaimFamily.WeeklyActivity, "task:43", 1001));
        var read = store.Read();
        Assert.Equal(WeeklyRewardClaimAttemptFileStatus.Valid, read.Status);
        Assert.Equal(new long[] { 5, 6 }, read.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

}