using MyGardenWorld.Game.SpecialOrders;
using MyGardenWorld.Rules.PalaceOrders;
using MyGardenWorld.Rules.SpecialOrders;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class SpecialOrderHandinAdmissionFilePreflightTests
{
    private static readonly SpecialOrderSubmissionPolicy On = new(true);
    private static SpecialOrderSubmissionEvidence Ready(SpecialOrderKind kind = SpecialOrderKind.Satin) => new(kind, true, PalaceOrderFact.Yes, PalaceOrderFact.Yes, PalaceOrderFact.No, 20, 20, false, true, true, false);
    private static SpecialOrderFingerprint Fp(long npc = 1) => SpecialOrderStockFreezeRules.TryCreateFingerprint(npc, 2, 3, 1000, new long[] { 10, 20 })!;
    private static readonly SpecialOrderSharedBoardFacts Board = new(0, 0, 0, 0, 0);
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "mygarden-handin-admission-" + Guid.NewGuid().ToString("N"));
    private static SpecialOrderHandinAdmissionFileResult Read(SpecialOrderHandinAdmissionFilePreflight preflight, SpecialOrderSubmissionPolicy? policy = null, SpecialOrderSubmissionEvidence? evidence = null, SpecialOrderFingerprint? fp = null) => preflight.Evaluate(policy ?? On, evidence ?? Ready(), null, fp ?? Fp(), null, Board);

    [Fact]
    public void Persisted_pending_and_terminal_attempts_affect_only_the_candidate_they_record_or_block_and_reads_never_write()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "nested", "attempts.json");
        try
        {
            var store = new SpecialOrderHandinAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = new SpecialOrderHandinAttemptCoordinator(store); var preflight = new SpecialOrderHandinAdmissionFilePreflight(store);
            var green = Read(preflight); Assert.Equal(SpecialOrderHandinAdmissionFileStatus.Candidate, green.Status); Assert.Equal("special-handin-admission-further-checks-candidate", green.Reason); Assert.Equal(SpecialOrderHandinAttemptLedger.Empty, green.Ledger); Assert.True(PersistentLockReleasedProbe.IsReleased(path)); Assert.False(File.Exists(path));
            Assert.Equal(SpecialOrderHandinAttemptCoordinatorStatus.Applied, coordinator.Reserve(1, SpecialOrderKind.Satin, Fp()).Status);
            var blockedSame = Read(preflight); Assert.Equal(SpecialOrderHandinAdmissionFileStatus.Rejected, blockedSame.Status); Assert.Equal("special-handin-attempt-order-already-recorded", blockedSame.Reason); Assert.Equal(SpecialOrderHandinAttemptPhase.Pending, blockedSame.Ledger!.Entries.Single().Phase);
            var blockedOther = Read(preflight, evidence: Ready(SpecialOrderKind.Decorate), fp: Fp(npc: 9)); Assert.Equal(SpecialOrderHandinAdmissionFileStatus.Rejected, blockedOther.Status); Assert.Equal("special-handin-attempt-unresolved-blocks", blockedOther.Reason);
            Assert.Equal(SpecialOrderHandinAttemptCoordinatorStatus.Applied, coordinator.MarkInFlight(1).Status); var rejected = coordinator.SettleInFlight(1, SpecialOrderHandinOutcome.BusinessRejected); Assert.Equal(SpecialOrderHandinAttemptCoordinatorStatus.Applied, rejected.Status); var persisted = store.Read().Ledger!;
            var sameRetry = Read(preflight); Assert.Equal(SpecialOrderHandinAdmissionFileStatus.Rejected, sameRetry.Status); Assert.Equal("special-handin-attempt-order-already-recorded", sameRetry.Reason); Assert.Equal(SpecialOrderHandinAttemptPhase.BusinessRejected, sameRetry.Ledger!.Entries.Single().Phase);
            var otherKind = Read(preflight, evidence: Ready(SpecialOrderKind.Decorate)); Assert.Equal(SpecialOrderHandinAdmissionFileStatus.Candidate, otherKind.Status); Assert.Equal(persisted, otherKind.Ledger); Assert.Equal(persisted, store.Read().Ledger);
            var otherFp = Read(preflight, fp: Fp(npc: 8)); Assert.Equal(SpecialOrderHandinAdmissionFileStatus.Candidate, otherFp.Status); Assert.Equal(persisted, store.Read().Ledger); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void All_preflight_rejections_keep_pure_reason_and_may_leave_existing_legal_ledger_unchanged_without_guard_bypass()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "attempts.json");
        try
        {
            var store = new SpecialOrderHandinAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = new SpecialOrderHandinAttemptCoordinator(store); var preflight = new SpecialOrderHandinAdmissionFilePreflight(store);
            var pending = coordinator.Reserve(1, SpecialOrderKind.Satin, Fp()); var original = File.ReadAllText(path);
            Assert.Equal("special-order-submission-disabled", Read(preflight, policy: new()).Reason); Assert.Equal("special-order-video-or-unknown-not-handin-eligible", Read(preflight, evidence: Ready() with { IsVideo = PalaceOrderFact.Yes }).Reason);
            Assert.Equal("special-order-pending-blocks", Read(preflight, evidence: Ready() with { PendingBlocks = true }).Reason); Assert.Equal("special-order-inventory-insufficient", Read(preflight, evidence: Ready() with { AvailableInventory = 0 }).Reason);
            Assert.Equal("special-handin-admission-fingerprint-invalid", preflight.Evaluate(On, Ready(), null, null, null, Board).Reason); Assert.Equal(SpecialOrderHandinAdmissionFileStatus.Rejected, preflight.Evaluate(On, Ready(), null, null, null, Board).Status);
            var freeze = SpecialOrderStockFreezeRules.TryRecordShortage(Fp(), 10, 3); var frozen = preflight.Evaluate(On, Ready(), freeze, Fp(), 3, Board); Assert.Equal(SpecialOrderHandinAdmissionFileStatus.Rejected, frozen.Status); Assert.Equal("special-stock-inventory-not-above-error", frozen.Reason); Assert.Equal(pending.Ledger, frozen.Ledger);
            var boardStop = preflight.Evaluate(On, Ready(), null, Fp(), null, new SpecialOrderSharedBoardFacts(49, 0, 0, 0, 0)); Assert.Equal(SpecialOrderHandinAdmissionFileStatus.Rejected, boardStop.Status); Assert.Equal("shared-board-stop-point", boardStop.Reason);
            Assert.Equal(original, File.ReadAllText(path)); Assert.Equal(pending.Ledger, store.Read().Ledger); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Missing_broken_busy_or_read_only_attempt_state_is_unavailable_or_readable_without_rewrite_or_authorization()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "attempts.json");
        try
        {
            Assert.Throws<ArgumentNullException>(() => new SpecialOrderHandinAdmissionFilePreflight(null!));
            var store = new SpecialOrderHandinAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = new SpecialOrderHandinAttemptCoordinator(store); var preflight = new SpecialOrderHandinAdmissionFilePreflight(store);
            Assert.Equal(SpecialOrderHandinAttemptCoordinatorStatus.Applied, coordinator.Reserve(1, SpecialOrderKind.Decorate, Fp(npc: 8)).Status);
            using (var lease = store.TryAcquireExclusiveLease(out var leaseError))
            {
                Assert.Null(leaseError); Assert.NotNull(lease); var busy = Read(preflight); Assert.Equal(SpecialOrderHandinAdmissionFileStatus.AttemptStateUnavailable, busy.Status); Assert.Equal("special-handin-attempt-file-lock-busy", busy.Reason); Assert.Null(busy.Ledger);
                Assert.Equal(SpecialOrderHandinAdmissionFileStatus.AttemptStateUnavailable, Read(preflight, policy: new()).Status);
            }
            Assert.Equal(SpecialOrderHandinAttemptCoordinatorStatus.Applied, coordinator.MarkInFlight(1).Status);
            Assert.Equal(SpecialOrderHandinAttemptCoordinatorStatus.Applied, coordinator.SettleInFlight(1, SpecialOrderHandinOutcome.Confirmed).Status);
            var before = File.ReadAllText(path); File.SetAttributes(path, FileAttributes.ReadOnly);
            var readOnly = Read(preflight); Assert.Equal(SpecialOrderHandinAdmissionFileStatus.Candidate, readOnly.Status); Assert.Equal("special-handin-admission-further-checks-candidate", readOnly.Reason); Assert.Equal(before, File.ReadAllText(path)); Assert.True(PersistentLockReleasedProbe.IsReleased(path)); File.SetAttributes(path, FileAttributes.Normal);
            const string corrupt = "{\"version\":1,\"entries\":[null]}"; File.WriteAllText(path, corrupt); var broken = Read(preflight); Assert.Equal(SpecialOrderHandinAdmissionFileStatus.AttemptStateUnavailable, broken.Status); Assert.Equal("special-handin-attempt-schema-invalid", broken.Reason); Assert.Null(broken.Ledger); Assert.Equal(corrupt, File.ReadAllText(path));
            File.WriteAllText(path, ""); var empty = Read(preflight); Assert.Equal(SpecialOrderHandinAdmissionFileStatus.AttemptStateUnavailable, empty.Status); Assert.Equal("special-handin-attempt-json-empty", empty.Reason); Assert.Equal("", File.ReadAllText(path));
        }
        finally { if (File.Exists(path)) File.SetAttributes(path, FileAttributes.Normal); if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }
}