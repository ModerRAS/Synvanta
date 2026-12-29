using System.Collections.Immutable;
using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Rules.CyclicStory;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class CyclicNoteUnknownEvidenceArchiveTests
{
    private static readonly CyclicNoteRewardPolicy On = new(true);
    private static readonly string Period = " note day ";
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "mygarden-note-unknown-archive-" + Guid.NewGuid().ToString("N"));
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
        if (phase >= 2) { var uncertain = coordinator.SettleInFlight(7, CyclicNoteAttemptOutcome.Unknown); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, uncertain.Status); ledger = Assert.IsType<CyclicNoteAttemptLedger>(uncertain.Ledger); }
        return coordinator;
    }
    private static string Json(CyclicNoteRewardClaimEvidence evidence) => CyclicNoteRewardClaimEvidenceCodec.Serialize(evidence);

    [Fact]
    public void Resolved_unknown_exact_bundle_is_archived_and_verified_once_then_any_repeat_is_rejected_without_recreating_deleted_archive()
    {
        var root = TempDir(); var path = Path.Combine(root, "attempts.json"); var archiveDir = Path.Combine(root, "archive"); var archivePath = Path.Combine(archiveDir, "bundle.json"); Directory.CreateDirectory(root);
        try
        {
            var store = new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = Seed(store, 2, out var unknown); var evidence = Evidence(); var evidenceStore = new CyclicNoteRewardEvidenceFileStore(archivePath, new FileSystemLedgerStorage());
            var result = coordinator.ResolveUnknownFromEvidenceAndArchive(evidence, evidenceStore); Assert.Equal(CyclicNoteRewardEvidenceArchiveStatus.Archived, result.Status); Assert.Equal("cyclic-note-evidence-archived", result.Reason); Assert.Same(evidence, result.Evidence); var done = Assert.IsType<CyclicNoteAttemptLedger>(result.Ledger); var entry = Assert.Single(done.Entries); Assert.Equal(7, entry.AttemptId); Assert.Equal(K(), entry.Key); Assert.Equal(CyclicNoteAttemptPhase.Confirmed, entry.Phase); Assert.NotEqual(unknown, done);
            Assert.Equal(done, new CyclicNoteAttemptCoordinator(new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage())).Inspect().Ledger); var archived = evidenceStore.Read(); Assert.Equal(CyclicNoteRewardEvidenceFileStatus.Valid, archived.Status); Assert.Equal(Json(evidence), Json(archived.Evidence!)); var archivedRaw = File.ReadAllText(archivePath); var doneRaw = File.ReadAllText(path);
            var repeated = coordinator.ResolveUnknownFromEvidenceAndArchive(evidence, evidenceStore); Assert.Equal(CyclicNoteRewardEvidenceArchiveStatus.Rejected, repeated.Status); Assert.Equal("cyclic-note-evidence-attempt-not-unknown", repeated.Reason); Assert.Equal(done, repeated.Ledger); Assert.Same(evidence, repeated.Evidence); Assert.Equal(archivedRaw, File.ReadAllText(archivePath)); Assert.Equal(doneRaw, File.ReadAllText(path));
            File.Delete(archivePath); var afterDeletion = coordinator.ResolveUnknownFromEvidenceAndArchive(evidence, evidenceStore); Assert.Equal(CyclicNoteRewardEvidenceArchiveStatus.Rejected, afterDeletion.Status); Assert.Equal("cyclic-note-evidence-attempt-not-unknown", afterDeletion.Reason); Assert.True(PersistentLockReleasedProbe.IsReleased(archivePath)); Assert.Equal("attempts.json", Path.GetFileName(Assert.Single(Directory.GetFiles(root), f => !f.EndsWith(".lock", StringComparison.Ordinal)))); Assert.All(Directory.GetFiles(archiveDir), f => f.EndsWith(".lock", StringComparison.Ordinal)); Assert.False(File.Exists(archivePath)); Assert.True(PersistentLockReleasedProbe.IsReleased(archivePath)); Assert.Empty(Directory.GetFiles(root, "*.tmp"));
        }
        finally { if (File.Exists(archivePath)) File.SetAttributes(archivePath, FileAttributes.Normal); if (File.Exists(path)) File.SetAttributes(path, FileAttributes.Normal); if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Null_archive_store_invalid_evidence_other_phase_or_busy_lease_never_resolves_unknown_or_creates_archive()
    {
        var root = TempDir(); var path = Path.Combine(root, "attempts.json"); var archivePath = Path.Combine(root, "missing-archive", "bundle.json"); Directory.CreateDirectory(root);
        try
        {
            var store = new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = Seed(store, 2, out var unknown); var evidence = Evidence(); var evidenceStore = new CyclicNoteRewardEvidenceFileStore(archivePath, new FileSystemLedgerStorage()); var original = File.ReadAllText(path); Assert.Throws<ArgumentNullException>(() => coordinator.ResolveUnknownFromEvidenceAndArchive(evidence, null!)); Assert.Equal(unknown, coordinator.Inspect().Ledger); Assert.Equal(original, File.ReadAllText(path));
            var checks = new (CyclicNoteRewardClaimEvidence? Evidence, string Reason)[] { (null, "cyclic-note-evidence-bundle-invalid"), (evidence with { AttemptId = 0 }, "cyclic-note-evidence-bundle-invalid"), (evidence with { Key = new(99, "other-day", 11) }, "cyclic-note-evidence-key-mismatch"), (evidence with { EvidenceIndependentOfClaim = false }, "cyclic-note-confirmation-evidence-not-independent"), (evidence with { After = Before() }, "cyclic-note-confirmation-claimed-state-unconfirmed") };
            foreach (var check in checks) { var result = coordinator.ResolveUnknownFromEvidenceAndArchive(check.Evidence, evidenceStore); Assert.Equal(CyclicNoteRewardEvidenceArchiveStatus.Rejected, result.Status); Assert.Equal(check.Reason, result.Reason); Assert.Equal(unknown, result.Ledger); Assert.Same(check.Evidence, result.Evidence); Assert.False(Directory.Exists(Path.GetDirectoryName(archivePath))); }
            var lease = store.TryAcquireExclusiveLease(out var leaseError); Assert.NotNull(lease); Assert.Null(leaseError); var busy = coordinator.ResolveUnknownFromEvidenceAndArchive(evidence, evidenceStore); Assert.Equal(CyclicNoteRewardEvidenceArchiveStatus.Unavailable, busy.Status); Assert.Equal("cyclic-note-attempt-file-lock-busy", busy.Reason); Assert.Null(busy.Ledger); Assert.Same(evidence, busy.Evidence); Assert.Equal(original, File.ReadAllText(path)); Assert.False(Directory.Exists(Path.GetDirectoryName(archivePath))); lease!.Dispose();
            var inFlightPath = Path.Combine(root, "inflight.json"); var inFlightCoordinator = Seed(new CyclicNoteAttemptFileStore(inFlightPath, new FileSystemLedgerStorage()), 1, out var inFlight); var inFlightArchive = Path.Combine(root, "inflight-archive", "bundle.json"); var inFlightRaw = File.ReadAllText(inFlightPath); var wrongPhase = inFlightCoordinator.ResolveUnknownFromEvidenceAndArchive(evidence, new CyclicNoteRewardEvidenceFileStore(inFlightArchive, new FileSystemLedgerStorage())); Assert.Equal(CyclicNoteRewardEvidenceArchiveStatus.Rejected, wrongPhase.Status); Assert.Equal("cyclic-note-evidence-attempt-not-unknown", wrongPhase.Reason); Assert.Equal(inFlight, wrongPhase.Ledger); Assert.Equal(inFlightRaw, File.ReadAllText(inFlightPath)); Assert.False(Directory.Exists(Path.GetDirectoryName(inFlightArchive)));
            var names = Directory.GetFiles(root).Where(f => !f.EndsWith(".lock", StringComparison.Ordinal)).Select(p => Path.GetFileName(p)!).Order().ToArray(); Assert.Equal(2, names.Length); Assert.Contains("attempts.json", names); Assert.Contains("inflight.json", names);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Unknown_resolution_and_archive_failure_are_distinct_from_attempt_write_failure_and_keep_confirmed_ledger_with_old_sidecar_until_recovered()
    {
        var root = TempDir(); Directory.CreateDirectory(root); var path = Path.Combine(root, "attempts.json"); var archiveDir = Path.Combine(root, "archive"); var archivePath = Path.Combine(archiveDir, "bundle.json"); var noArchive = Path.Combine(root, "no-archive", "bundle.json");
        try
        {
            var store = new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = Seed(store, 2, out var unknown); var evidence = Evidence(); var evidenceStore = new CyclicNoteRewardEvidenceFileStore(archivePath, new FileSystemLedgerStorage()); var original = File.ReadAllText(path);
            File.SetAttributes(path, FileAttributes.ReadOnly);
            try { var failed = coordinator.ResolveUnknownFromEvidenceAndArchive(evidence, new CyclicNoteRewardEvidenceFileStore(noArchive, new FileSystemLedgerStorage())); Assert.Equal(CyclicNoteRewardEvidenceArchiveStatus.PersistenceFailed, failed.Status); Assert.Equal("cyclic-note-attempt-persist-failed", failed.Reason); Assert.Null(failed.Ledger); Assert.Same(evidence, failed.Evidence); Assert.False(Directory.Exists(Path.GetDirectoryName(noArchive))); Assert.Equal(original, File.ReadAllText(path)); Assert.Equal(unknown, store.Read().Ledger); }
            finally { File.SetAttributes(path, FileAttributes.Normal); }
            var prior = Evidence() with { EvidenceIndependentOfClaim = false }; evidenceStore.Write(prior); var priorRaw = File.ReadAllText(archivePath); File.SetAttributes(archivePath, FileAttributes.ReadOnly);
            try
            {
                var partial = coordinator.ResolveUnknownFromEvidenceAndArchive(evidence, evidenceStore, allowOverwriteExistingDifferentEvidence: true); Assert.Equal(CyclicNoteRewardEvidenceArchiveStatus.ConfirmedArchiveFailed, partial.Status); Assert.Equal("cyclic-note-evidence-archive-failed", partial.Reason); Assert.Same(evidence, partial.Evidence); var done = Assert.IsType<CyclicNoteAttemptLedger>(partial.Ledger); Assert.Equal(CyclicNoteAttemptPhase.Confirmed, Assert.Single(done.Entries).Phase); Assert.Equal(done, store.Read().Ledger); Assert.Equal(priorRaw, File.ReadAllText(archivePath)); Assert.Equal(Json(prior), Json(evidenceStore.Read().Evidence!));
            }
            finally { File.SetAttributes(archivePath, FileAttributes.Normal); }
            var repaired = coordinator.ArchiveConfirmedEvidence(evidence, evidenceStore, allowOverwriteExistingDifferentEvidence: true); Assert.Equal(CyclicNoteRewardEvidenceArchiveStatus.Archived, repaired.Status); Assert.Equal(Json(evidence), Json(evidenceStore.Read().Evidence!)); Assert.Equal(CyclicNoteAttemptPhase.Confirmed, Assert.Single(store.Read().Ledger!.Entries).Phase); Assert.Equal("attempts.json", Path.GetFileName(Assert.Single(Directory.GetFiles(root), f => !f.EndsWith(".lock", StringComparison.Ordinal)))); Assert.Equal("bundle.json", Path.GetFileName(Assert.Single(Directory.GetFiles(archiveDir), f => !f.EndsWith(".lock", StringComparison.Ordinal)))); Assert.True(PersistentLockReleasedProbe.IsReleased(path)); Assert.True(PersistentLockReleasedProbe.IsReleased(archivePath)); Assert.Empty(Directory.GetFiles(root, "*.tmp"));
        }
        finally { if (File.Exists(archivePath)) File.SetAttributes(archivePath, FileAttributes.Normal); if (File.Exists(path)) File.SetAttributes(path, FileAttributes.Normal); if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }
}