using System.Collections.Immutable;
using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Rules.CyclicStory;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class CyclicNoteEvidenceArchiveTests
{
    private static readonly CyclicNoteRewardPolicy On = new(true);
    private static readonly string Period = " note day ";
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "mygarden-note-evidence-archive-" + Guid.NewGuid().ToString("N"));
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
    private static string Json(CyclicNoteRewardClaimEvidence evidence) => CyclicNoteRewardClaimEvidenceCodec.Serialize(evidence);

    [Fact]
    public void Confirmed_inflight_bundle_is_written_to_actual_sidecar_and_read_back_once_while_terminal_repeat_never_recreates_or_overwrites_archive()
    {
        var root = TempDir(); var path = Path.Combine(root, "attempts.json"); var archiveDir = Path.Combine(root, "archive"); var archivePath = Path.Combine(archiveDir, "bundle.json"); Directory.CreateDirectory(root);
        try
        {
            var store = new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = Seed(store, inFlight: true, out _); var evidence = Evidence(); var evidenceStore = new CyclicNoteRewardEvidenceFileStore(archivePath, new FileSystemLedgerStorage());
            var result = coordinator.ConfirmInFlightFromEvidenceAndArchive(evidence, evidenceStore); Assert.Equal(CyclicNoteRewardEvidenceArchiveStatus.Archived, result.Status); Assert.Equal("cyclic-note-evidence-archived", result.Reason); Assert.Same(evidence, result.Evidence);
            var done = Assert.IsType<CyclicNoteAttemptLedger>(result.Ledger); var entry = Assert.Single(done.Entries); Assert.Equal(7, entry.AttemptId); Assert.Equal(K(), entry.Key); Assert.Equal(CyclicNoteAttemptPhase.Confirmed, entry.Phase); Assert.Equal(done, new CyclicNoteAttemptCoordinator(new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage())).Inspect().Ledger);
            var archived = evidenceStore.Read(); Assert.Equal(CyclicNoteRewardEvidenceFileStatus.Valid, archived.Status); Assert.Equal(Json(evidence), Json(archived.Evidence!)); var archivedRaw = File.ReadAllText(archivePath); var doneRaw = File.ReadAllText(path);
            var repeated = coordinator.ConfirmInFlightFromEvidenceAndArchive(evidence, evidenceStore); Assert.Equal(CyclicNoteRewardEvidenceArchiveStatus.Rejected, repeated.Status); Assert.Equal("cyclic-note-evidence-attempt-not-awaiting-confirmation", repeated.Reason); Assert.Equal(done, repeated.Ledger); Assert.Same(evidence, repeated.Evidence); Assert.Equal(archivedRaw, File.ReadAllText(archivePath)); Assert.Equal(doneRaw, File.ReadAllText(path));
            Assert.Equal("bundle.json", Path.GetFileName(Assert.Single(Directory.GetFiles(archiveDir), f => !f.EndsWith(".lock", StringComparison.Ordinal)))); File.Delete(archivePath); var afterDeletion = coordinator.ConfirmInFlightFromEvidenceAndArchive(evidence, evidenceStore); Assert.Equal(CyclicNoteRewardEvidenceArchiveStatus.Rejected, afterDeletion.Status); Assert.True(PersistentLockReleasedProbe.IsReleased(archivePath)); Assert.Equal("attempts.json", Path.GetFileName(Assert.Single(Directory.GetFiles(root), f => !f.EndsWith(".lock", StringComparison.Ordinal)))); Assert.All(Directory.GetFiles(archiveDir), f => f.EndsWith(".lock", StringComparison.Ordinal)); Assert.False(File.Exists(archivePath)); Assert.True(PersistentLockReleasedProbe.IsReleased(archivePath)); Assert.Empty(Directory.GetFiles(root, "*.tmp"));
        }
        finally { if (File.Exists(archivePath)) File.SetAttributes(archivePath, FileAttributes.Normal); if (File.Exists(path)) File.SetAttributes(path, FileAttributes.Normal); if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Null_archive_store_invalid_bundle_wrong_key_unmet_flags_or_pending_are_rejected_with_no_archive_and_no_ledger_write()
    {
        var root = TempDir(); var path = Path.Combine(root, "attempts.json"); var archivePath = Path.Combine(root, "missing-archive", "bundle.json"); Directory.CreateDirectory(root);
        try
        {
            var store = new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = Seed(store, inFlight: true, out var inFlight); var original = File.ReadAllText(path); var evidence = Evidence(); var evidenceStore = new CyclicNoteRewardEvidenceFileStore(archivePath, new FileSystemLedgerStorage()); Assert.Throws<ArgumentNullException>(() => coordinator.ConfirmInFlightFromEvidenceAndArchive(evidence, null!)); Assert.Equal(inFlight, coordinator.Inspect().Ledger); Assert.Equal(original, File.ReadAllText(path));
            var checks = new (CyclicNoteRewardClaimEvidence? Evidence, string Reason)[] { (null, "cyclic-note-evidence-bundle-invalid"), (evidence with { AttemptId = 0 }, "cyclic-note-evidence-bundle-invalid"), (evidence with { Key = new(99, "other-day", 11) }, "cyclic-note-evidence-key-mismatch"), (evidence with { EvidenceIndependentOfClaim = false }, "cyclic-note-confirmation-evidence-not-independent"), (evidence with { After = Before() }, "cyclic-note-confirmation-claimed-state-unconfirmed") };
            foreach (var check in checks) { var result = coordinator.ConfirmInFlightFromEvidenceAndArchive(check.Evidence, evidenceStore); Assert.Equal(CyclicNoteRewardEvidenceArchiveStatus.Rejected, result.Status); Assert.Equal(check.Reason, result.Reason); Assert.Equal(inFlight, result.Ledger); Assert.Same(check.Evidence, result.Evidence); Assert.False(Directory.Exists(Path.GetDirectoryName(archivePath))); }
            Assert.Equal(original, File.ReadAllText(path)); Assert.Equal(inFlight, coordinator.Inspect().Ledger);
            var pendingPath = Path.Combine(root, "pending.json"); var pendingCoordinator = Seed(new CyclicNoteAttemptFileStore(pendingPath, new FileSystemLedgerStorage()), inFlight: false, out var pending); var pendingArchive = Path.Combine(root, "pending-archive", "bundle.json"); var pendingRaw = File.ReadAllText(pendingPath); var pendingResult = pendingCoordinator.ConfirmInFlightFromEvidenceAndArchive(evidence, new CyclicNoteRewardEvidenceFileStore(pendingArchive, new FileSystemLedgerStorage())); Assert.Equal(CyclicNoteRewardEvidenceArchiveStatus.Rejected, pendingResult.Status); Assert.Equal("cyclic-note-evidence-attempt-not-awaiting-confirmation", pendingResult.Reason); Assert.Equal(pending, pendingResult.Ledger); Assert.Equal(pendingRaw, File.ReadAllText(pendingPath)); Assert.False(Directory.Exists(Path.GetDirectoryName(pendingArchive)));
            var names = Directory.GetFiles(root).Where(f => !f.EndsWith(".lock", StringComparison.Ordinal)).Select(p => Path.GetFileName(p)!).Order().ToArray(); Assert.Equal(2, names.Length); Assert.Contains("attempts.json", names); Assert.Contains("pending.json", names);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Confirmed_archive_failure_is_reported_separately_after_real_ledger_persistence_and_attempt_failure_or_busy_no_archive_is_created()
    {
        var root = TempDir(); var path = Path.Combine(root, "attempts.json"); var archiveDir = Path.Combine(root, "archive"); var archivePath = Path.Combine(archiveDir, "bundle.json"); Directory.CreateDirectory(root);
        try
        {
            var store = new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = Seed(store, inFlight: true, out var inFlight); var evidence = Evidence(); var evidenceStore = new CyclicNoteRewardEvidenceFileStore(archivePath, new FileSystemLedgerStorage()); var originalAttempt = File.ReadAllText(path);
            var lease = store.TryAcquireExclusiveLease(out var leaseError); Assert.NotNull(lease); Assert.Null(leaseError); var busy = coordinator.ConfirmInFlightFromEvidenceAndArchive(evidence, evidenceStore); Assert.Equal(CyclicNoteRewardEvidenceArchiveStatus.Unavailable, busy.Status); Assert.Equal("cyclic-note-attempt-file-lock-busy", busy.Reason); Assert.Null(busy.Ledger); Assert.Same(evidence, busy.Evidence); Assert.False(Directory.Exists(archiveDir)); lease!.Dispose();
            File.SetAttributes(path, FileAttributes.ReadOnly);
            try { var failedAttempt = coordinator.ConfirmInFlightFromEvidenceAndArchive(evidence, evidenceStore); Assert.Equal(CyclicNoteRewardEvidenceArchiveStatus.PersistenceFailed, failedAttempt.Status); Assert.Equal("cyclic-note-attempt-persist-failed", failedAttempt.Reason); Assert.Null(failedAttempt.Ledger); Assert.Same(evidence, failedAttempt.Evidence); Assert.False(Directory.Exists(archiveDir)); Assert.Equal(originalAttempt, File.ReadAllText(path)); Assert.Equal(inFlight, store.Read().Ledger); }
            finally { File.SetAttributes(path, FileAttributes.Normal); }
            var prior = Evidence() with { EvidenceIndependentOfClaim = false }; evidenceStore.Write(prior); var priorRaw = File.ReadAllText(archivePath); File.SetAttributes(archivePath, FileAttributes.ReadOnly);
            try
            {
                var partial = coordinator.ConfirmInFlightFromEvidenceAndArchive(evidence, evidenceStore, allowOverwriteExistingDifferentEvidence: true); Assert.Equal(CyclicNoteRewardEvidenceArchiveStatus.ConfirmedArchiveFailed, partial.Status); Assert.Equal("cyclic-note-evidence-archive-failed", partial.Reason); Assert.Same(evidence, partial.Evidence); var done = Assert.IsType<CyclicNoteAttemptLedger>(partial.Ledger); Assert.Equal(CyclicNoteAttemptPhase.Confirmed, Assert.Single(done.Entries).Phase); Assert.Equal(done, store.Read().Ledger); Assert.Equal(priorRaw, File.ReadAllText(archivePath)); Assert.Equal(Json(prior), Json(evidenceStore.Read().Evidence!));
            }
            finally { File.SetAttributes(archivePath, FileAttributes.Normal); }
            var repaired = coordinator.ArchiveConfirmedEvidence(evidence, evidenceStore, allowOverwriteExistingDifferentEvidence: true); Assert.Equal(CyclicNoteRewardEvidenceArchiveStatus.Archived, repaired.Status); Assert.Equal(Json(evidence), Json(evidenceStore.Read().Evidence!)); Assert.Equal(CyclicNoteAttemptPhase.Confirmed, Assert.Single(store.Read().Ledger!.Entries).Phase); Assert.Equal("bundle.json", Path.GetFileName(Assert.Single(Directory.GetFiles(archiveDir), f => !f.EndsWith(".lock", StringComparison.Ordinal)))); Assert.Equal("attempts.json", Path.GetFileName(Assert.Single(Directory.GetFiles(root), f => !f.EndsWith(".lock", StringComparison.Ordinal)))); Assert.True(PersistentLockReleasedProbe.IsReleased(path)); Assert.True(PersistentLockReleasedProbe.IsReleased(archivePath)); Assert.Empty(Directory.GetFiles(root, "*.tmp"));
        }
        finally { if (File.Exists(archivePath)) File.SetAttributes(archivePath, FileAttributes.Normal); if (File.Exists(path)) File.SetAttributes(path, FileAttributes.Normal); if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }
}