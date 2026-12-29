using MyGardenWorld.Game.ShareRewards;
using MyGardenWorld.Rules.ShareRewards;

namespace MyGardenWorld.Game.Tests;

public sealed class ShareRewardAttemptFileStoreTests
{
    private const string Day = "2026-12-27";

    [Fact]
    public void Missing_and_valid_roundtrip_across_store_instances_and_preserve_consumed_targets_after_explicit_rollover()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mygarden-share-store-" + Guid.NewGuid().ToString("N")); var path = Path.Combine(directory, "nested", "share-attempt.json");
        try
        {
            var store = new ShareRewardAttemptFileStore(path);
            var missing = store.Read(); Assert.Equal(ShareRewardAttemptFileStatus.Missing, missing.Status); Assert.Null(missing.State); Assert.Null(missing.Error); Assert.False(File.Exists(path));
            var state = ShareRewardAttemptRules.Reserve(ShareRewardAttemptRules.CreateEmpty(ShareRewardKind.FlowerArtFirst, Day), ShareRewardKind.FlowerArtFirst, Day, 4).State!;
            store.Write(state);
            var reloaded = new ShareRewardAttemptFileStore(path).Read(); Assert.Equal(ShareRewardAttemptFileStatus.Valid, reloaded.Status); Assert.Equal([4L], reloaded.State!.ConsumedTargetIds); Assert.Equal(ShareRewardAttemptPhase.Pending, reloaded.State.PendingPhase);
            var flight = ShareRewardAttemptRules.MarkInFlight(reloaded.State).State!; new ShareRewardAttemptFileStore(path).Write(flight);
            var rejected = ShareRewardAttemptRules.Settle(flight, ShareRewardAttemptPhase.BusinessRejected).State!; new ShareRewardAttemptFileStore(path).Write(rejected);
            var rolled = ShareRewardAttemptRules.RollToDay(rejected, "2026-12-28").State!; new ShareRewardAttemptFileStore(path).Write(rolled);
            var after = new ShareRewardAttemptFileStore(path).Read().State!; Assert.Equal("2026-12-28", after.DayKey); Assert.Equal(0, after.AttemptsToday); Assert.Equal([4L], after.ConsumedTargetIds); Assert.Null(after.PendingTargetId);
            Assert.False(ShareRewardAttemptRules.Reserve(after, ShareRewardKind.FlowerArtFirst, "2026-12-28", 4).Accepted);
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp")); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void Corrupt_file_is_reported_unchanged_and_invalid_or_unknown_kind_state_never_creates_directories()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mygarden-share-store-bad-" + Guid.NewGuid().ToString("N")); var path = Path.Combine(directory, "share-attempt.json");
        try
        {
            Directory.CreateDirectory(directory); File.WriteAllText(path, "{bad");
            var store = new ShareRewardAttemptFileStore(path);
            var read = store.Read(); Assert.Equal(ShareRewardAttemptFileStatus.Invalid, read.Status); Assert.Null(read.State); Assert.Equal("share-attempt-json-invalid", read.Error);
            var empty = ShareRewardAttemptRules.CreateEmpty(ShareRewardKind.LevelUp, Day);
            Assert.Throws<ArgumentException>(() => store.Write(empty with { AttemptsToday = -1 })); Assert.Equal("{bad", File.ReadAllText(path));
            var freshDir = Path.Combine(directory, "new"); var fresh = new ShareRewardAttemptFileStore(Path.Combine(freshDir, "share.json"));
            Assert.Throws<ArgumentException>(() => fresh.Write(empty with { DayKey = "2026-99-99" })); Assert.False(Directory.Exists(freshDir));
            fresh.Write(empty); Assert.Equal(ShareRewardAttemptFileStatus.Valid, new ShareRewardAttemptFileStore(fresh.FullPath).Read().Status);
            Assert.Throws<ArgumentException>(() => new ShareRewardAttemptFileStore("  "));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void Optional_exclusive_leases_are_single_holder_and_disposal_allows_a_new_lease()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mygarden-share-store-lock-" + Guid.NewGuid().ToString("N")); var path = Path.Combine(directory, "share-attempt.json");
        try
        {
            var first = new ShareRewardAttemptFileStore(path);
            using (var lease = first.TryAcquireExclusiveLease(out var error))
            {
                Assert.NotNull(lease); Assert.Null(error); Assert.Null(first.TryAcquireExclusiveLease(out var sameStoreError)); Assert.Equal("share-attempt-ledger-lock-busy", sameStoreError);
                Assert.Null(new ShareRewardAttemptFileStore(path).TryAcquireExclusiveLease(out var otherStoreError)); Assert.Equal("share-attempt-ledger-lock-busy", otherStoreError);
                first.Write(ShareRewardAttemptRules.CreateEmpty(ShareRewardKind.LevelUp, Day));
            }
            Assert.True(PersistentLockReleasedProbe.IsReleased(path)); Assert.Equal(ShareRewardAttemptFileStatus.Valid, new ShareRewardAttemptFileStore(path).Read().Status);
            using var next = new ShareRewardAttemptFileStore(path).TryAcquireExclusiveLease(out var nextError); Assert.NotNull(next); Assert.Null(nextError);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }
}
