using System.Collections.Immutable;
using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Rules.CyclicStory;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class CyclicNoteConfirmedEvidenceArchiveRepairTests
{
    private static readonly CyclicNoteRewardPolicy On = new(true);
    private static readonly string Period = " note day ";
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "mygarden-note-archive-repair-" + Guid.NewGuid().ToString("N"));
    private static CyclicNoteTaskSlot S(long id, CyclicNoteFact claimed = CyclicNoteFact.No, CyclicNoteFact done = CyclicNoteFact.Yes, CyclicNoteFact ready = CyclicNoteFact.Yes) => new(id, done, ready, claimed);
    private static CyclicNoteRewardReadModel Model(params CyclicNoteTaskSlot[] slots) => new(true, 4002, 2, 99, true, true, true, true, true, slots.ToImmutableArray());
    private static CyclicNoteRewardReadModel Before() => Model(S(11), S(22, done: CyclicNoteFact.No), S(33));
    private static CyclicNoteRewardReadModel After() => Model(S(11, claimed: CyclicNoteFact.Yes), S(22, done: CyclicNoteFact.No), S(33));
    private static CyclicNoteAttemptKey K() => new(99, Period, 11);
    private static CyclicNoteRewardClaimEvidence Evidence() => new(7, K(), Before(), After(), true, true);
    private static CyclicNoteAttemptCoordinator Seed(CyclicNoteAttemptFileStore store, int phase, out CyclicNoteAttemptLedger ledger)
    {
        var coordinator = new CyclicNoteAttemptCoordinator(store); var admitted = coordinator.AdmitAndReserveFirst(7, On, Before(), Period); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, admitted.Status); ledger = Assert.IsType<CyclicNoteAttemptLedger>(admitted.Ledger);
        if (phase >= 1) { var started = coordinator.MarkInFlightIfStillEligible(7, On, Before(), Period); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, started.Status); ledger = Assert.IsType<CyclicNoteAttemptLedger>(started.Ledger); }
        if (phase >= 2) { var confirmed = coordinator.ConfirmInFlightFromEvidence(Evidence()); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, confirmed.Status); ledger = Assert.IsType<CyclicNoteAttemptLedger>(confirmed.Ledger); }
        return coordinator;
    }
    private static string Json(CyclicNoteRewardClaimEvidence evidence) => CyclicNoteRewardClaimEvidenceCodec.Serialize(evidence);

    [Fact]
    public void Real_archive_partial_failure_is_repaired_by_readonly_ledger_check_then_direct_idempotent_sidecar_write_without_rewriting_confirmed_bytes()
    {
        var root = TempDir(); var path = Path.Combine(root, "attempts.json"); var archiveDir = Path.Combine(root, "archive"); var archivePath = Path.Combine(archiveDir, "bundle.json"); Directory.CreateDirectory(root);
        try
        {
            var store = new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = Seed(store, 1, out _); var evidence = Evidence(); var evidenceStore = new CyclicNoteRewardEvidenceFileStore(archivePath, new FileSystemLedgerStorage()); var prior = Evidence() with { EvidenceIndependentOfClaim = false }; evidenceStore.Write(prior); var priorRaw = File.ReadAllText(archivePath); File.SetAttributes(archivePath, FileAttributes.ReadOnly);
            CyclicNoteRewardEvidenceArchiveResult partial;
            try { partial = coordinator.ConfirmInFlightFromEvidenceAndArchive(evidence, evidenceStore); } finally { File.SetAttributes(archivePath, FileAttributes.Normal); }
            Assert.Equal(CyclicNoteRewardEvidenceArchiveStatus.ConfirmedArchiveFailed, partial.Status); var done = Assert.IsType<CyclicNoteAttemptLedger>(partial.Ledger); Assert.Equal(CyclicNoteAttemptPhase.Confirmed, Assert.Single(done.Entries).Phase); Assert.Equal(priorRaw, File.ReadAllText(archivePath)); var ledgerRaw = File.ReadAllText(path);
            var repaired = coordinator.ArchiveConfirmedEvidence(evidence, evidenceStore, allowOverwriteExistingDifferentEvidence: true); Assert.Equal(CyclicNoteRewardEvidenceArchiveStatus.Archived, repaired.Status); Assert.Equal("cyclic-note-evidence-archived", repaired.Reason); Assert.Equal(done, repaired.Ledger); Assert.Same(evidence, repaired.Evidence); Assert.Equal(ledgerRaw, File.ReadAllText(path)); var repairedRaw = File.ReadAllText(archivePath); Assert.Equal(Json(evidence), Json(evidenceStore.Read().Evidence!));
            var again = coordinator.ArchiveConfirmedEvidence(evidence, evidenceStore); Assert.Equal(CyclicNoteRewardEvidenceArchiveStatus.Archived, again.Status); Assert.Equal(done, again.Ledger); Assert.Equal(ledgerRaw, File.ReadAllText(path)); Assert.Equal(repairedRaw, File.ReadAllText(archivePath)); Assert.Equal("attempts.json", Path.GetFileName(Assert.Single(Directory.GetFiles(root), f => !f.EndsWith(".lock", StringComparison.Ordinal)))); Assert.Equal("bundle.json", Path.GetFileName(Assert.Single(Directory.GetFiles(archiveDir), f => !f.EndsWith(".lock", StringComparison.Ordinal)))); Assert.True(PersistentLockReleasedProbe.IsReleased(path)); Assert.True(PersistentLockReleasedProbe.IsReleased(archivePath)); Assert.Empty(Directory.GetFiles(root, "*.tmp"));
        }
        finally { if (File.Exists(archivePath)) File.SetAttributes(archivePath, FileAttributes.Normal); if (File.Exists(path)) File.SetAttributes(path, FileAttributes.Normal); if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Repair_rejects_nonconfirmed_or_unqualified_mismatched_evidence_busy_corrupt_or_missing_ledgers_without_creating_archive()
    {
        var root = TempDir(); var path = Path.Combine(root, "attempts.json"); var archivePath = Path.Combine(root, "never-created", "bundle.json"); Directory.CreateDirectory(root);
        try
        {
            var store = new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = Seed(store, 1, out var inFlight); var evidence = Evidence(); var evidenceStore = new CyclicNoteRewardEvidenceFileStore(archivePath, new FileSystemLedgerStorage()); var inFlightRaw = File.ReadAllText(path); Assert.Throws<ArgumentNullException>(() => coordinator.ArchiveConfirmedEvidence(evidence, null!)); Assert.Equal(inFlight, coordinator.Inspect().Ledger);
            var wrongPhase = coordinator.ArchiveConfirmedEvidence(evidence, evidenceStore); Assert.Equal(CyclicNoteRewardEvidenceArchiveStatus.Rejected, wrongPhase.Status); Assert.Equal("cyclic-note-evidence-attempt-not-confirmed", wrongPhase.Reason); Assert.Equal(inFlight, wrongPhase.Ledger); Assert.Same(evidence, wrongPhase.Evidence); Assert.Equal(inFlightRaw, File.ReadAllText(path)); Assert.False(Directory.Exists(Path.GetDirectoryName(archivePath)));
            var applied = coordinator.ConfirmInFlightFromEvidence(evidence); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, applied.Status); var done = Assert.IsType<CyclicNoteAttemptLedger>(applied.Ledger); var doneRaw = File.ReadAllText(path);
            var rejects = new (CyclicNoteRewardClaimEvidence Evidence, string Reason)[] { (evidence with { EvidenceIndependentOfClaim = false }, "cyclic-note-confirmation-evidence-not-independent"), (evidence with { After = Before() }, "cyclic-note-confirmation-claimed-state-unconfirmed"), (evidence with { Key = new(99, "other-day", 11) }, "cyclic-note-evidence-key-mismatch"), (evidence with { AttemptId = 8 }, "cyclic-note-evidence-attempt-not-found") };
            foreach (var check in rejects) { var result = coordinator.ArchiveConfirmedEvidence(check.Evidence, evidenceStore); Assert.Equal(CyclicNoteRewardEvidenceArchiveStatus.Rejected, result.Status); Assert.Equal(check.Reason, result.Reason); Assert.Equal(done, result.Ledger); Assert.Same(check.Evidence, result.Evidence); Assert.False(Directory.Exists(Path.GetDirectoryName(archivePath))); }
            var lease = store.TryAcquireExclusiveLease(out var leaseError); Assert.NotNull(lease); Assert.Null(leaseError); var busy = coordinator.ArchiveConfirmedEvidence(evidence, evidenceStore); Assert.Equal(CyclicNoteRewardEvidenceArchiveStatus.Unavailable, busy.Status); Assert.Equal("cyclic-note-attempt-file-lock-busy", busy.Reason); Assert.Null(busy.Ledger); Assert.Same(evidence, busy.Evidence); Assert.False(Directory.Exists(Path.GetDirectoryName(archivePath))); lease!.Dispose();
            Assert.Equal(doneRaw, File.ReadAllText(path)); Assert.Equal(done, coordinator.Inspect().Ledger);
            var missingPath = Path.Combine(root, "missing.json"); var missingArchive = Path.Combine(root, "missing-archive", "bundle.json"); var missing = new CyclicNoteAttemptCoordinator(new CyclicNoteAttemptFileStore(missingPath, new FileSystemLedgerStorage())).ArchiveConfirmedEvidence(evidence, new CyclicNoteRewardEvidenceFileStore(missingArchive, new FileSystemLedgerStorage())); Assert.Equal(CyclicNoteRewardEvidenceArchiveStatus.Rejected, missing.Status); Assert.Equal("cyclic-note-evidence-attempt-not-found", missing.Reason); Assert.Equal(CyclicNoteAttemptLedger.Empty, missing.Ledger); Assert.False(File.Exists(missingPath)); Assert.False(Directory.Exists(Path.GetDirectoryName(missingArchive)));
            var brokenPath = Path.Combine(root, "broken.json"); const string corrupt = "{\"version\":1,\"entries\":[null]}"; File.WriteAllText(brokenPath, corrupt); var brokenArchive = Path.Combine(root, "broken-archive", "bundle.json"); var broken = new CyclicNoteAttemptCoordinator(new CyclicNoteAttemptFileStore(brokenPath, new FileSystemLedgerStorage())).ArchiveConfirmedEvidence(evidence, new CyclicNoteRewardEvidenceFileStore(brokenArchive, new FileSystemLedgerStorage())); Assert.Equal(CyclicNoteRewardEvidenceArchiveStatus.Unavailable, broken.Status); Assert.Equal("cyclic-note-attempt-schema-invalid", broken.Reason); Assert.Null(broken.Ledger); Assert.Same(evidence, broken.Evidence); Assert.Equal(corrupt, File.ReadAllText(brokenPath)); Assert.False(Directory.Exists(Path.GetDirectoryName(brokenArchive)));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Repair_against_readonly_sidecar_reports_confirmed_archive_failure_retains_old_and_confirmed_files_then_succeeds_after_restore()
    {
        var root = TempDir(); var path = Path.Combine(root, "attempts.json"); var archiveDir = Path.Combine(root, "archive"); var archivePath = Path.Combine(archiveDir, "bundle.json"); Directory.CreateDirectory(root);
        try
        {
            var store = new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = Seed(store, 2, out var done); var evidence = Evidence(); var evidenceStore = new CyclicNoteRewardEvidenceFileStore(archivePath, new FileSystemLedgerStorage()); var prior = Evidence() with { AttributionExclusiveToThisAttempt = false }; evidenceStore.Write(prior); var priorRaw = File.ReadAllText(archivePath); var doneRaw = File.ReadAllText(path); File.SetAttributes(archivePath, FileAttributes.ReadOnly);
            try
            {
                var failed = coordinator.ArchiveConfirmedEvidence(evidence, evidenceStore, allowOverwriteExistingDifferentEvidence: true); Assert.Equal(CyclicNoteRewardEvidenceArchiveStatus.ConfirmedArchiveFailed, failed.Status); Assert.Equal("cyclic-note-evidence-archive-failed", failed.Reason); Assert.Equal(done, failed.Ledger); Assert.Same(evidence, failed.Evidence); Assert.Equal(priorRaw, File.ReadAllText(archivePath)); Assert.Equal(doneRaw, File.ReadAllText(path)); Assert.Equal(CyclicNoteAttemptPhase.Confirmed, Assert.Single(store.Read().Ledger!.Entries).Phase);
            }
            finally { File.SetAttributes(archivePath, FileAttributes.Normal); }
            var repaired = coordinator.ArchiveConfirmedEvidence(evidence, evidenceStore, allowOverwriteExistingDifferentEvidence: true); Assert.Equal(CyclicNoteRewardEvidenceArchiveStatus.Archived, repaired.Status); Assert.Equal(done, repaired.Ledger); Assert.Equal(doneRaw, File.ReadAllText(path)); Assert.Equal(Json(evidence), Json(evidenceStore.Read().Evidence!)); Assert.Equal("bundle.json", Path.GetFileName(Assert.Single(Directory.GetFiles(archiveDir), f => !f.EndsWith(".lock", StringComparison.Ordinal)))); Assert.True(PersistentLockReleasedProbe.IsReleased(path)); Assert.True(PersistentLockReleasedProbe.IsReleased(archivePath)); Assert.Empty(Directory.GetFiles(root, "*.tmp"));
        }
        finally { if (File.Exists(archivePath)) File.SetAttributes(archivePath, FileAttributes.Normal); if (File.Exists(path)) File.SetAttributes(path, FileAttributes.Normal); if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }
}