using System.Collections.Immutable;
using System.Reflection;
using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Rules.CyclicStory;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class CyclicNoteEvidenceArchivePolicyTests
{
    private static readonly CyclicNoteRewardPolicy On = new(true);
    private static readonly string Period = " note day ";
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "mygarden-note-archive-policy-" + Guid.NewGuid().ToString("N"));
    private static CyclicNoteTaskSlot S(long id, CyclicNoteFact claimed = CyclicNoteFact.No, CyclicNoteFact done = CyclicNoteFact.Yes, CyclicNoteFact ready = CyclicNoteFact.Yes) => new(id, done, ready, claimed);
    private static CyclicNoteRewardReadModel Model(params CyclicNoteTaskSlot[] slots) => new(true, 4002, 2, 99, true, true, true, true, true, slots.ToImmutableArray());
    private static CyclicNoteRewardReadModel Before() => Model(S(11), S(22, done: CyclicNoteFact.No), S(33));
    private static CyclicNoteRewardReadModel After() => Model(S(11, claimed: CyclicNoteFact.Yes), S(22, done: CyclicNoteFact.No), S(33));
    private static CyclicNoteAttemptKey K() => new(99, Period, 11);
    private static CyclicNoteRewardClaimEvidence Evidence() => new(7, K(), Before(), After(), true, true);
    private static CyclicNoteRewardClaimEvidence Alternate() => Evidence() with { After = Model(S(11, claimed: CyclicNoteFact.Yes, ready: CyclicNoteFact.No), S(22, done: CyclicNoteFact.No), S(33)) };
    private static string Json(CyclicNoteRewardClaimEvidence evidence) => CyclicNoteRewardClaimEvidenceCodec.Serialize(evidence);
    private static CyclicNoteRewardEvidenceFileRead Read(CyclicNoteRewardEvidenceFileStatus status, CyclicNoteRewardClaimEvidence? ev = null, string? error = null) => new(status, ev, error);

    [Fact]
    public void Pure_policy_writes_vacant_keeps_exact_preserves_invalid_and_requires_explicit_consent_for_different_valid_bundle()
    {
        var proposed = Evidence(); var other = Alternate(); Assert.NotEqual(Json(proposed), Json(other));
        var vacant = CyclicNoteRewardEvidenceArchivePolicy.Evaluate(proposed, Read(CyclicNoteRewardEvidenceFileStatus.Missing)); Assert.True(vacant.Allowed); Assert.True(vacant.NeedsWrite); Assert.Equal(CyclicNoteRewardEvidenceArchiveDisposition.WriteVacant, vacant.Disposition); Assert.Equal("cyclic-note-evidence-archive-target-vacant", vacant.Reason);
        var exact = CyclicNoteRewardEvidenceArchivePolicy.Evaluate(proposed, Read(CyclicNoteRewardEvidenceFileStatus.Valid, proposed)); Assert.True(exact.Allowed); Assert.False(exact.NeedsWrite); Assert.Equal(CyclicNoteRewardEvidenceArchiveDisposition.AlreadyExact, exact.Disposition); Assert.Equal("cyclic-note-evidence-archive-already-exact", exact.Reason);
        var invalid = CyclicNoteRewardEvidenceArchivePolicy.Evaluate(proposed, Read(CyclicNoteRewardEvidenceFileStatus.Invalid, null, "cyclic-note-evidence-json-invalid"), allowOverwriteExistingDifferentEvidence: true); Assert.False(invalid.Allowed); Assert.False(invalid.NeedsWrite); Assert.Equal(CyclicNoteRewardEvidenceArchiveDisposition.PreserveInvalidExisting, invalid.Disposition); Assert.Equal("cyclic-note-evidence-archive-invalid-existing-preserved", invalid.Reason);
        var different = CyclicNoteRewardEvidenceArchivePolicy.Evaluate(proposed, Read(CyclicNoteRewardEvidenceFileStatus.Valid, other)); Assert.False(different.Allowed); Assert.False(different.NeedsWrite); Assert.Equal(CyclicNoteRewardEvidenceArchiveDisposition.RejectDifferentExisting, different.Disposition); Assert.Equal("cyclic-note-evidence-archive-different-existing", different.Reason);
        var consent = CyclicNoteRewardEvidenceArchivePolicy.Evaluate(proposed, Read(CyclicNoteRewardEvidenceFileStatus.Valid, other), allowOverwriteExistingDifferentEvidence: true); Assert.True(consent.Allowed); Assert.True(consent.NeedsWrite); Assert.Equal(CyclicNoteRewardEvidenceArchiveDisposition.OverwriteWithConsent, consent.Disposition); Assert.Equal("cyclic-note-evidence-archive-overwrite-consented", consent.Reason);
        foreach (var bad in new CyclicNoteRewardClaimEvidence?[] { null, proposed with { AttemptId = 0 }, proposed with { Before = Before() with { Slots = ImmutableArray.Create(S(11)) } } }) { var rejected = CyclicNoteRewardEvidenceArchivePolicy.Evaluate(bad, Read(CyclicNoteRewardEvidenceFileStatus.Missing)); Assert.False(rejected.Allowed); Assert.False(rejected.NeedsWrite); Assert.Equal(CyclicNoteRewardEvidenceArchiveDisposition.RejectInvalidProposed, rejected.Disposition); Assert.Equal("cyclic-note-evidence-archive-proposed-invalid", rejected.Reason); }
        Assert.Throws<ArgumentNullException>(() => CyclicNoteRewardEvidenceArchivePolicy.Evaluate(proposed, null!)); Assert.Single(typeof(CyclicNoteRewardEvidenceArchivePolicy).GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly));
    }

    [Fact]
    public void Repair_policy_prevents_overwriting_different_or_corrupt_archive_but_allows_exact_noop_under_readonly_and_explicit_consented_replacement()
    {
        var root = TempDir(); Directory.CreateDirectory(root); var path = Path.Combine(root, "attempts.json"); var archivePath = Path.Combine(root, "archive", "bundle.json");
        try
        {
            var store = new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = new CyclicNoteAttemptCoordinator(store); var evidence = Evidence(); var alternate = Alternate();
            Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, coordinator.AdmitAndReserveFirst(7, On, Before(), Period).Status); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, coordinator.MarkInFlightIfStillEligible(7, On, Before(), Period).Status); var confirmed = coordinator.ConfirmInFlightFromEvidence(evidence); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, confirmed.Status); var done = Assert.IsType<CyclicNoteAttemptLedger>(confirmed.Ledger); var ledgerRaw = File.ReadAllText(path); var evidenceStore = new CyclicNoteRewardEvidenceFileStore(archivePath, new FileSystemLedgerStorage());
            var first = coordinator.ArchiveConfirmedEvidence(evidence, evidenceStore); Assert.Equal(CyclicNoteRewardEvidenceArchiveStatus.Archived, first.Status); Assert.Equal(done, first.Ledger); var firstRaw = File.ReadAllText(archivePath); Assert.Equal(Json(evidence), Json(evidenceStore.Read().Evidence!));
            File.SetAttributes(archivePath, FileAttributes.ReadOnly);
            try
            {
                var exactNoop = coordinator.ArchiveConfirmedEvidence(evidence, evidenceStore); Assert.Equal(CyclicNoteRewardEvidenceArchiveStatus.Archived, exactNoop.Status); Assert.Equal(done, exactNoop.Ledger); Assert.Equal(firstRaw, File.ReadAllText(archivePath)); Assert.Equal(ledgerRaw, File.ReadAllText(path));
                var protectedOld = coordinator.ArchiveConfirmedEvidence(alternate, evidenceStore); Assert.Equal(CyclicNoteRewardEvidenceArchiveStatus.ConfirmedArchiveFailed, protectedOld.Status); Assert.Equal("cyclic-note-evidence-archive-different-existing", protectedOld.Reason); Assert.Equal(done, protectedOld.Ledger); Assert.Same(alternate, protectedOld.Evidence); Assert.Equal(firstRaw, File.ReadAllText(archivePath)); Assert.Equal(ledgerRaw, File.ReadAllText(path));
            }
            finally { File.SetAttributes(archivePath, FileAttributes.Normal); }
            var consented = coordinator.ArchiveConfirmedEvidence(alternate, evidenceStore, allowOverwriteExistingDifferentEvidence: true); Assert.Equal(CyclicNoteRewardEvidenceArchiveStatus.Archived, consented.Status); Assert.Equal(done, consented.Ledger); Assert.Equal(Json(alternate), Json(evidenceStore.Read().Evidence!)); Assert.NotEqual(firstRaw, File.ReadAllText(archivePath)); Assert.Equal(ledgerRaw, File.ReadAllText(path));
            var invalidPath = Path.Combine(root, "invalid-archive", "bundle.json"); var invalidStore = new CyclicNoteRewardEvidenceFileStore(invalidPath, new FileSystemLedgerStorage()); invalidStore.Write(alternate); const string corrupt = "{not-json"; File.WriteAllText(invalidPath, corrupt); var preserved = coordinator.ArchiveConfirmedEvidence(evidence, invalidStore, allowOverwriteExistingDifferentEvidence: true); Assert.Equal(CyclicNoteRewardEvidenceArchiveStatus.ConfirmedArchiveFailed, preserved.Status); Assert.Equal("cyclic-note-evidence-archive-invalid-existing-preserved", preserved.Reason); Assert.Equal(done, preserved.Ledger); Assert.Equal(corrupt, File.ReadAllText(invalidPath)); Assert.Equal(ledgerRaw, File.ReadAllText(path));
            Assert.Equal("attempts.json", Path.GetFileName(Assert.Single(Directory.GetFiles(root), f => !f.EndsWith(".lock", StringComparison.Ordinal)))); Assert.True(PersistentLockReleasedProbe.IsReleased(path)); Assert.True(PersistentLockReleasedProbe.IsReleased(archivePath)); Assert.Empty(Directory.GetFiles(root, "*.tmp"));
        }
        finally { foreach (var file in Directory.Exists(root) ? Directory.GetFiles(root, "*", SearchOption.AllDirectories) : []) File.SetAttributes(file, FileAttributes.Normal); if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }
}