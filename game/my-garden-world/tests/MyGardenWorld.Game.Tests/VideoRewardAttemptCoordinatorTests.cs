using MyGardenWorld.Game.VideoRewards;
using MyGardenWorld.Rules.VideoRewards;
using Xunit;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class VideoRewardAttemptCoordinatorTests
{
    private static string TempPath() => Path.Combine(Path.GetTempPath(), "video-reward-attempt-" + Guid.NewGuid().ToString("N") + ".json");

    [Fact]
    public void reserve_pending_confirm_persists_across_instances()
    {
        var path = TempPath();
        var store = new VideoRewardAttemptFileStore(path, new FileSystemLedgerStorage());
        Assert.Equal(VideoRewardAttemptCoordinator.CoordinatorOutcome.Reserved,
            VideoRewardAttemptCoordinator.Reserve(store, 1, "2026-12-28", 9, 1000));
        Assert.Equal(VideoRewardAttemptCoordinator.CoordinatorOutcome.Pending,
            VideoRewardAttemptCoordinator.MarkPending(store, 1));
        Assert.Equal(VideoRewardAttemptCoordinator.CoordinatorOutcome.Confirmed,
            VideoRewardAttemptCoordinator.MarkConfirmed(store, 1));
        var read = new VideoRewardAttemptFileStore(path, new FileSystemLedgerStorage()).Read();
        Assert.Equal(VideoRewardAttemptFileStatus.Valid, read.Status);
        Assert.Equal(VideoRewardAttemptPhase.Confirmed, read.Ledger!.Entries[0].Phase);
        Assert.Equal(1, VideoRewardAttemptRules.ConfirmedCount(read.Ledger, "2026-12-28", 9));
    }

    [Fact]
    public void mark_confirmed_before_pending_is_not_pending()
    {
        var store = new VideoRewardAttemptFileStore(TempPath(), new FileSystemLedgerStorage());
        VideoRewardAttemptCoordinator.Reserve(store, 1, "2026-12-28", 9, 1000);
        Assert.Equal(VideoRewardAttemptCoordinator.CoordinatorOutcome.NotPending,
            VideoRewardAttemptCoordinator.MarkConfirmed(store, 1));
        Assert.Equal(VideoRewardAttemptCoordinator.CoordinatorOutcome.Unavailable,
            VideoRewardAttemptCoordinator.MarkPending(store, 99));
    }

    [Fact]
    public void duplicate_reserve_is_already_recorded()
    {
        var store = new VideoRewardAttemptFileStore(TempPath(), new FileSystemLedgerStorage());
        Assert.Equal(VideoRewardAttemptCoordinator.CoordinatorOutcome.Reserved,
            VideoRewardAttemptCoordinator.Reserve(store, 1, "2026-12-28", 9, 1000));
        Assert.Equal(VideoRewardAttemptCoordinator.CoordinatorOutcome.AlreadyRecorded,
            VideoRewardAttemptCoordinator.Reserve(store, 1, "2026-12-28", 9, 2000));
    }

    [Fact]
    public void reserve_is_unavailable_while_another_lease_is_held()
    {
        var store = new VideoRewardAttemptFileStore(TempPath(), new FileSystemLedgerStorage());
        using var held = store.TryAcquireExclusiveLease(out var holdError);
        Assert.NotNull(held);
        Assert.Null(holdError);
        Assert.Equal(VideoRewardAttemptCoordinator.CoordinatorOutcome.Unavailable,
            VideoRewardAttemptCoordinator.Reserve(store, 1, "2026-12-28", 9, 1000));
        Assert.Equal(VideoRewardAttemptFileStatus.Missing, store.Read().Status);
    }

    [Fact]
    public void mark_rejected_persists_category()
    {
        var store = new VideoRewardAttemptFileStore(TempPath(), new FileSystemLedgerStorage());
        VideoRewardAttemptCoordinator.Reserve(store, 1, "2026-12-28", 14, 1000);
        VideoRewardAttemptCoordinator.MarkPending(store, 1);
        Assert.Equal(VideoRewardAttemptCoordinator.CoordinatorOutcome.Rejected,
            VideoRewardAttemptCoordinator.MarkRejected(store, 1, VideoRejectionCategory.NotJoined));
        var read = store.Read();
        Assert.Equal(VideoRewardAttemptPhase.Rejected, read.Ledger!.Entries[0].Phase);
        Assert.Equal((int)VideoRejectionCategory.NotJoined, read.Ledger.Entries[0].Rejection);
    }
    [Fact]
    public void non_increasing_reserve_rejected_without_writing_bad_file()
    {
        var store = new VideoRewardAttemptFileStore(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "attempts.json"), new FileSystemLedgerStorage());
        Assert.Equal(VideoRewardAttemptCoordinator.CoordinatorOutcome.Reserved, VideoRewardAttemptCoordinator.Reserve(store, 5, "2026-12-28", 9, 1000));
        var before = File.ReadAllText(store.FullPath);
        Assert.Equal(VideoRewardAttemptCoordinator.CoordinatorOutcome.IdNotIncreasing, VideoRewardAttemptCoordinator.Reserve(store, 2, "2026-12-28", 10, 1001));
        Assert.Equal(before, File.ReadAllText(store.FullPath));
        Assert.Equal(VideoRewardAttemptCoordinator.CoordinatorOutcome.Reserved, VideoRewardAttemptCoordinator.Reserve(store, 6, "2026-12-28", 10, 1001));
        var read = store.Read();
        Assert.Equal(VideoRewardAttemptFileStatus.Valid, read.Status);
        Assert.Equal(new long[] { 5, 6 }, read.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

}
