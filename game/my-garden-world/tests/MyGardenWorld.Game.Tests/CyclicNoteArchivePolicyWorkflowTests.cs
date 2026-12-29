using System.Collections.Immutable;
using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Rules.CyclicStory;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;
public sealed class CyclicNoteArchivePolicyWorkflowTests
{
    private static readonly CyclicNoteRewardPolicy On = new(true);
    private static readonly string Period = " note day ";
    private static CyclicNoteTaskSlot S(long id, CyclicNoteFact claimed = CyclicNoteFact.No, CyclicNoteFact done = CyclicNoteFact.Yes, CyclicNoteFact ready = CyclicNoteFact.Yes) => new(id, done, ready, claimed);
    private static CyclicNoteRewardReadModel Model(params CyclicNoteTaskSlot[] slots) => new(true, 4002, 2, 99, true, true, true, true, true, slots.ToImmutableArray());
    private static CyclicNoteRewardReadModel Before() => Model(S(11), S(22, done: CyclicNoteFact.No), S(33));
    private static CyclicNoteRewardReadModel After() => Model(S(11, claimed: CyclicNoteFact.Yes), S(22, done: CyclicNoteFact.No), S(33));
    private static CyclicNoteAttemptKey K() => new(99, Period, 11);
    private static CyclicNoteRewardClaimEvidence Evidence() => new(7, K(), Before(), After(), true, true);
    private static string Json(CyclicNoteRewardClaimEvidence e) => CyclicNoteRewardClaimEvidenceCodec.Serialize(e);
    private static CyclicNoteAttemptCoordinator Seed(CyclicNoteAttemptFileStore store, bool unknown)
    {
        var c = new CyclicNoteAttemptCoordinator(store);
        Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, c.AdmitAndReserveFirst(7, On, Before(), Period).Status);
        Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, c.MarkInFlightIfStillEligible(7, On, Before(), Period).Status);
        if (unknown) Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, c.SettleInFlight(7, CyclicNoteAttemptOutcome.Unknown).Status);
        return c;
    }

    [Fact]
    public void Both_ordered_archive_entry_points_persist_terminal_ledger_but_refuse_default_overwrite_of_different_or_corrupt_existing_bundle()
    {
        foreach (var unknown in new[] { false, true })
        foreach (var corrupt in new[] { false, true })
        {
            var root = Path.Combine(Path.GetTempPath(), "mygarden-note-entry-policy-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root); var ledgerPath = Path.Combine(root, "attempts.json"); var archivePath = Path.Combine(root, "archive", "bundle.json");
            try
            {
                var store = new CyclicNoteAttemptFileStore(ledgerPath, new FileSystemLedgerStorage()); var coordinator = Seed(store, unknown); var evidence = Evidence(); var prior = Evidence() with { EvidenceIndependentOfClaim = false };
                Assert.NotEqual(Json(evidence), Json(prior)); var archive = new CyclicNoteRewardEvidenceFileStore(archivePath, new FileSystemLedgerStorage()); archive.Write(prior); if (corrupt) File.WriteAllText(archivePath, "{not-json");
                var priorRaw = File.ReadAllText(archivePath);
                var result = unknown ? coordinator.ResolveUnknownFromEvidenceAndArchive(evidence, archive) : coordinator.ConfirmInFlightFromEvidenceAndArchive(evidence, archive);
                Assert.Equal(CyclicNoteRewardEvidenceArchiveStatus.ConfirmedArchiveFailed, result.Status);
                Assert.Equal(corrupt ? "cyclic-note-evidence-archive-invalid-existing-preserved" : "cyclic-note-evidence-archive-different-existing", result.Reason);
                Assert.Same(evidence, result.Evidence); var terminal = Assert.IsType<CyclicNoteAttemptLedger>(result.Ledger); Assert.Equal(CyclicNoteAttemptPhase.Confirmed, Assert.Single(terminal.Entries).Phase); Assert.Equal(terminal, store.Read().Ledger);
                Assert.Equal(priorRaw, File.ReadAllText(archivePath));
                if (corrupt) { Assert.Equal(CyclicNoteRewardEvidenceFileStatus.Invalid, archive.Read().Status); } else { Assert.Equal(Json(prior), Json(archive.Read().Evidence!)); }
                var retry = unknown ? coordinator.ResolveUnknownFromEvidenceAndArchive(evidence, archive, allowOverwriteExistingDifferentEvidence: true) : coordinator.ConfirmInFlightFromEvidenceAndArchive(evidence, archive, allowOverwriteExistingDifferentEvidence: true);
                Assert.Equal(CyclicNoteRewardEvidenceArchiveStatus.Rejected, retry.Status); Assert.Equal(unknown ? "cyclic-note-evidence-attempt-not-unknown" : "cyclic-note-evidence-attempt-not-awaiting-confirmation", retry.Reason);
                Assert.Equal(terminal, retry.Ledger); Assert.Same(evidence, retry.Evidence); Assert.Equal(priorRaw, File.ReadAllText(archivePath));
                Assert.Equal(2, Directory.GetFiles(root, "*", SearchOption.AllDirectories).Count(f => !f.EndsWith(".lock", StringComparison.Ordinal))); Assert.True(PersistentLockReleasedProbe.IsReleased(ledgerPath)); Assert.True(PersistentLockReleasedProbe.IsReleased(archivePath));
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
        }
    }

    [Fact]
    public void Both_ordered_archive_entry_points_allow_explicit_consent_for_a_different_valid_bundle_and_treat_an_exact_readonly_target_as_noop()
    {
        foreach (var unknown in new[] { false, true })
        {
            var root = Path.Combine(Path.GetTempPath(), "mygarden-note-entry-consent-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
            var ledgerPath = Path.Combine(root, "attempts.json"); var archivePath = Path.Combine(root, "archive", "bundle.json");
            try
            {
                var store = new CyclicNoteAttemptFileStore(ledgerPath, new FileSystemLedgerStorage()); var coordinator = Seed(store, unknown); var evidence = Evidence(); var prior = Evidence() with { EvidenceIndependentOfClaim = false }; var archive = new CyclicNoteRewardEvidenceFileStore(archivePath, new FileSystemLedgerStorage()); archive.Write(prior); var priorRaw = File.ReadAllText(archivePath);
                var consent = unknown ? coordinator.ResolveUnknownFromEvidenceAndArchive(evidence, archive, allowOverwriteExistingDifferentEvidence: true) : coordinator.ConfirmInFlightFromEvidenceAndArchive(evidence, archive, allowOverwriteExistingDifferentEvidence: true);
                Assert.Equal(CyclicNoteRewardEvidenceArchiveStatus.Archived, consent.Status); Assert.Equal("cyclic-note-evidence-archived", consent.Reason); var terminal = Assert.IsType<CyclicNoteAttemptLedger>(consent.Ledger); Assert.Equal(CyclicNoteAttemptPhase.Confirmed, Assert.Single(terminal.Entries).Phase); Assert.Equal(terminal, store.Read().Ledger); Assert.Equal(Json(evidence), Json(archive.Read().Evidence!)); Assert.NotEqual(priorRaw, File.ReadAllText(archivePath));
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
        }
        foreach (var unknown in new[] { false, true })
        {
            var root = Path.Combine(Path.GetTempPath(), "mygarden-note-entry-exact-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
            var ledgerPath = Path.Combine(root, "attempts.json"); var archivePath = Path.Combine(root, "archive", "bundle.json");
            try
            {
                var store = new CyclicNoteAttemptFileStore(ledgerPath, new FileSystemLedgerStorage()); var coordinator = Seed(store, unknown); var evidence = Evidence(); var archive = new CyclicNoteRewardEvidenceFileStore(archivePath, new FileSystemLedgerStorage()); archive.Write(evidence); var exactRaw = File.ReadAllText(archivePath); File.SetAttributes(archivePath, FileAttributes.ReadOnly);
                var exact = unknown ? coordinator.ResolveUnknownFromEvidenceAndArchive(evidence, archive) : coordinator.ConfirmInFlightFromEvidenceAndArchive(evidence, archive);
                Assert.Equal(CyclicNoteRewardEvidenceArchiveStatus.Archived, exact.Status); Assert.Equal("cyclic-note-evidence-archived", exact.Reason); Assert.Same(evidence, exact.Evidence); var terminal = Assert.IsType<CyclicNoteAttemptLedger>(exact.Ledger); Assert.Equal(CyclicNoteAttemptPhase.Confirmed, Assert.Single(terminal.Entries).Phase); Assert.Equal(terminal, store.Read().Ledger); Assert.Equal(exactRaw, File.ReadAllText(archivePath));
            }
            finally { if (File.Exists(archivePath)) File.SetAttributes(archivePath, FileAttributes.Normal); if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
        }
    }    [Fact]
    public void Cooperative_evidence_lease_busy_prevents_ordered_mutation_and_repair_writes_and_release_allows_recovery()
    {
        foreach (var unknown in new[] { false, true })
        {
            var root = Path.Combine(Path.GetTempPath(), "mygarden-note-entry-lock-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
            var ledgerPath = Path.Combine(root, "attempts.json"); var archivePath = Path.Combine(root, "archive", "bundle.json");
            CyclicNoteRewardEvidenceFileLease? held = null;
            try
            {
                var store = new CyclicNoteAttemptFileStore(ledgerPath, new FileSystemLedgerStorage()); var coordinator = Seed(store, unknown); var evidence = Evidence(); var archive = new CyclicNoteRewardEvidenceFileStore(archivePath, new FileSystemLedgerStorage());
                held = archive.TryAcquireExclusiveLease(out var heldError); Assert.NotNull(held); Assert.Null(heldError);
                var blocked = unknown ? coordinator.ResolveUnknownFromEvidenceAndArchive(evidence, archive) : coordinator.ConfirmInFlightFromEvidenceAndArchive(evidence, archive);
                Assert.Equal(CyclicNoteRewardEvidenceArchiveStatus.Unavailable, blocked.Status); Assert.Equal("cyclic-note-evidence-file-lock-busy", blocked.Reason); Assert.Same(evidence, blocked.Evidence); Assert.Null(blocked.Ledger);
                var pending = Assert.IsType<CyclicNoteAttemptLedger>(store.Read().Ledger); Assert.Equal(unknown ? CyclicNoteAttemptPhase.Unknown : CyclicNoteAttemptPhase.InFlight, Assert.Single(pending.Entries).Phase);
                Assert.False(File.Exists(archivePath)); Assert.Equal(CyclicNoteRewardEvidenceFileStatus.Missing, archive.Read().Status); Assert.Empty(Directory.GetFiles(root, "*.tmp", SearchOption.AllDirectories));
                held.Dispose(); held = null;
                var recovered = unknown ? coordinator.ResolveUnknownFromEvidenceAndArchive(evidence, archive) : coordinator.ConfirmInFlightFromEvidenceAndArchive(evidence, archive); Assert.Equal(CyclicNoteRewardEvidenceArchiveStatus.Archived, recovered.Status); Assert.Equal(Json(evidence), Json(archive.Read().Evidence!)); var terminal = Assert.IsType<CyclicNoteAttemptLedger>(recovered.Ledger); Assert.Equal(CyclicNoteAttemptPhase.Confirmed, Assert.Single(terminal.Entries).Phase); Assert.Equal(terminal, store.Read().Ledger);
                Assert.True(PersistentLockReleasedProbe.IsReleased(archivePath));
            }
            finally { held?.Dispose(); if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
        }
        {
            var root = Path.Combine(Path.GetTempPath(), "mygarden-note-repair-lock-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
            var ledgerPath = Path.Combine(root, "attempts.json"); var archivePath = Path.Combine(root, "archive", "bundle.json"); CyclicNoteRewardEvidenceFileLease? held = null;
            try
            {
                var store = new CyclicNoteAttemptFileStore(ledgerPath, new FileSystemLedgerStorage()); var coordinator = Seed(store, unknown: false); var evidence = Evidence(); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, coordinator.ConfirmInFlightFromEvidence(evidence).Status); var ledgerRaw = File.ReadAllText(ledgerPath); var archive = new CyclicNoteRewardEvidenceFileStore(archivePath, new FileSystemLedgerStorage());
                held = archive.TryAcquireExclusiveLease(out var heldError); Assert.NotNull(held); Assert.Null(heldError);
                var blocked = coordinator.ArchiveConfirmedEvidence(evidence, archive); Assert.Equal(CyclicNoteRewardEvidenceArchiveStatus.ConfirmedArchiveFailed, blocked.Status); Assert.Equal("cyclic-note-evidence-file-lock-busy", blocked.Reason); Assert.Same(evidence, blocked.Evidence); Assert.Equal(ledgerRaw, File.ReadAllText(ledgerPath)); Assert.False(File.Exists(archivePath));
                held.Dispose(); held = null;
                var recovered = coordinator.ArchiveConfirmedEvidence(evidence, archive); Assert.Equal(CyclicNoteRewardEvidenceArchiveStatus.Archived, recovered.Status); Assert.Equal(Json(evidence), Json(archive.Read().Evidence!)); Assert.Equal(ledgerRaw, File.ReadAllText(ledgerPath)); Assert.True(PersistentLockReleasedProbe.IsReleased(archivePath));
                Assert.Equal(2, Directory.GetFiles(root, "*", SearchOption.AllDirectories).Count(f => !f.EndsWith(".lock", StringComparison.Ordinal)));
            }
            finally { held?.Dispose(); if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
        }
    }
    [Fact]
    public void Corrupt_archive_can_be_explicitly_quarantined_without_overwrite_then_confirmed_ledger_archived_to_vacancy()
    {
        var root = Path.Combine(Path.GetTempPath(), "mygarden-note-quarantine-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        var ledgerPath = Path.Combine(root, "attempts.json"); var archivePath = Path.Combine(root, "archive", "bundle.json"); CyclicNoteRewardEvidenceFileLease? held = null;
        try
        {
            var store = new CyclicNoteAttemptFileStore(ledgerPath, new FileSystemLedgerStorage()); var coordinator = Seed(store, unknown: false); var evidence = Evidence(); var confirmed = coordinator.ConfirmInFlightFromEvidence(evidence); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, confirmed.Status); var ledgerRaw = File.ReadAllText(ledgerPath);
            var archive = new CyclicNoteRewardEvidenceFileStore(archivePath, new FileSystemLedgerStorage()); archive.Write(evidence); File.WriteAllText(archivePath, "{broken"); var corruptRaw = File.ReadAllText(archivePath);
            held = archive.TryAcquireExclusiveLease(out _); Assert.NotNull(held); var busy = archive.QuarantineInvalid(Path.Combine(root, "quarantine", "busy.json")); Assert.Equal(CyclicNoteRewardEvidenceQuarantineStatus.Unavailable, busy.Status); Assert.Equal("cyclic-note-evidence-file-lock-busy", busy.Reason); Assert.Equal(corruptRaw, File.ReadAllText(archivePath)); held.Dispose(); held = null;
            var occupiedPath = Path.Combine(root, "occupied.json"); File.WriteAllText(occupiedPath, "keep-existing"); var occupied = archive.QuarantineInvalid(occupiedPath); Assert.Equal(CyclicNoteRewardEvidenceQuarantineStatus.DestinationOccupied, occupied.Status); Assert.Equal("cyclic-note-evidence-quarantine-destination-occupied", occupied.Reason); Assert.Equal(corruptRaw, File.ReadAllText(archivePath)); Assert.Equal("keep-existing", File.ReadAllText(occupiedPath));
            Assert.Throws<ArgumentException>(() => archive.QuarantineInvalid(" ")); Assert.Throws<ArgumentException>(() => archive.QuarantineInvalid(archivePath));
            var quarantinePath = Path.Combine(root, "quarantine", "corrupt.json"); var moved = archive.QuarantineInvalid(quarantinePath); Assert.Equal(CyclicNoteRewardEvidenceQuarantineStatus.Quarantined, moved.Status); Assert.Equal("cyclic-note-evidence-quarantined", moved.Reason); Assert.True(PersistentLockReleasedProbe.IsReleased(archivePath)); Assert.Equal(corruptRaw, File.ReadAllText(quarantinePath)); Assert.Equal(ledgerRaw, File.ReadAllText(ledgerPath)); Assert.False(File.Exists(archivePath));
            var repaired = coordinator.ArchiveConfirmedEvidence(evidence, archive); Assert.Equal(CyclicNoteRewardEvidenceArchiveStatus.Archived, repaired.Status); Assert.Equal(Json(evidence), Json(archive.Read().Evidence!)); Assert.Equal(corruptRaw, File.ReadAllText(quarantinePath)); Assert.Equal(ledgerRaw, File.ReadAllText(ledgerPath));
            var notInvalid = archive.QuarantineInvalid(Path.Combine(root, "never-created.json")); Assert.Equal(CyclicNoteRewardEvidenceQuarantineStatus.SourceNotInvalid, notInvalid.Status); Assert.Equal("cyclic-note-evidence-quarantine-source-not-invalid", notInvalid.Reason); Assert.Equal(Json(evidence), Json(archive.Read().Evidence!));
            var missing = new CyclicNoteRewardEvidenceFileStore(Path.Combine(root, "missing.json"), new FileSystemLedgerStorage()); Assert.Equal(CyclicNoteRewardEvidenceQuarantineStatus.SourceNotInvalid, missing.QuarantineInvalid(Path.Combine(root, "unused.json")).Status); Assert.Empty(Directory.GetFiles(root, "*.tmp", SearchOption.AllDirectories));
        }
        finally { held?.Dispose(); if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }
}