using MyGardenWorld.Game.Cultivation;
using MyGardenWorld.Rules.Cultivation;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class CultivationAttemptCoordinatorTests
{
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "mygarden-cultivation-attempt-coordinator-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Start_reserve_confirm_roll_round_and_day_persist_under_kind_bound_coordination()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "attempt.json");
        try
        {
            var coord = new CultivationAttemptCoordinator(new CultivationAttemptFileStore(path, new FileSystemLedgerStorage()));
            var r = coord.Reserve(CultivationChainKind.Start, 1301); Assert.Equal(CultivationAttemptCoordinatorStatus.Applied, r.Status); Assert.Equal("cultivation-attempt-reserved-in-memory", r.Reason); Assert.Equal(1301, r.State!.PendingFlowerId); Assert.Equal(1, r.State.AttemptsToday); Assert.Equal(CultivationChainKind.Start, r.State.Kind);
            var restarted = new CultivationAttemptCoordinator(new CultivationAttemptFileStore(path, new FileSystemLedgerStorage()));
            Assert.Equal("cultivation-attempt-not-idle-or-unresolved", restarted.Reserve(CultivationChainKind.Start, 1302).Reason);
            var mismatch = restarted.MarkInFlight(CultivationChainKind.Recv); Assert.Equal(CultivationAttemptCoordinatorStatus.Unavailable, mismatch.Status); Assert.Equal("cultivation-attempt-kind-mismatch", mismatch.Reason); Assert.Null(mismatch.State); Assert.Equal(r.State, new CultivationAttemptFileStore(path, new FileSystemLedgerStorage()).Read().State);
            var flight = restarted.MarkInFlight(CultivationChainKind.Start); Assert.Equal(CultivationAttemptCoordinatorStatus.Applied, flight.Status); Assert.Equal(CultivationAttemptPhase.InFlight, flight.State!.Phase);
            var confirmed = restarted.Settle(CultivationChainKind.Start, CultivationAttemptOutcome.Confirmed); Assert.Equal(CultivationAttemptCoordinatorStatus.Applied, confirmed.Status); Assert.Equal(CultivationAttemptPhase.Confirmed, confirmed.State!.Phase); Assert.Null(confirmed.State.PendingFlowerId);
            var round = restarted.RollRound(CultivationChainKind.Start); Assert.Equal(CultivationAttemptCoordinatorStatus.Applied, round.Status); Assert.Equal(0, round.State!.AttemptsThisRound); Assert.Equal(1, round.State.AttemptsToday);
            var second = restarted.Reserve(CultivationChainKind.Start, 1302); Assert.Equal(CultivationAttemptCoordinatorStatus.Applied, second.Status); Assert.Equal(2, second.State!.AttemptsToday);
            Assert.Equal(CultivationAttemptCoordinatorStatus.Applied, restarted.MarkInFlight(CultivationChainKind.Start).Status);
            var confirmedAgain = restarted.Settle(CultivationChainKind.Start, CultivationAttemptOutcome.Confirmed); Assert.Equal(CultivationAttemptCoordinatorStatus.Applied, confirmedAgain.Status); Assert.Equal(2, confirmedAgain.State!.AttemptsToday);
            Assert.Equal(CultivationAttemptCoordinatorStatus.Applied, restarted.RollRound(CultivationChainKind.Start).Status); var day = restarted.RollDay(CultivationChainKind.Start); Assert.Equal(CultivationAttemptCoordinatorStatus.Applied, day.Status); Assert.Equal(0, day.State!.AttemptsToday); Assert.Equal(0, day.State.AttemptsThisRound);
            Assert.Equal(day.State, new CultivationAttemptFileStore(path, new FileSystemLedgerStorage()).Read().State); Assert.True(PersistentLockReleasedProbe.IsReleased(path)); Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Unknown_and_business_rejected_states_are_not_rewritten_or_automatically_cleared()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "attempt.json");
        try
        {
            var coord = new CultivationAttemptCoordinator(new CultivationAttemptFileStore(path, new FileSystemLedgerStorage()));
            coord.Reserve(CultivationChainKind.Start, 1401); coord.MarkInFlight(CultivationChainKind.Start); var unknown = coord.Settle(CultivationChainKind.Start, CultivationAttemptOutcome.Unknown); Assert.Equal(CultivationAttemptCoordinatorStatus.Applied, unknown.Status); Assert.Equal(CultivationAttemptPhase.Unknown, unknown.State!.Phase); var before = File.ReadAllText(path);
            foreach (var result in new[] { coord.Reserve(CultivationChainKind.Start, 1402), coord.MarkInFlight(CultivationChainKind.Start), coord.Settle(CultivationChainKind.Start, CultivationAttemptOutcome.Confirmed), coord.RollRound(CultivationChainKind.Start), coord.RollDay(CultivationChainKind.Start) })
            { Assert.Equal(CultivationAttemptCoordinatorStatus.Rejected, result.Status); Assert.Equal(unknown.State, result.State); }
            Assert.Equal(before, File.ReadAllText(path));
            File.Delete(path); var fresh = new CultivationAttemptCoordinator(new CultivationAttemptFileStore(path, new FileSystemLedgerStorage())); fresh.Reserve(CultivationChainKind.Recv, 1501); fresh.MarkInFlight(CultivationChainKind.Recv); var business = fresh.Settle(CultivationChainKind.Recv, CultivationAttemptOutcome.BusinessRejected); Assert.Equal(CultivationAttemptCoordinatorStatus.Applied, business.Status); Assert.Equal(CultivationAttemptPhase.BusinessRejected, business.State!.Phase); var retained = File.ReadAllText(path);
            Assert.Equal("cultivation-attempt-not-idle-or-unresolved", fresh.Reserve(CultivationChainKind.Recv, 1502).Reason); Assert.Equal("cultivation-attempt-not-idle-prevents-day-roll", fresh.RollDay(CultivationChainKind.Recv).Reason); Assert.Equal(retained, File.ReadAllText(path));
            var rolled = fresh.RollRound(CultivationChainKind.Recv); Assert.Equal(CultivationAttemptCoordinatorStatus.Applied, rolled.Status); var next = fresh.Reserve(CultivationChainKind.Recv, 1502); Assert.Equal(CultivationAttemptCoordinatorStatus.Applied, next.Status); Assert.Equal(2, next.State!.AttemptsToday);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Invalid_kind_missing_rejections_busy_lease_and_corrupt_store_fail_without_creating_or_overwriting()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "nested", "attempt.json");
        try
        {
            var store = new CultivationAttemptFileStore(path, new FileSystemLedgerStorage()); var coord = new CultivationAttemptCoordinator(store);
            foreach (var bad in new[] { (CultivationChainKind)99, (CultivationChainKind)(-1) }) { var r = coord.Reserve(bad, 1); Assert.Equal(CultivationAttemptCoordinatorStatus.Rejected, r.Status); Assert.Equal("cultivation-attempt-kind-invalid", r.Reason); Assert.Null(r.State); }
            Assert.False(Directory.Exists(Path.GetDirectoryName(Path.GetDirectoryName(path)!)));
            var emptyMark = coord.MarkInFlight(CultivationChainKind.Start); Assert.Equal(CultivationAttemptCoordinatorStatus.Rejected, emptyMark.Status); Assert.Equal("cultivation-attempt-not-pending", emptyMark.Reason); Assert.False(File.Exists(path));
            var idleRoll = coord.RollRound(CultivationChainKind.Start); Assert.Equal(CultivationAttemptCoordinatorStatus.Applied, idleRoll.Status); Assert.Equal("cultivation-attempt-round-rolled", idleRoll.Reason); Assert.False(File.Exists(path));
            Assert.Equal("cultivation-attempt-flower-invalid", coord.Reserve(CultivationChainKind.Start, 0).Reason); Assert.False(File.Exists(path));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!); var unsupported = "{\"version\":2,\"kind\":0,\"attemptsToday\":0,\"attemptsThisRound\":0,\"pendingFlowerId\":null,\"phase\":0}"; File.WriteAllText(path, unsupported);
            var badFile = coord.Reserve(CultivationChainKind.Start, 1601); Assert.Equal(CultivationAttemptCoordinatorStatus.Unavailable, badFile.Status); Assert.Equal("cultivation-attempt-version-unsupported", badFile.Reason); Assert.Null(badFile.State); Assert.Equal(unsupported, File.ReadAllText(path)); File.Delete(path);
            using (var held = store.TryAcquireExclusiveLease(out _)) { var busy = new CultivationAttemptCoordinator(new CultivationAttemptFileStore(path, new FileSystemLedgerStorage())).Reserve(CultivationChainKind.Start, 1601); Assert.Equal(CultivationAttemptCoordinatorStatus.Unavailable, busy.Status); Assert.Equal("cultivation-attempt-lock-busy", busy.Reason); Assert.False(File.Exists(path)); }
            Assert.Equal(CultivationAttemptCoordinatorStatus.Applied, coord.Reserve(CultivationChainKind.Start, 1601).Status); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }
}
