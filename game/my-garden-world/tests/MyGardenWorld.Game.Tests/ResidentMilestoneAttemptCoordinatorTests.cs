using MyGardenWorld.Game.ResidentOrders;
using MyGardenWorld.Rules.ResidentOrders;
using Xunit;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class ResidentMilestoneAttemptCoordinatorTests
{
    private static string NewPath() => Path.Combine(Path.GetTempPath(), "resident-milestone-" + Guid.NewGuid().ToString("N") + ".json");

    [Fact]
    public void reserve_pending_confirm_persists()
    {
        var store = new ResidentMilestoneAttemptFileStore(NewPath(), new FileSystemLedgerStorage());
        Assert.Equal(ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.Reserved,
            ResidentMilestoneAttemptCoordinator.Reserve(store, 1, "2026-12-01", 1, 100));
        Assert.Equal(ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.Pending,
            ResidentMilestoneAttemptCoordinator.MarkPending(store, 1));
        Assert.Equal(ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.Confirmed,
            ResidentMilestoneAttemptCoordinator.MarkConfirmed(store, 1));
        var read = store.Read();
        Assert.Equal(ResidentMilestoneAttemptFileStatus.Valid, read.Status);
        Assert.Single(ResidentMilestoneAttemptRules.ConfirmedTargets(read.Ledger, "2026-12-01"), t => t == 1);
    }

    [Fact]
    public void duplicate_tier_and_cycle_limit()
    {
        var store = new ResidentMilestoneAttemptFileStore(NewPath(), new FileSystemLedgerStorage());
        Assert.Equal(ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.Reserved,
            ResidentMilestoneAttemptCoordinator.Reserve(store, 1, "2026-12-01", 1, 100));
        Assert.Equal(ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.TierAlreadyAttempted,
            ResidentMilestoneAttemptCoordinator.Reserve(store, 2, "2026-12-01", 1, 200));
        for (var target = 2; target <= 4; target++)
            Assert.Equal(ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.Reserved,
                ResidentMilestoneAttemptCoordinator.Reserve(store, target + 1, "2026-12-01", target, 100 * target));
        // All four tiers (1..4) are attempted, so any further reserve for this day repeats a tier.
        Assert.Equal(ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.TierAlreadyAttempted,
            ResidentMilestoneAttemptCoordinator.Reserve(store, 6, "2026-12-01", 2, 999));
    }

    [Fact]
    public void lease_busy_is_unavailable()
    {
        var store = new ResidentMilestoneAttemptFileStore(NewPath(), new FileSystemLedgerStorage());
        using var held = store.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        Assert.Equal(ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.Unavailable,
            ResidentMilestoneAttemptCoordinator.Reserve(store, 1, "2026-12-01", 1, 100));
        Assert.Equal(ResidentMilestoneAttemptFileStatus.Missing, store.Read().Status);
    }

    [Fact]
    public void reject_then_retry_same_tier()
    {
        var store = new ResidentMilestoneAttemptFileStore(NewPath(), new FileSystemLedgerStorage());
        Assert.Equal(ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.Reserved,
            ResidentMilestoneAttemptCoordinator.Reserve(store, 1, "2026-12-01", 2, 100));
        ResidentMilestoneAttemptCoordinator.MarkPending(store, 1);
        Assert.Equal(ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.Rejected,
            ResidentMilestoneAttemptCoordinator.MarkRejected(store, 1, ResidentMilestoneRejectionCategory.Unknown));
        Assert.Equal(ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.Reserved,
            ResidentMilestoneAttemptCoordinator.Reserve(store, 2, "2026-12-01", 2, 200));
    }

    [Fact]
    public void invalid_store_content_is_unavailable()
    {
        var path = NewPath(); File.WriteAllText(path, "garbage");
        var store = new ResidentMilestoneAttemptFileStore(path, new FileSystemLedgerStorage());
        Assert.Equal(ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.Unavailable,
            ResidentMilestoneAttemptCoordinator.Reserve(store, 1, "2026-12-01", 1, 100));
        Assert.Equal("garbage", File.ReadAllText(path));
    }
    [Fact]
    public void non_increasing_reserve_rejected_without_writing_bad_file()
    {
        var store = new ResidentMilestoneAttemptFileStore(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "attempts.json"), new FileSystemLedgerStorage());
        Assert.Equal(ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.Reserved, ResidentMilestoneAttemptCoordinator.Reserve(store, 5, "2026-12-01", 1, 100));
        var before = File.ReadAllText(store.FullPath);
        Assert.Equal(ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.IdNotIncreasing, ResidentMilestoneAttemptCoordinator.Reserve(store, 2, "2026-12-01", 2, 100));
        Assert.Equal(before, File.ReadAllText(store.FullPath));
        Assert.Equal(ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.Reserved, ResidentMilestoneAttemptCoordinator.Reserve(store, 6, "2026-12-01", 2, 100));
        var read = store.Read();
        Assert.Equal(ResidentMilestoneAttemptFileStatus.Valid, read.Status);
        Assert.Equal(new long[] { 5, 6 }, read.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

}
