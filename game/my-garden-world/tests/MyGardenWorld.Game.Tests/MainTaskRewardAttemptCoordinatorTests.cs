using MyGardenWorld.Game.PalaceOrders;
using MyGardenWorld.Rules.PalaceOrders;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class MainTaskRewardAttemptCoordinatorTests
{
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "mygarden-main-task-coordinator-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Reserve_settle_protect_duplicate_and_roll_persist_across_new_instances()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "attempts.json");
        try
        {
            var coord = new MainTaskRewardAttemptCoordinator(new MainTaskRewardAttemptFileStore(path, new FileSystemLedgerStorage())); var r = coord.Reserve(30); Assert.Equal(MainTaskAttemptCoordinatorStatus.Applied, r.Status); Assert.Equal("main-task-attempt-reserved-in-memory", r.Reason); Assert.Equal(new MainTaskAttemptEntry(30, MainTaskAttemptPhase.Pending), r.State!.Entries.Single());
            var restarted = new MainTaskRewardAttemptCoordinator(new MainTaskRewardAttemptFileStore(path, new FileSystemLedgerStorage())); Assert.Equal("main-task-attempt-task-already-recorded-this-round", restarted.Reserve(30).Reason); Assert.Equal("main-task-attempt-pending-or-unknown-blocks", restarted.Reserve(5).Reason); Assert.Equal("main-task-attempt-unresolved-prevents-roll", restarted.RollToNextRound().Reason);
            var flight = restarted.MarkInFlight(); Assert.Equal(MainTaskAttemptCoordinatorStatus.Applied, flight.Status); Assert.Equal(MainTaskAttemptPhase.InFlight, flight.State!.Entries.Single().Phase); var confirmed = restarted.Settle(MainTaskRewardRoundOutcome.Confirmed); Assert.Equal(MainTaskAttemptCoordinatorStatus.Applied, confirmed.Status); Assert.Equal(MainTaskAttemptPhase.Confirmed, confirmed.State!.Entries.Single().Phase);
            Assert.Equal("main-task-attempt-task-already-recorded-this-round", restarted.Reserve(30).Reason);
            var second = restarted.Reserve(5); Assert.Equal(MainTaskAttemptCoordinatorStatus.Applied, second.Status); restarted.MarkInFlight(); var rejected = restarted.Settle(MainTaskRewardRoundOutcome.BusinessRejected); Assert.Equal(MainTaskAttemptCoordinatorStatus.Applied, rejected.Status); Assert.Equal(new long[] { 5, 30 }, rejected.State!.Entries.Select(x => x.TaskId)); Assert.Equal(MainTaskAttemptPhase.BusinessRejected, rejected.State.Entries[0].Phase);
            Assert.Equal("main-task-attempt-task-already-recorded-this-round", restarted.Reserve(5).Reason); var afterReject = File.ReadAllText(path); var rolled = restarted.RollToNextRound(); Assert.Equal(MainTaskAttemptCoordinatorStatus.Applied, rolled.Status); Assert.Equal("main-task-attempt-round-rolled", rolled.Reason); Assert.Equal(MainTaskRewardAttemptLedgerState.Empty, rolled.State); Assert.Equal(rolled.State, new MainTaskRewardAttemptFileStore(path, new FileSystemLedgerStorage()).Read().State); Assert.NotEqual(afterReject, File.ReadAllText(path)); Assert.True(PersistentLockReleasedProbe.IsReleased(path)); Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Unknown_stays_sticky_and_no_automatic_retry_or_roll_is_permitted()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "attempts.json");
        try
        {
            var coord = new MainTaskRewardAttemptCoordinator(new MainTaskRewardAttemptFileStore(path, new FileSystemLedgerStorage())); coord.Reserve(501); coord.MarkInFlight(); var unknown = coord.Settle(MainTaskRewardRoundOutcome.Unknown); Assert.Equal(MainTaskAttemptCoordinatorStatus.Applied, unknown.Status); Assert.Equal(MainTaskAttemptPhase.Unknown, unknown.State!.Entries.Single().Phase); Assert.Equal(501, unknown.State.Entries.Single().TaskId); var bytes = File.ReadAllText(path); var restarted = new MainTaskRewardAttemptCoordinator(new MainTaskRewardAttemptFileStore(path, new FileSystemLedgerStorage()));
            foreach (var result in new[] { restarted.Reserve(501), restarted.Reserve(502), restarted.MarkInFlight(), restarted.Settle(MainTaskRewardRoundOutcome.Confirmed), restarted.RollToNextRound() }) { Assert.Equal(MainTaskAttemptCoordinatorStatus.Rejected, result.Status); Assert.Equal(unknown.State, result.State); }
            Assert.Equal(bytes, File.ReadAllText(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Invalid_arguments_bad_file_or_busy_lease_never_overwrite_and_idle_roll_is_not_created()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "attempts.json");
        try
        {
            var store = new MainTaskRewardAttemptFileStore(path, new FileSystemLedgerStorage()); var coord = new MainTaskRewardAttemptCoordinator(store);
            Assert.Equal("main-task-attempt-task-invalid", coord.Reserve(0).Reason); Assert.Equal("main-task-attempt-not-pending", coord.MarkInFlight().Reason); Assert.Equal("main-task-attempt-not-inflight", coord.Settle(MainTaskRewardRoundOutcome.Confirmed).Reason); Assert.False(File.Exists(path));
            var idle = coord.RollToNextRound(); Assert.Equal(MainTaskAttemptCoordinatorStatus.Applied, idle.Status); Assert.Equal("main-task-attempt-round-rolled", idle.Reason); Assert.Equal(MainTaskRewardAttemptLedgerState.Empty, idle.State); Assert.False(File.Exists(path));
            Directory.CreateDirectory(dir); var unsupported = "{\"version\":2,\"entries\":[]}"; File.WriteAllText(path, unsupported);
            foreach (var r in new[] { coord.Reserve(1), coord.MarkInFlight(), coord.Settle(MainTaskRewardRoundOutcome.Confirmed), coord.RollToNextRound() }) { Assert.Equal(MainTaskAttemptCoordinatorStatus.Unavailable, r.Status); Assert.Equal("main-task-attempt-version-unsupported", r.Reason); Assert.Null(r.State); }
            Assert.Equal(unsupported, File.ReadAllText(path)); File.Delete(path);
            using (var held = store.TryAcquireExclusiveLease(out _)) { var busy = new MainTaskRewardAttemptCoordinator(new MainTaskRewardAttemptFileStore(path, new FileSystemLedgerStorage())).Reserve(1); Assert.Equal(MainTaskAttemptCoordinatorStatus.Unavailable, busy.Status); Assert.Equal("main-task-attempt-file-lock-busy", busy.Reason); Assert.Null(busy.State); Assert.False(File.Exists(path)); }
            Assert.Equal(MainTaskAttemptCoordinatorStatus.Applied, coord.Reserve(1).Status); Assert.Throws<ArgumentNullException>(() => new MainTaskRewardAttemptCoordinator(null!)); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }
}
