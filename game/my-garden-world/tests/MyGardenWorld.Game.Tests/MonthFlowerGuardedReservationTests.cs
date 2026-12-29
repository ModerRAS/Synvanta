using MyGardenWorld.Game.VipTiming;
using MyGardenWorld.Rules.VipTiming;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class MonthFlowerGuardedReservationTests
{
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "mygarden-monthflower-guarded-" + Guid.NewGuid().ToString("N"));
    private static MonthFlowerPurchaseEvidence Ready() => new(true, 401, 168, VipFactState.Yes, VipFactState.Yes, 0, VipFactState.Yes, 168, 0, MonthFlowerLedgerStatus.Clean);

    [Fact]
    public void Disabled_or_incomplete_facts_leave_no_lock_or_ledger_and_eligible_clean_facts_leave_one_pending_reservation()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "nested", "attempts.json");
        try
        {
            var store = new MonthFlowerAttemptFileStore(path, new FileSystemLedgerStorage());
            var disabled = MonthFlowerGuardedReservation.Reserve(new(), Ready(), store);
            Assert.Equal(MonthFlowerReservationStatus.Ineligible, disabled.Status); Assert.Equal("month-flower-purchase-disabled", disabled.Reason); Assert.Null(disabled.State); Assert.False(disabled.Eligibility!.Eligible); Assert.False(Directory.Exists(Path.GetDirectoryName(Path.GetDirectoryName(path)!)));
            Assert.Equal("month-flower-snapshot-not-fresh", MonthFlowerGuardedReservation.Reserve(new(true), Ready() with { SnapshotFresh = false }, store).Reason); Assert.False(Directory.Exists(Path.GetDirectoryName(Path.GetDirectoryName(path)!)));
            var reserved = MonthFlowerGuardedReservation.Reserve(new(true, 168, 401), Ready() with { LedgerStatus = MonthFlowerLedgerStatus.Corrupt }, store);
            Assert.Equal(MonthFlowerReservationStatus.Reserved, reserved.Status); Assert.Equal("month-flower-attempt-reserved-in-memory", reserved.Reason); Assert.True(reserved.Eligibility!.Eligible); Assert.Equal(MonthFlowerLedgerStatus.Clean, reserved.ProjectedLedgerStatus); Assert.Equal(1, reserved.State!.AttemptsThisCycle); Assert.Equal(401, reserved.State.PendingFlowerId); Assert.Equal(MonthFlowerPendingPhase.Pending, reserved.State.PendingPhase);
            Assert.Equal(reserved.State, store.Read().State); Assert.True(PersistentLockReleasedProbe.IsReleased(path)); Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp"));
            var again = MonthFlowerGuardedReservation.Reserve(new(true, 168, 401), Ready(), store);
            Assert.Equal(MonthFlowerReservationStatus.Ineligible, again.Status); Assert.Equal("month-flower-cycle-attempt-limit-or-invalid", again.Reason); Assert.Equal(MonthFlowerLedgerStatus.Pending, again.ProjectedLedgerStatus); Assert.Equal(reserved.State, again.State); Assert.Equal(reserved.State, store.Read().State);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Stored_confirmed_or_pending_wins_over_caller_status_and_bad_evidence_cannot_write()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "attempts.json");
        try
        {
            var store = new MonthFlowerAttemptFileStore(path, new FileSystemLedgerStorage()); var flight = MonthFlowerAttemptRules.MarkInFlight(MonthFlowerAttemptRules.Reserve(MonthFlowerAttemptRules.Empty, 401).State).State; store.Write(flight); var before = File.ReadAllText(path);
            var blocked = MonthFlowerGuardedReservation.Reserve(new(true), Ready(), store); Assert.Equal(MonthFlowerReservationStatus.Ineligible, blocked.Status); Assert.Equal(MonthFlowerLedgerStatus.InFlight, blocked.ProjectedLedgerStatus); Assert.Equal(flight, blocked.State); Assert.Equal(before, File.ReadAllText(path));
            var unknown = MonthFlowerAttemptRules.Settle(flight, MonthFlowerAttemptOutcome.Unknown).State; store.Write(unknown); var unknownBefore = File.ReadAllText(path);
            var sticky = MonthFlowerGuardedReservation.Reserve(new(true), Ready(), store); Assert.Equal(MonthFlowerReservationStatus.Ineligible, sticky.Status); Assert.Equal(MonthFlowerLedgerStatus.DeliveryUnknown, sticky.ProjectedLedgerStatus); Assert.Equal(unknownBefore, File.ReadAllText(path));
            var confirmed = MonthFlowerAttemptRules.Settle(flight, MonthFlowerAttemptOutcome.Confirmed).State; store.Write(confirmed); var confirmedBefore = File.ReadAllText(path);
            Assert.Equal(MonthFlowerLedgerStatus.ConfirmedCurrentFlower, MonthFlowerGuardedReservation.Reserve(new(true), Ready() with { LedgerStatus = MonthFlowerLedgerStatus.Clean }, store).ProjectedLedgerStatus); Assert.Equal(confirmedBefore, File.ReadAllText(path));
            File.Delete(path);
            foreach (var bad in new[] { Ready() with { OfferPriceYuanbao = 169, YuanbaoBalance = 300 }, Ready() with { YuanbaoBalance = 167 }, Ready() with { VipActive = VipFactState.No }, Ready() with { OfferInSale = VipFactState.Unknown }, Ready() with { BuyCount = 1 }, Ready() with { SnapshotFresh = false }, Ready() with { FlowerId = 402 } })
            { var r = MonthFlowerGuardedReservation.Reserve(new(true, 168, 401), bad, store); Assert.Equal(MonthFlowerReservationStatus.Ineligible, r.Status); Assert.False(r.Eligibility!.Eligible); Assert.False(File.Exists(path)); }
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Invalid_storage_or_busy_lease_is_unavailable_and_does_not_overwrite_or_reserve()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "attempts.json");
        try
        {
            Assert.Equal("month-flower-evidence-missing", MonthFlowerGuardedReservation.Reserve(new(true), null, null).Reason);
            Assert.Equal("month-flower-attempt-store-missing", MonthFlowerGuardedReservation.Reserve(new(true), Ready(), null).Reason);
            var store = new MonthFlowerAttemptFileStore(path, new FileSystemLedgerStorage()); Directory.CreateDirectory(dir); var unsupported = "{\"version\":2,\"attemptsThisCycle\":0,\"confirmedFlowerId\":null,\"pendingFlowerId\":null,\"pendingPhase\":0}"; File.WriteAllText(path, unsupported);
            var broken = MonthFlowerGuardedReservation.Reserve(new(true), Ready(), store); Assert.Equal(MonthFlowerReservationStatus.Unavailable, broken.Status); Assert.Equal("month-flower-attempt-version-unsupported", broken.Reason); Assert.Null(broken.State); Assert.Equal(unsupported, File.ReadAllText(path));
            File.Delete(path); using (var lease = store.TryAcquireExclusiveLease(out _))
            { Assert.NotNull(lease); var busy = MonthFlowerGuardedReservation.Reserve(new(true), Ready(), new MonthFlowerAttemptFileStore(path, new FileSystemLedgerStorage())); Assert.Equal(MonthFlowerReservationStatus.Unavailable, busy.Status); Assert.Equal("month-flower-attempt-lock-busy", busy.Reason); Assert.False(File.Exists(path)); }
            Assert.True(PersistentLockReleasedProbe.IsReleased(path)); Assert.Equal(MonthFlowerReservationStatus.Reserved, MonthFlowerGuardedReservation.Reserve(new(true), Ready(), store).Status); Assert.Equal(MonthFlowerAttemptCoordinatorStatus.Applied, new MonthFlowerAttemptCoordinator(store).MarkInFlight().Status);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }
}
