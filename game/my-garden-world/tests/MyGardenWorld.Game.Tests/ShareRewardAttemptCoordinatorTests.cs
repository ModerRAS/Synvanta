using MyGardenWorld.Game.ShareRewards;
using MyGardenWorld.Rules.ShareRewards;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class ShareRewardAttemptCoordinatorTests
{
    private const string Day = "2026-12-27";
    private static ShareRewardAttemptCoordinator Coordinator(string path) => new(new ShareRewardAttemptFileStore(path, new FileSystemLedgerStorage()));

    [Fact]
    public void Accepted_transitions_are_persisted_and_survive_new_coordinators_with_business_rejection_consuming_forever()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mygarden-share-coord-" + Guid.NewGuid().ToString("N")); var path = Path.Combine(directory, "nested", "share-attempt.json");
        try
        {
            var c1 = Coordinator(path);
            Assert.Equal("share-attempt-ledger-missing", c1.Read().Reason); Assert.False(File.Exists(path));
            var reserved = c1.Reserve(ShareRewardKind.LevelUp, Day, 6); Assert.True(reserved.Accepted); Assert.Equal("share-attempt-reserved", reserved.Reason); Assert.Equal([6L], reserved.State!.ConsumedTargetIds); Assert.True(File.Exists(path));
            var blocked = Coordinator(path).Reserve(ShareRewardKind.LevelUp, Day, 7); Assert.False(blocked.Accepted); Assert.Equal("share-attempt-pending-blocks", blocked.Reason); Assert.Equal(1, blocked.State!.AttemptsToday);
            var flight = Coordinator(path).MarkInFlight(); Assert.True(flight.Accepted); Assert.Equal(ShareRewardAttemptPhase.InFlight, flight.State!.PendingPhase);
            var rejected = Coordinator(path).Settle(ShareRewardAttemptPhase.BusinessRejected); Assert.True(rejected.Accepted); Assert.Null(rejected.State!.PendingTargetId); Assert.Equal(1, rejected.State.AttemptsToday); Assert.Contains(6L, rejected.State.ConsumedTargetIds);
            var sameTarget = Coordinator(path).Reserve(ShareRewardKind.LevelUp, Day, 6); Assert.False(sameTarget.Accepted); Assert.Equal("share-attempt-target-used", sameTarget.Reason);
            var next = Coordinator(path).Reserve(ShareRewardKind.LevelUp, Day, 7); Assert.True(next.Accepted); Assert.Equal(2, next.State!.AttemptsToday); Assert.Equal([6L, 7L], next.State.ConsumedTargetIds);
            Assert.Equal(ShareRewardAttemptPhase.Pending, Coordinator(path).Read().State!.PendingPhase);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void Unknown_outcome_persists_as_blocking_and_rollover_or_later_transitions_do_not_modify_or_release_it()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mygarden-share-coord-unknown-" + Guid.NewGuid().ToString("N")); var path = Path.Combine(directory, "share-attempt.json");
        try
        {
            var c = Coordinator(path); Assert.True(c.Reserve(ShareRewardKind.Cultivation, Day, 23001).Accepted); Assert.True(c.MarkInFlight().Accepted);
            var unknown = Coordinator(path).Settle(ShareRewardAttemptPhase.Unknown); Assert.True(unknown.Accepted); Assert.Equal(23001, unknown.State!.PendingTargetId); Assert.Equal(ShareRewardAttemptPhase.Unknown, unknown.State.PendingPhase);
            var before = File.ReadAllText(path);
            Assert.Equal("share-attempt-pending-blocks-rollover", Coordinator(path).RollToDay("2026-12-28").Reason); Assert.Equal("share-attempt-outcome-unknown", Coordinator(path).Reserve(ShareRewardKind.Cultivation, Day, 23002).Reason);
            Assert.False(Coordinator(path).Settle(ShareRewardAttemptPhase.Confirmed).Accepted); Assert.False(Coordinator(path).MarkInFlight().Accepted);
            Assert.Equal("share-attempt-phase-not-in-flight", Coordinator(path).Settle(ShareRewardAttemptPhase.Unknown).Reason);
            Assert.Equal(before, File.ReadAllText(path));
            Assert.Equal(unknown.State.PendingPhase, Coordinator(path).Read().State!.PendingPhase);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void Corrupt_files_bad_inputs_missing_lifecycle_and_lease_contention_fail_without_overwriting_target()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mygarden-share-coord-fail-" + Guid.NewGuid().ToString("N")); var path = Path.Combine(directory, "share-attempt.json");
        try
        {
            Directory.CreateDirectory(directory);
            Assert.Equal("share-attempt-ledger-unavailable", Coordinator(path).MarkInFlight().Reason); Assert.False(File.Exists(path));
            Assert.False(Coordinator(path).Reserve((ShareRewardKind)99, Day, 1).Accepted); Assert.False(Coordinator(path).Reserve(ShareRewardKind.LevelUp, "bad", 1).Accepted); Assert.False(Coordinator(path).Reserve(ShareRewardKind.LevelUp, Day, 0).Accepted); Assert.False(File.Exists(path));
            File.WriteAllText(path, "{bad");
            Assert.False(Coordinator(path).Reserve(ShareRewardKind.LevelUp, Day, 1).Accepted); Assert.Equal("share-attempt-json-invalid", Coordinator(path).Reserve(ShareRewardKind.LevelUp, Day, 1).Reason);
            Assert.False(Coordinator(path).MarkInFlight().Accepted); Assert.Equal("{bad", File.ReadAllText(path));
            File.Delete(path);
            using (var held = new ShareRewardAttemptFileStore(path, new FileSystemLedgerStorage()).TryAcquireExclusiveLease(out var heldError))
            {
                Assert.NotNull(held); Assert.Null(heldError);
                var blocked = Coordinator(path).Reserve((ShareRewardKind)99, Day, 1);
                Assert.False(blocked.Accepted); Assert.Equal("share-attempt-ledger-invalid", blocked.Reason);
                var real = Coordinator(path).Reserve(ShareRewardKind.LevelUp, Day, 1); Assert.False(real.Accepted); Assert.Equal("share-attempt-ledger-lock-busy", real.Reason); Assert.Null(real.State); Assert.False(File.Exists(path));
            }
            var recovered = Coordinator(path).Reserve(ShareRewardKind.LevelUp, Day, 1); Assert.True(recovered.Accepted); Assert.True(File.Exists(path));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }
}
