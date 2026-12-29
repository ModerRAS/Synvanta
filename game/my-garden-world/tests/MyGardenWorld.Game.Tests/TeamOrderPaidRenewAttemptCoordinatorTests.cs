using MyGardenWorld.Game.TeamOrders;
using MyGardenWorld.Rules.TeamOrders;
using Xunit;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class TeamOrderPaidRenewAttemptCoordinatorTests
{
    private static string NewPath() => Path.Combine(Path.GetTempPath(), "team-order-paid-renew-" + Guid.NewGuid().ToString("N") + ".json");

    [Fact]
    public void reserve_pending_confirm_persists()
    {
        var store = new TeamOrderPaidRenewAttemptFileStore(NewPath(), new FileSystemLedgerStorage());
        Assert.Equal(TeamOrderPaidRenewAttemptCoordinator.CoordinatorOutcome.Reserved,
            TeamOrderPaidRenewAttemptCoordinator.Reserve(store, 1, "c1", 100, 100));
        Assert.Equal(TeamOrderPaidRenewAttemptCoordinator.CoordinatorOutcome.Pending,
            TeamOrderPaidRenewAttemptCoordinator.MarkPending(store, 1));
        Assert.Equal(TeamOrderPaidRenewAttemptCoordinator.CoordinatorOutcome.Confirmed,
            TeamOrderPaidRenewAttemptCoordinator.MarkConfirmed(store, 1));
        var read = store.Read();
        Assert.Equal(TeamOrderPaidRenewAttemptFileStatus.Valid, read.Status);
        Assert.Single(TeamOrderPaidRenewAttemptRules.AttemptedChallengeKeys(read.Ledger), k => k == "c1");
    }

    [Fact]
    public void same_challenge_second_attempt_blocked()
    {
        var store = new TeamOrderPaidRenewAttemptFileStore(NewPath(), new FileSystemLedgerStorage());
        Assert.Equal(TeamOrderPaidRenewAttemptCoordinator.CoordinatorOutcome.Reserved,
            TeamOrderPaidRenewAttemptCoordinator.Reserve(store, 1, "c1", 100, 100));
        Assert.Equal(TeamOrderPaidRenewAttemptCoordinator.CoordinatorOutcome.ChallengeAlreadyAttempted,
            TeamOrderPaidRenewAttemptCoordinator.Reserve(store, 2, "c1", 100, 200));
        Assert.Equal(TeamOrderPaidRenewAttemptCoordinator.CoordinatorOutcome.Reserved,
            TeamOrderPaidRenewAttemptCoordinator.Reserve(store, 2, "c2", 100, 200));
    }

    [Fact]
    public void lock_unknown_and_reject_persist()
    {
        var store = new TeamOrderPaidRenewAttemptFileStore(NewPath(), new FileSystemLedgerStorage());
        TeamOrderPaidRenewAttemptCoordinator.Reserve(store, 1, "c1", 100, 100);
        TeamOrderPaidRenewAttemptCoordinator.MarkPending(store, 1);
        Assert.Equal(TeamOrderPaidRenewAttemptCoordinator.CoordinatorOutcome.LockedUnknown,
            TeamOrderPaidRenewAttemptCoordinator.MarkLockedUnknown(store, 1));
        Assert.Single(TeamOrderPaidRenewAttemptRules.LockedChallengeKeys(store.Read().Ledger), k => k == "c1");
        TeamOrderPaidRenewAttemptCoordinator.Reserve(store, 2, "c2", 100, 100);
        TeamOrderPaidRenewAttemptCoordinator.MarkPending(store, 2);
        Assert.Equal(TeamOrderPaidRenewAttemptCoordinator.CoordinatorOutcome.Rejected,
            TeamOrderPaidRenewAttemptCoordinator.MarkRejected(store, 2, TeamOrderPaidRenewRejectionCategory.ServerRejected));
    }

    [Fact]
    public void lease_busy_is_unavailable()
    {
        var store = new TeamOrderPaidRenewAttemptFileStore(NewPath(), new FileSystemLedgerStorage());
        using var held = store.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        Assert.Equal(TeamOrderPaidRenewAttemptCoordinator.CoordinatorOutcome.Unavailable,
            TeamOrderPaidRenewAttemptCoordinator.Reserve(store, 1, "c1", 100, 100));
        Assert.Equal(TeamOrderPaidRenewAttemptFileStatus.Missing, store.Read().Status);
    }

    [Fact]
    public void invalid_store_content_is_unavailable()
    {
        var path = NewPath(); File.WriteAllText(path, "garbage");
        var store = new TeamOrderPaidRenewAttemptFileStore(path, new FileSystemLedgerStorage());
        Assert.Equal(TeamOrderPaidRenewAttemptCoordinator.CoordinatorOutcome.Unavailable,
            TeamOrderPaidRenewAttemptCoordinator.Reserve(store, 1, "c1", 100, 100));
        Assert.Equal("garbage", File.ReadAllText(path));
    }
    [Fact]
    public void non_increasing_reserve_rejected_without_writing_bad_file()
    {
        var store = new TeamOrderPaidRenewAttemptFileStore(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "attempts.json"), new FileSystemLedgerStorage());
        Assert.Equal(TeamOrderPaidRenewAttemptCoordinator.CoordinatorOutcome.Reserved, TeamOrderPaidRenewAttemptCoordinator.Reserve(store, 5, "c1", 100, 100));
        var before = File.ReadAllText(store.FullPath);
        Assert.Equal(TeamOrderPaidRenewAttemptCoordinator.CoordinatorOutcome.IdNotIncreasing, TeamOrderPaidRenewAttemptCoordinator.Reserve(store, 2, "c2", 100, 100));
        Assert.Equal(before, File.ReadAllText(store.FullPath));
        Assert.Equal(TeamOrderPaidRenewAttemptCoordinator.CoordinatorOutcome.Reserved, TeamOrderPaidRenewAttemptCoordinator.Reserve(store, 6, "c2", 100, 100));
        var read = store.Read();
        Assert.Equal(TeamOrderPaidRenewAttemptFileStatus.Valid, read.Status);
        Assert.Equal(new long[] { 5, 6 }, read.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

}