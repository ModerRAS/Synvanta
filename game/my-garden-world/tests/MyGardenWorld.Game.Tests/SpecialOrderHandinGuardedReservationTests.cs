using MyGardenWorld.Game.SpecialOrders;
using MyGardenWorld.Rules.PalaceOrders;
using MyGardenWorld.Rules.SpecialOrders;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class SpecialOrderHandinGuardedReservationTests
{
    private static readonly SpecialOrderSubmissionPolicy On = new(true);
    private static readonly SpecialOrderSharedBoardFacts Board = new(0, 0, 0, 0, 0);
    private static SpecialOrderSubmissionEvidence Ready(SpecialOrderKind kind = SpecialOrderKind.Satin) => new(kind, true, PalaceOrderFact.Yes, PalaceOrderFact.Yes, PalaceOrderFact.No, 20, 20, false, true, true, false);
    private static SpecialOrderFingerprint Fp(long npc = 1) => SpecialOrderStockFreezeRules.TryCreateFingerprint(npc, 2, 3, 1000, new long[] { 10, 20 })!;
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "mygarden-handin-guarded-" + Guid.NewGuid().ToString("N"));
    private static SpecialOrderHandinAttemptCoordinatorResult Reserve(SpecialOrderHandinAttemptCoordinator c, long id = 7, SpecialOrderSubmissionPolicy? policy = null, SpecialOrderSubmissionEvidence? evidence = null, SpecialOrderFingerprint? fp = null, SpecialOrderStockFreeze? freeze = null, long? inventory = null, SpecialOrderSharedBoardFacts? board = null) => c.AdmitAndReserve(id, policy ?? On, evidence ?? Ready(), freeze, fp ?? Fp(), inventory, board ?? Board);

    [Fact]
    public void Admitted_green_inputs_persist_exactly_one_pending_intent_without_marking_flight_or_sending()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "nested", "attempts.json");
        try
        {
            var store = new SpecialOrderHandinAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = new SpecialOrderHandinAttemptCoordinator(store);
            var reserved = Reserve(coordinator, 7);
            Assert.Equal(SpecialOrderHandinAttemptCoordinatorStatus.Applied, reserved.Status); Assert.Equal("special-handin-attempt-reserved-in-memory", reserved.Reason);
            var entry = reserved.Ledger!.Entries.Single(); Assert.Equal(7, entry.AttemptId); Assert.Equal(SpecialOrderKind.Satin, entry.Kind); Assert.Equal(SpecialOrderHandinAttemptPhase.Pending, entry.Phase); Assert.True(SpecialOrderStockFreezeRules.Matches(Fp(), entry.Fingerprint));
            var restarted = new SpecialOrderHandinAttemptCoordinator(new SpecialOrderHandinAttemptFileStore(path, new FileSystemLedgerStorage())); var persisted = restarted.Inspect();
            Assert.Equal(SpecialOrderHandinAttemptCoordinatorStatus.Observed, persisted.Status); Assert.Equal(reserved.Ledger, persisted.Ledger); Assert.Equal(SpecialOrderHandinAttemptPhase.Pending, persisted.Ledger!.Entries.Single().Phase);
            var repeat = Reserve(restarted, 7); Assert.Equal(SpecialOrderHandinAttemptCoordinatorStatus.Rejected, repeat.Status); Assert.Equal("special-handin-attempt-order-already-recorded", repeat.Reason); Assert.Equal(reserved.Ledger, repeat.Ledger); Assert.Equal(reserved.Ledger, store.Read().Ledger);
            var parallel = Reserve(restarted, 8, evidence: Ready(SpecialOrderKind.Decorate), fp: Fp(npc: 9)); Assert.Equal(SpecialOrderHandinAttemptCoordinatorStatus.Rejected, parallel.Status); Assert.Equal("special-handin-attempt-unresolved-blocks", parallel.Reason); Assert.Equal(reserved.Ledger, parallel.Ledger);
            Assert.Equal(reserved.Ledger, store.Read().Ledger); Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp")); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Rejected_admission_or_invalid_attempt_id_never_reserves_and_terminal_same_key_still_blocks_while_other_candidate_can_reserve()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "attempts.json");
        try
        {
            var store = new SpecialOrderHandinAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = new SpecialOrderHandinAttemptCoordinator(store);
            Assert.Equal("special-order-submission-disabled", Reserve(coordinator, 1, policy: new()).Reason);
            Assert.Equal("special-order-video-or-unknown-not-handin-eligible", Reserve(coordinator, 1, evidence: Ready() with { IsVideo = PalaceOrderFact.Yes }).Reason);
            var missingFp = coordinator.AdmitAndReserve(1, On, Ready(), null, null, null, Board); Assert.Equal(SpecialOrderHandinAttemptCoordinatorStatus.Rejected, missingFp.Status); Assert.Equal("special-handin-admission-fingerprint-invalid", missingFp.Reason);
            var boardStop = Reserve(coordinator, 1, board: new SpecialOrderSharedBoardFacts(49, 0, 0, 0, 0)); Assert.Equal(SpecialOrderHandinAttemptCoordinatorStatus.Rejected, boardStop.Status); Assert.Equal("shared-board-stop-point", boardStop.Reason);
            var freeze = SpecialOrderStockFreezeRules.TryRecordShortage(Fp(), 10, 3); Assert.Equal("special-stock-inventory-not-above-error", Reserve(coordinator, 1, freeze: freeze, inventory: 3).Reason);
            var badId = Reserve(coordinator, 0); Assert.Equal(SpecialOrderHandinAttemptCoordinatorStatus.Rejected, badId.Status); Assert.Equal("special-handin-attempt-id-invalid", badId.Reason); Assert.Empty(badId.Ledger!.Entries); Assert.False(File.Exists(path));
            var first = Reserve(coordinator, 7); Assert.Equal(SpecialOrderHandinAttemptCoordinatorStatus.Applied, first.Status);
            Assert.Equal(SpecialOrderHandinAttemptCoordinatorStatus.Applied, coordinator.MarkInFlight(7).Status); Assert.Equal(SpecialOrderHandinAttemptCoordinatorStatus.Applied, coordinator.SettleInFlight(7, SpecialOrderHandinOutcome.BusinessRejected).Status);
            var sameKey = Reserve(coordinator, 8); Assert.Equal(SpecialOrderHandinAttemptCoordinatorStatus.Rejected, sameKey.Status); Assert.Equal("special-handin-attempt-order-already-recorded", sameKey.Reason); Assert.Equal(SpecialOrderHandinAttemptPhase.BusinessRejected, sameKey.Ledger!.Entries.Single().Phase);
            var otherKey = Reserve(coordinator, 8, fp: Fp(npc: 9)); Assert.Equal(SpecialOrderHandinAttemptCoordinatorStatus.Applied, otherKey.Status); Assert.Equal(2, otherKey.Ledger!.Entries.Length); Assert.Equal(new long[] { 7, 8 }, otherKey.Ledger.Entries.Select(e => e.AttemptId)); Assert.Equal(SpecialOrderHandinAttemptPhase.Pending, otherKey.Ledger.Entries.Last().Phase);
            Assert.Equal(otherKey.Ledger, new SpecialOrderHandinAttemptCoordinator(new SpecialOrderHandinAttemptFileStore(path, new FileSystemLedgerStorage())).Inspect().Ledger);
            Assert.Empty(Directory.GetFiles(dir, "*.tmp")); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Busy_or_corrupt_state_is_unavailable_and_write_failure_is_not_applied_or_reported_as_durable_reservation()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "attempts.json");
        try
        {
            var store = new SpecialOrderHandinAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = new SpecialOrderHandinAttemptCoordinator(store);
            store.Write(SpecialOrderHandinAttemptLedger.Empty);
            using (var lease = store.TryAcquireExclusiveLease(out var leaseError))
            {
                Assert.Null(leaseError); Assert.NotNull(lease); var busy = Reserve(coordinator); Assert.Equal(SpecialOrderHandinAttemptCoordinatorStatus.Unavailable, busy.Status); Assert.Equal("special-handin-attempt-file-lock-busy", busy.Reason); Assert.Null(busy.Ledger);
            }
            Assert.Equal(SpecialOrderHandinAttemptLedger.Empty, store.Read().Ledger);
            const string corrupt = "{\"version\":1,\"entries\":[null]}"; File.WriteAllText(path, corrupt); var broken = Reserve(coordinator); Assert.Equal(SpecialOrderHandinAttemptCoordinatorStatus.Unavailable, broken.Status); Assert.Equal("special-handin-attempt-schema-invalid", broken.Reason); Assert.Null(broken.Ledger); Assert.Equal(corrupt, File.ReadAllText(path));
            store.Write(SpecialOrderHandinAttemptLedger.Empty); File.SetAttributes(path, FileAttributes.ReadOnly);
            var failed = Reserve(coordinator, 11); Assert.Equal(SpecialOrderHandinAttemptCoordinatorStatus.PersistenceFailed, failed.Status); Assert.Equal("special-handin-attempt-persist-failed", failed.Reason); Assert.Null(failed.Ledger);
            Assert.Equal(SpecialOrderHandinAttemptLedger.Empty, coordinator.Inspect().Ledger); Assert.Empty(Directory.GetFiles(dir, "*.tmp")); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
            File.SetAttributes(path, FileAttributes.Normal); var recovered = Reserve(coordinator, 11); Assert.Equal(SpecialOrderHandinAttemptCoordinatorStatus.Applied, recovered.Status); Assert.Equal(SpecialOrderHandinAttemptPhase.Pending, recovered.Ledger!.Entries.Single().Phase);
        }
        finally { if (File.Exists(path)) File.SetAttributes(path, FileAttributes.Normal); if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }
}