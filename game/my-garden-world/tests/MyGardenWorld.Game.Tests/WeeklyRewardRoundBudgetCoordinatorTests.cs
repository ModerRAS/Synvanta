using MyGardenWorld.Game.WeeklyRewards;
using MyGardenWorld.Rules.WeeklyRewards;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class WeeklyRewardRoundBudgetCoordinatorTests
{
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "mygarden-weekly-budget-coordinator-" + Guid.NewGuid().ToString("N"));
    private static WeeklyRewardActionIdentity A(int task = 1) => new(WeeklyRewardActionKind.WeeklyActivity, "account-A", WeeklyTaskId: task, BusinessWeekKey: "week-1");
    private static WeeklyRewardActionIdentity B(int index = 0) => new(WeeklyRewardActionKind.ScoreBox, "account-A", GradeIndex: index);

    [Fact]
    public void Reserve_mark_settle_and_explicit_roll_persist_each_step_across_instances()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "round.json");
        try
        {
            var coord = new WeeklyRewardRoundBudgetCoordinator(new WeeklyRewardRoundBudgetFileStore(path, new FileSystemLedgerStorage()));
            var r = coord.Reserve(A()); Assert.Equal(WeeklyRewardBudgetCoordinatorStatus.Applied, r.Status); Assert.Equal("weekly-round-reserved-in-memory", r.Reason); Assert.Equal(1, r.State!.AttemptsStarted); Assert.Equal(A(), r.State.ActiveAction); Assert.Equal(WeeklyRewardRoundPhase.Pending, r.State.Phase);
            var restarted = new WeeklyRewardRoundBudgetCoordinator(new WeeklyRewardRoundBudgetFileStore(path, new FileSystemLedgerStorage()));
            Assert.Equal("weekly-round-pending-or-unknown-blocks", restarted.Reserve(B()).Reason); Assert.Equal("weekly-round-unresolved-prevents-roll", restarted.RollToNextRound().Reason);
            var f = restarted.MarkInFlight(); Assert.Equal(WeeklyRewardBudgetCoordinatorStatus.Applied, f.Status); Assert.Equal(WeeklyRewardRoundPhase.InFlight, f.State!.Phase);
            var confirmed = restarted.Settle(WeeklyRewardRoundOutcome.Confirmed); Assert.Equal(WeeklyRewardBudgetCoordinatorStatus.Applied, confirmed.Status); Assert.Equal(1, confirmed.State!.AttemptsStarted); Assert.Null(confirmed.State.ActiveAction); Assert.Equal(WeeklyRewardRoundPhase.Ready, confirmed.State.Phase); Assert.Equal(confirmed.State, new WeeklyRewardRoundBudgetFileStore(path, new FileSystemLedgerStorage()).Read().State);
            var rolled = restarted.RollToNextRound(); Assert.Equal(WeeklyRewardBudgetCoordinatorStatus.Applied, rolled.Status); Assert.Equal("weekly-round-rolled", rolled.Reason); Assert.Equal(WeeklyRewardRoundBudgetRules.Empty, rolled.State); Assert.Equal(rolled.State, new WeeklyRewardRoundBudgetFileStore(path, new FileSystemLedgerStorage()).Read().State);
            var next = restarted.Reserve(B(0)); Assert.Equal(WeeklyRewardBudgetCoordinatorStatus.Applied, next.Status); Assert.Equal(1, next.State!.AttemptsStarted); Assert.Equal(B(0), next.State.ActiveAction); Assert.True(PersistentLockReleasedProbe.IsReleased(path)); Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Rejections_consume_budget_unknown_sticks_and_invalid_transitions_never_rewrite_file()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "round.json");
        try
        {
            var coord = new WeeklyRewardRoundBudgetCoordinator(new WeeklyRewardRoundBudgetFileStore(path, new FileSystemLedgerStorage())); coord.Reserve(A()); coord.MarkInFlight(); var rejected = coord.Settle(WeeklyRewardRoundOutcome.BusinessRejected); Assert.Equal(WeeklyRewardBudgetCoordinatorStatus.Applied, rejected.Status); Assert.Equal("weekly-round-business-rejected-local", rejected.Reason); Assert.Equal(1, rejected.State!.AttemptsStarted); Assert.Null(rejected.State.ActiveAction); var afterReject = File.ReadAllText(path);
            Assert.Equal("weekly-round-not-pending", coord.MarkInFlight().Reason); Assert.Equal("weekly-round-not-inflight", coord.Settle(WeeklyRewardRoundOutcome.Confirmed).Reason); Assert.Equal(afterReject, File.ReadAllText(path));
            var second = coord.Reserve(B()); coord.MarkInFlight(); var unknown = coord.Settle(WeeklyRewardRoundOutcome.Unknown); Assert.Equal(WeeklyRewardBudgetCoordinatorStatus.Applied, unknown.Status); Assert.Equal(WeeklyRewardRoundPhase.Unknown, unknown.State!.Phase); Assert.Equal(2, unknown.State.AttemptsStarted); Assert.Equal(B(), unknown.State.ActiveAction); var uncertain = File.ReadAllText(path);
            foreach (var result in new[] { coord.Reserve(A(2)), coord.MarkInFlight(), coord.Settle(WeeklyRewardRoundOutcome.Confirmed), coord.RollToNextRound() }) { Assert.Equal(WeeklyRewardBudgetCoordinatorStatus.Rejected, result.Status); Assert.Equal(unknown.State, result.State); }
            Assert.Equal(uncertain, File.ReadAllText(path)); Assert.Equal(unknown.State, new WeeklyRewardRoundBudgetFileStore(path, new FileSystemLedgerStorage()).Read().State);
            using (var fresh = new WeeklyRewardRoundBudgetFileStore(Path.Combine(dir, "fresh.json"), new FileSystemLedgerStorage()).TryAcquireExclusiveLease(out _)) { Assert.NotNull(fresh); }
            var freshCoord = new WeeklyRewardRoundBudgetCoordinator(new WeeklyRewardRoundBudgetFileStore(Path.Combine(dir, "fresh.json"), new FileSystemLedgerStorage())); var idleRoll = freshCoord.RollToNextRound(); Assert.Equal(WeeklyRewardBudgetCoordinatorStatus.Applied, idleRoll.Status); Assert.Equal("weekly-round-rolled", idleRoll.Reason); Assert.Equal(WeeklyRewardRoundBudgetRules.Empty, idleRoll.State);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Invalid_action_payload_bad_file_store_and_busy_lease_are_unavailable_or_rejected_without_overwrite()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "round.json");
        try
        {
            var store = new WeeklyRewardRoundBudgetFileStore(path, new FileSystemLedgerStorage()); var coord = new WeeklyRewardRoundBudgetCoordinator(store);
            Assert.Equal("weekly-round-action-invalid", coord.Reserve(null).Reason); Assert.Equal("weekly-round-action-invalid", coord.Reserve(A() with { WeeklyTaskId = 0 }).Reason); Assert.Equal("weekly-round-not-inflight", coord.Settle((WeeklyRewardRoundOutcome)99).Reason); Assert.True(PersistentLockReleasedProbe.IsReleased(path)); Assert.False(File.Exists(path));
            Directory.CreateDirectory(dir); var unsupported = "{\"version\":2,\"attemptsStarted\":0,\"phase\":0,\"activeAction\":null}"; File.WriteAllText(path, unsupported);
            foreach (var r in new[] { coord.Reserve(A()), coord.MarkInFlight(), coord.Settle(WeeklyRewardRoundOutcome.Confirmed), coord.RollToNextRound() }) { Assert.Equal(WeeklyRewardBudgetCoordinatorStatus.Unavailable, r.Status); Assert.Equal("weekly-round-version-unsupported", r.Reason); Assert.Null(r.State); }
            Assert.Equal(unsupported, File.ReadAllText(path)); File.Delete(path);
            using (var held = store.TryAcquireExclusiveLease(out _)) { var busy = new WeeklyRewardRoundBudgetCoordinator(new WeeklyRewardRoundBudgetFileStore(path, new FileSystemLedgerStorage())).Reserve(A()); Assert.Equal(WeeklyRewardBudgetCoordinatorStatus.Unavailable, busy.Status); Assert.Equal("weekly-round-file-lock-busy", busy.Reason); Assert.Null(busy.State); Assert.False(File.Exists(path)); }
            Assert.Equal(WeeklyRewardBudgetCoordinatorStatus.Applied, coord.Reserve(A()).Status); Assert.Throws<ArgumentNullException>(() => new WeeklyRewardRoundBudgetCoordinator(null!)); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }
}
