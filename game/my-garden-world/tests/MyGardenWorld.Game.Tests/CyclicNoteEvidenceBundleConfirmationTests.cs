using System.Collections.Immutable;
using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Rules.CyclicStory;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class CyclicNoteEvidenceBundleConfirmationTests
{
    private static readonly CyclicNoteRewardPolicy On = new(true);
    private static readonly string Period = " note day ";
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "mygarden-note-evidence-bundle-confirm-" + Guid.NewGuid().ToString("N"));
    private static CyclicNoteTaskSlot S(long id, CyclicNoteFact claimed = CyclicNoteFact.No, CyclicNoteFact done = CyclicNoteFact.Yes, CyclicNoteFact ready = CyclicNoteFact.Yes) => new(id, done, ready, claimed);
    private static CyclicNoteRewardReadModel Model(params CyclicNoteTaskSlot[] slots) => new(true, 4002, 2, 99, true, true, true, true, true, slots.ToImmutableArray());
    private static CyclicNoteRewardReadModel Before() => Model(S(11), S(22, done: CyclicNoteFact.No), S(33));
    private static CyclicNoteRewardReadModel After() => Model(S(11, claimed: CyclicNoteFact.Yes), S(22, done: CyclicNoteFact.No), S(33));
    private static CyclicNoteAttemptKey K() => new(99, Period, 11);
    private static CyclicNoteRewardClaimEvidence Evidence() => new(7, K(), Before(), After(), true, true);
    private static CyclicNoteAttemptCoordinator Seed(CyclicNoteAttemptFileStore store, bool inFlight, out CyclicNoteAttemptLedger ledger)
    {
        var coordinator = new CyclicNoteAttemptCoordinator(store); var admitted = coordinator.AdmitAndReserveFirst(7, On, Before(), Period); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, admitted.Status); ledger = Assert.IsType<CyclicNoteAttemptLedger>(admitted.Ledger);
        if (inFlight) { var started = coordinator.MarkInFlightIfStillEligible(7, On, Before(), Period); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, started.Status); ledger = Assert.IsType<CyclicNoteAttemptLedger>(started.Ledger); }
        return coordinator;
    }
    private static void AssertNoChanged(CyclicNoteAttemptCoordinatorResult result, string reason, CyclicNoteAttemptLedger ledger) { Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Rejected, result.Status); Assert.Equal(reason, result.Reason); Assert.Equal(ledger, result.Ledger); }

    [Fact]
    public void Decoded_file_bundle_binds_to_actual_inflight_confirms_once_and_leaves_evidence_sidecar_untouched_without_reconfirming_terminal()
    {
        var root = TempDir(); var path = Path.Combine(root, "attempts.json"); var evidencePath = Path.Combine(root, "evidence", "bundle.json"); Directory.CreateDirectory(root);
        try
        {
            var store = new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = Seed(store, inFlight: true, out var inFlight); var evidence = Evidence(); var evidenceStore = new CyclicNoteRewardEvidenceFileStore(evidencePath, new FileSystemLedgerStorage()); evidenceStore.Write(evidence); var evidenceRaw = File.ReadAllText(evidencePath); var decoded = Assert.IsType<CyclicNoteRewardClaimEvidence>(evidenceStore.Read().Evidence); Assert.Equal(7, decoded.AttemptId);
            var result = coordinator.ConfirmInFlightFromEvidence(decoded); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, result.Status); Assert.Equal("cyclic-note-attempt-confirmed", result.Reason); var done = Assert.IsType<CyclicNoteAttemptLedger>(result.Ledger); var entry = Assert.Single(done.Entries); Assert.Equal(7, entry.AttemptId); Assert.Equal(K(), entry.Key); Assert.Equal(CyclicNoteAttemptPhase.Confirmed, entry.Phase); Assert.Equal(evidenceRaw, File.ReadAllText(evidencePath));
            var restarted = new CyclicNoteAttemptCoordinator(new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage())); var inspected = restarted.Inspect(); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Observed, inspected.Status); Assert.Equal(done, inspected.Ledger); var doneRaw = File.ReadAllText(path);
            AssertNoChanged(restarted.ConfirmInFlightFromEvidence(decoded), "cyclic-note-evidence-attempt-not-awaiting-confirmation", done); Assert.Equal(doneRaw, File.ReadAllText(path)); Assert.True(PersistentLockReleasedProbe.IsReleased(path)); Assert.True(PersistentLockReleasedProbe.IsReleased(evidencePath)); Assert.Empty(Directory.GetFiles(root, "*.tmp"));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Invalid_bundle_key_mismatches_unmet_thresholds_and_pending_never_confirm_or_alter_the_real_inflight_ledger()
    {
        var root = TempDir(); var path = Path.Combine(root, "attempts.json"); Directory.CreateDirectory(root);
        try
        {
            var store = new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = Seed(store, inFlight: true, out var inFlight); var original = File.ReadAllText(path); var evidence = Evidence();
            var checks = new (CyclicNoteRewardClaimEvidence? Evidence, string Reason)[]
            {
                (null, "cyclic-note-evidence-bundle-invalid"), (evidence with { AttemptId = 0 }, "cyclic-note-evidence-bundle-invalid"), (evidence with { Before = Before() with { Slots = ImmutableArray.Create(S(11)) } }, "cyclic-note-evidence-bundle-invalid"),
                (evidence with { Key = new(99, "other-day", 11) }, "cyclic-note-evidence-key-mismatch"), (evidence with { Key = new(99, Period, 33) }, "cyclic-note-evidence-key-mismatch"),
                (evidence with { AttemptId = 8 }, "cyclic-note-evidence-attempt-not-found"), (evidence with { EvidenceIndependentOfClaim = false }, "cyclic-note-confirmation-evidence-not-independent"), (evidence with { AttributionExclusiveToThisAttempt = false }, "cyclic-note-confirmation-attribution-unproven"),
                (evidence with { After = After() with { AuthoritativeSnapshotConfirmed = false } }, "cyclic-note-confirmation-snapshot-not-trusted"), (evidence with { After = Before() }, "cyclic-note-confirmation-claimed-state-unconfirmed"),
            };
            foreach (var check in checks) AssertNoChanged(coordinator.ConfirmInFlightFromEvidence(check.Evidence), check.Reason, inFlight);
            Assert.Equal(original, File.ReadAllText(path)); Assert.Equal(inFlight, coordinator.Inspect().Ledger);
            var pendingPath = Path.Combine(root, "pending.json"); var pendingCoordinator = Seed(new CyclicNoteAttemptFileStore(pendingPath, new FileSystemLedgerStorage()), inFlight: false, out var pending); var pendingRaw = File.ReadAllText(pendingPath); AssertNoChanged(pendingCoordinator.ConfirmInFlightFromEvidence(evidence), "cyclic-note-evidence-attempt-not-awaiting-confirmation", pending); Assert.Equal(pendingRaw, File.ReadAllText(pendingPath));
            var names = Directory.GetFiles(root).Where(f => !f.EndsWith(".lock", StringComparison.Ordinal)).Select(p => Path.GetFileName(p)!).Order().ToArray(); Assert.Equal(2, names.Length); Assert.Contains("attempts.json", names); Assert.Contains("pending.json", names); Assert.True(PersistentLockReleasedProbe.IsReleased(path)); Assert.True(PersistentLockReleasedProbe.IsReleased(pendingPath));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Bundle_confirmation_uses_cooperative_lease_and_real_persistence_so_busy_corrupt_or_readonly_write_never_fakes_terminal_state()
    {
        var root = TempDir(); var path = Path.Combine(root, "attempts.json"); Directory.CreateDirectory(root);
        try
        {
            var store = new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = Seed(store, inFlight: true, out var inFlight); var evidence = Evidence(); var original = File.ReadAllText(path);
            var lease = store.TryAcquireExclusiveLease(out var leaseError); Assert.NotNull(lease); Assert.Null(leaseError); var busy = coordinator.ConfirmInFlightFromEvidence(evidence); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Unavailable, busy.Status); Assert.Equal("cyclic-note-attempt-file-lock-busy", busy.Reason); Assert.Null(busy.Ledger); Assert.Equal(original, File.ReadAllText(path)); lease!.Dispose(); Assert.Equal(inFlight, coordinator.Inspect().Ledger);
            File.SetAttributes(path, FileAttributes.ReadOnly);
            try
            {
                var failed = coordinator.ConfirmInFlightFromEvidence(evidence); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.PersistenceFailed, failed.Status); Assert.Equal("cyclic-note-attempt-persist-failed", failed.Reason); Assert.Null(failed.Ledger); Assert.Equal(original, File.ReadAllText(path)); var readBack = store.Read(); Assert.Equal(CyclicNoteAttemptFileStatus.Valid, readBack.Status); Assert.Equal(inFlight, readBack.Ledger);
            }
            finally { File.SetAttributes(path, FileAttributes.Normal); }
            var retried = coordinator.ConfirmInFlightFromEvidence(evidence); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, retried.Status); Assert.Equal("cyclic-note-attempt-confirmed", retried.Reason); var done = Assert.IsType<CyclicNoteAttemptLedger>(retried.Ledger); Assert.Equal(CyclicNoteAttemptPhase.Confirmed, Assert.Single(done.Entries).Phase);
            var missingPath = Path.Combine(root, "missing.json"); var missing = new CyclicNoteAttemptCoordinator(new CyclicNoteAttemptFileStore(missingPath, new FileSystemLedgerStorage())).ConfirmInFlightFromEvidence(evidence); AssertNoChanged(missing, "cyclic-note-evidence-attempt-not-found", CyclicNoteAttemptLedger.Empty); Assert.False(File.Exists(missingPath));
            var brokenPath = Path.Combine(root, "broken.json"); const string corrupt = "{\"version\":1,\"entries\":[null]}"; File.WriteAllText(brokenPath, corrupt); var broken = new CyclicNoteAttemptCoordinator(new CyclicNoteAttemptFileStore(brokenPath, new FileSystemLedgerStorage())).ConfirmInFlightFromEvidence(evidence); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Unavailable, broken.Status); Assert.Equal("cyclic-note-attempt-schema-invalid", broken.Reason); Assert.Null(broken.Ledger); Assert.Equal(corrupt, File.ReadAllText(brokenPath)); Assert.Empty(Directory.GetFiles(root, "*.tmp"));
        }
        finally { if (File.Exists(path)) File.SetAttributes(path, FileAttributes.Normal); if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }
}