using System.Collections.Immutable;
using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Rules.CyclicStory;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class CyclicNoteRewardEvidenceReviewTests
{
    private static readonly CyclicNoteRewardPolicy On = new(true);
    private static readonly string Period = " note day ";
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "mygarden-note-evidence-review-" + Guid.NewGuid().ToString("N"));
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
    private static void AssertNoReview(CyclicNoteRewardClaimEvidenceReviewResult result, string reason, CyclicNoteAttemptLedger ledger) { Assert.Equal(CyclicNoteRewardEvidenceReviewStatus.NotConfirmed, result.Status); Assert.Equal(reason, result.Reason); Assert.Equal(ledger, result.Ledger); }

    [Fact]
    public void Persisted_roundtrip_evidence_reviews_actual_inflight_without_writing_and_remains_only_a_view_until_explicit_confirmation()
    {
        var root = TempDir(); var path = Path.Combine(root, "attempts.json"); var evidencePath = Path.Combine(root, "evidence", "review.json"); Directory.CreateDirectory(root);
        try
        {
            var store = new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = Seed(store, inFlight: true, out var inFlight); var original = File.ReadAllText(path); var evidence = Evidence(); var evidenceStore = new CyclicNoteRewardEvidenceFileStore(evidencePath, new FileSystemLedgerStorage()); evidenceStore.Write(evidence); var evidenceRaw = File.ReadAllText(evidencePath);
            var loaded = evidenceStore.Read(); Assert.Equal(CyclicNoteRewardEvidenceFileStatus.Valid, loaded.Status); var decoded = Assert.IsType<CyclicNoteRewardClaimEvidence>(loaded.Evidence); var reviewed = coordinator.ReviewRewardClaimEvidence(decoded);
            Assert.Equal(CyclicNoteRewardEvidenceReviewStatus.Confirmed, reviewed.Status); Assert.Equal("cyclic-note-confirmation-evidence-observed", reviewed.Reason); Assert.Equal(inFlight, reviewed.Ledger); Assert.Equal(evidenceRaw, CyclicNoteRewardClaimEvidenceCodec.Serialize(reviewed.Evidence)); Assert.Equal(original, File.ReadAllText(path)); Assert.Equal(evidenceRaw, File.ReadAllText(evidencePath));
            Assert.Equal(CyclicNoteAttemptPhase.InFlight, Assert.Single(coordinator.Inspect().Ledger!.Entries).Phase);
            var confirmed = coordinator.ConfirmInFlightFromEvidence(7, decoded.Before, decoded.After, decoded.EvidenceIndependentOfClaim, decoded.AttributionExclusiveToThisAttempt); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, confirmed.Status); Assert.Equal("cyclic-note-attempt-confirmed", confirmed.Reason); var terminal = Assert.IsType<CyclicNoteAttemptLedger>(confirmed.Ledger);
            AssertNoReview(coordinator.ReviewRewardClaimEvidence(decoded), "cyclic-note-evidence-attempt-not-awaiting-confirmation", terminal); Assert.Equal(evidenceRaw, File.ReadAllText(evidencePath));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Wrong_key_or_attestation_nonconfirming_or_invalid_bundle_reports_not_confirmed_on_real_inflight_while_busy_corrupt_or_missing_ledgers_do_not_claim_state()
    {
        var root = TempDir(); var path = Path.Combine(root, "attempts.json"); Directory.CreateDirectory(root);
        try
        {
            var store = new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = Seed(store, inFlight: true, out var inFlight); var original = File.ReadAllText(path); var evidence = Evidence();
            var checks = new (CyclicNoteRewardClaimEvidence Evidence, string Reason)[]
            {
                (evidence with { EvidenceIndependentOfClaim = false }, "cyclic-note-confirmation-evidence-not-independent"),
                (evidence with { After = Before() }, "cyclic-note-confirmation-claimed-state-unconfirmed"),
                (evidence with { Key = new(99, "other-day", 11) }, "cyclic-note-evidence-key-mismatch"),
                (evidence with { AttemptId = 8 }, "cyclic-note-evidence-attempt-not-found"),
                (evidence with { AttemptId = 0 }, "cyclic-note-evidence-bundle-invalid"),
            };
            foreach (var check in checks) AssertNoReview(coordinator.ReviewRewardClaimEvidence(check.Evidence), check.Reason, inFlight);
            Assert.Equal(original, File.ReadAllText(path)); Assert.Equal(inFlight, coordinator.Inspect().Ledger);
            var lease = store.TryAcquireExclusiveLease(out var leaseError); Assert.NotNull(lease); Assert.Null(leaseError); var busy = coordinator.ReviewRewardClaimEvidence(evidence); Assert.Equal(CyclicNoteRewardEvidenceReviewStatus.Unavailable, busy.Status); Assert.Equal("cyclic-note-attempt-file-lock-busy", busy.Reason); Assert.Null(busy.Ledger); Assert.Null(busy.Evidence); Assert.Equal(original, File.ReadAllText(path)); lease!.Dispose();
            var missingPath = Path.Combine(root, "missing.json"); var missing = new CyclicNoteAttemptCoordinator(new CyclicNoteAttemptFileStore(missingPath, new FileSystemLedgerStorage())).ReviewRewardClaimEvidence(evidence); AssertNoReview(missing, "cyclic-note-evidence-attempt-not-found", CyclicNoteAttemptLedger.Empty); Assert.False(File.Exists(missingPath));
            var pendingPath = Path.Combine(root, "pending.json"); var pendingCoordinator = Seed(new CyclicNoteAttemptFileStore(pendingPath, new FileSystemLedgerStorage()), inFlight: false, out var pending); var pendingRaw = File.ReadAllText(pendingPath); AssertNoReview(pendingCoordinator.ReviewRewardClaimEvidence(evidence), "cyclic-note-evidence-attempt-not-awaiting-confirmation", pending); Assert.Equal(pendingRaw, File.ReadAllText(pendingPath));
            var brokenPath = Path.Combine(root, "broken.json"); const string corrupt = "{\"version\":1,\"entries\":[null]}"; File.WriteAllText(brokenPath, corrupt); var broken = new CyclicNoteAttemptCoordinator(new CyclicNoteAttemptFileStore(brokenPath, new FileSystemLedgerStorage())).ReviewRewardClaimEvidence(evidence); Assert.Equal(CyclicNoteRewardEvidenceReviewStatus.Unavailable, broken.Status); Assert.Equal("cyclic-note-attempt-schema-invalid", broken.Reason); Assert.Null(broken.Ledger); Assert.Null(broken.Evidence); Assert.Equal(corrupt, File.ReadAllText(brokenPath));
            var names = Directory.GetFiles(root).Where(f => !f.EndsWith(".lock", StringComparison.Ordinal)).Select(p => Path.GetFileName(p)!).Order().ToArray(); Assert.Equal(3, names.Length); Assert.True(PersistentLockReleasedProbe.IsReleased(path)); Assert.True(PersistentLockReleasedProbe.IsReleased(pendingPath)); Assert.Empty(Directory.GetFiles(root, "*.tmp"));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Readonly_attempt_file_allows_positive_review_without_writing_but_real_confirmation_persistence_failure_keeps_inflight_until_restore()
    {
        var root = TempDir(); var path = Path.Combine(root, "attempts.json"); Directory.CreateDirectory(root);
        try
        {
            var store = new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = Seed(store, inFlight: true, out var inFlight); var evidence = Evidence(); var original = File.ReadAllText(path);
            File.SetAttributes(path, FileAttributes.ReadOnly);
            try
            {
                var viewed = coordinator.ReviewRewardClaimEvidence(evidence); Assert.Equal(CyclicNoteRewardEvidenceReviewStatus.Confirmed, viewed.Status); Assert.Equal("cyclic-note-confirmation-evidence-observed", viewed.Reason); Assert.Equal(inFlight, viewed.Ledger); Assert.Equal(original, File.ReadAllText(path));
                var failed = coordinator.ConfirmInFlightFromEvidence(7, Before(), After(), true, true); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.PersistenceFailed, failed.Status); Assert.Equal("cyclic-note-attempt-persist-failed", failed.Reason); Assert.Null(failed.Ledger); Assert.Equal(original, File.ReadAllText(path));
                var readBack = store.Read(); Assert.Equal(CyclicNoteAttemptFileStatus.Valid, readBack.Status); Assert.Equal(inFlight, readBack.Ledger);
            }
            finally { File.SetAttributes(path, FileAttributes.Normal); }
            var confirmed = coordinator.ConfirmInFlightFromEvidence(7, Before(), After(), true, true); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, confirmed.Status); var terminal = Assert.IsType<CyclicNoteAttemptLedger>(confirmed.Ledger); AssertNoReview(coordinator.ReviewRewardClaimEvidence(evidence), "cyclic-note-evidence-attempt-not-awaiting-confirmation", terminal); Assert.Equal("attempts.json", Path.GetFileName(Assert.Single(Directory.GetFiles(root), f => !f.EndsWith(".lock", StringComparison.Ordinal)))); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (File.Exists(path)) File.SetAttributes(path, FileAttributes.Normal); if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }
}