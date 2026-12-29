using System.Collections.Immutable;
using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Rules.CyclicStory;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class CyclicNoteUnknownBundleResolutionTests
{
    private static readonly CyclicNoteRewardPolicy On = new(true);
    private static readonly string Period = " note day ";
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "mygarden-note-unknown-bundle-" + Guid.NewGuid().ToString("N"));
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
    private static void AssertNoChanged(CyclicNoteAttemptCoordinatorResult result, string reason, CyclicNoteAttemptLedger ledger) { Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Rejected, result.Status); Assert.Equal(reason, result.Reason); Assert.Equal(ledger, result.Ledger); }

    [Fact]
    public void Decoded_file_bundle_resolves_real_unknown_confirmed_once_without_archiving_and_terminal_repeat_is_not_unknown()
    {
        var root = TempDir(); var path = Path.Combine(root, "attempts.json"); var evidencePath = Path.Combine(root, "evidence", "unknown.json"); Directory.CreateDirectory(root);
        try
        {
            var store = new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = Seed(store, 2, out var unknown); var evidence = Evidence(); var evidenceStore = new CyclicNoteRewardEvidenceFileStore(evidencePath, new FileSystemLedgerStorage()); evidenceStore.Write(evidence); var evidenceRaw = File.ReadAllText(evidencePath); var decoded = Assert.IsType<CyclicNoteRewardClaimEvidence>(evidenceStore.Read().Evidence);
            var resolved = coordinator.ResolveUnknownFromEvidence(decoded); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, resolved.Status); Assert.Equal("cyclic-note-attempt-unknown-resolved-confirmed", resolved.Reason); var done = Assert.IsType<CyclicNoteAttemptLedger>(resolved.Ledger); var entry = Assert.Single(done.Entries); Assert.Equal(7, entry.AttemptId); Assert.Equal(K(), entry.Key); Assert.Equal(CyclicNoteAttemptPhase.Confirmed, entry.Phase); Assert.Equal(evidenceRaw, File.ReadAllText(evidencePath));
            var inspected = new CyclicNoteAttemptCoordinator(new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage())).Inspect(); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Observed, inspected.Status); Assert.Equal(done, inspected.Ledger); var doneRaw = File.ReadAllText(path);
            AssertNoChanged(coordinator.ResolveUnknownFromEvidence(decoded), "cyclic-note-evidence-attempt-not-unknown", done); Assert.Equal(doneRaw, File.ReadAllText(path)); Assert.Equal(evidenceRaw, File.ReadAllText(evidencePath)); Assert.True(PersistentLockReleasedProbe.IsReleased(path)); Assert.True(PersistentLockReleasedProbe.IsReleased(evidencePath)); Assert.Empty(Directory.GetFiles(root, "*.tmp")); Assert.NotEqual(unknown, done);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Invalid_bundle_wrong_key_unmet_thresholds_other_phases_busy_and_corrupt_never_resolve_the_actual_unknown_or_inflight()
    {
        var root = TempDir(); var path = Path.Combine(root, "attempts.json"); Directory.CreateDirectory(root);
        try
        {
            var store = new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = Seed(store, 2, out var unknown); var evidence = Evidence(); var original = File.ReadAllText(path);
            var checks = new (CyclicNoteRewardClaimEvidence? Evidence, string Reason)[]
            {
                (null, "cyclic-note-evidence-bundle-invalid"), (evidence with { AttemptId = 0 }, "cyclic-note-evidence-bundle-invalid"), (evidence with { Before = Before() with { Slots = ImmutableArray.Create(S(11)) } }, "cyclic-note-evidence-bundle-invalid"),
                (evidence with { Key = new(99, "other-day", 11) }, "cyclic-note-evidence-key-mismatch"), (evidence with { AttemptId = 8 }, "cyclic-note-evidence-attempt-not-found"), (evidence with { EvidenceIndependentOfClaim = false }, "cyclic-note-confirmation-evidence-not-independent"),
                (evidence with { AttributionExclusiveToThisAttempt = false }, "cyclic-note-confirmation-attribution-unproven"), (evidence with { After = After() with { RecvMapReadable = false } }, "cyclic-note-confirmation-snapshot-not-trusted"), (evidence with { After = Before() }, "cyclic-note-confirmation-claimed-state-unconfirmed"),
            };
            foreach (var check in checks) AssertNoChanged(coordinator.ResolveUnknownFromEvidence(check.Evidence), check.Reason, unknown);
            Assert.Equal(original, File.ReadAllText(path)); Assert.Equal(unknown, coordinator.Inspect().Ledger);
            var lease = store.TryAcquireExclusiveLease(out var leaseError); Assert.NotNull(lease); Assert.Null(leaseError); var busy = coordinator.ResolveUnknownFromEvidence(evidence); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Unavailable, busy.Status); Assert.Equal("cyclic-note-attempt-file-lock-busy", busy.Reason); Assert.Null(busy.Ledger); Assert.Equal(original, File.ReadAllText(path)); lease!.Dispose();
            var inFlightPath = Path.Combine(root, "inflight.json"); var inFlightCoordinator = Seed(new CyclicNoteAttemptFileStore(inFlightPath, new FileSystemLedgerStorage()), 1, out var inFlight); var inFlightRaw = File.ReadAllText(inFlightPath); AssertNoChanged(inFlightCoordinator.ResolveUnknownFromEvidence(evidence), "cyclic-note-evidence-attempt-not-unknown", inFlight); Assert.Equal(inFlightRaw, File.ReadAllText(inFlightPath));
            var pendingPath = Path.Combine(root, "pending.json"); var pendingCoordinator = Seed(new CyclicNoteAttemptFileStore(pendingPath, new FileSystemLedgerStorage()), 0, out var pending); AssertNoChanged(pendingCoordinator.ResolveUnknownFromEvidence(evidence), "cyclic-note-evidence-attempt-not-unknown", pending);
            var brokenPath = Path.Combine(root, "broken.json"); const string corrupt = "{\"version\":1,\"entries\":[null]}"; File.WriteAllText(brokenPath, corrupt); var broken = new CyclicNoteAttemptCoordinator(new CyclicNoteAttemptFileStore(brokenPath, new FileSystemLedgerStorage())).ResolveUnknownFromEvidence(evidence); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Unavailable, broken.Status); Assert.Equal("cyclic-note-attempt-schema-invalid", broken.Reason); Assert.Null(broken.Ledger); Assert.Equal(corrupt, File.ReadAllText(brokenPath)); Assert.Empty(Directory.GetFiles(root, "*.tmp"));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Unknown_bundle_resolution_real_readonly_persistence_failure_keeps_unknown_and_retry_only_after_restore_confirms()
    {
        var root = TempDir(); var path = Path.Combine(root, "attempts.json"); Directory.CreateDirectory(root);
        try
        {
            var store = new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = Seed(store, 2, out var unknown); var evidence = Evidence(); var original = File.ReadAllText(path);
            File.SetAttributes(path, FileAttributes.ReadOnly);
            try
            {
                var failed = coordinator.ResolveUnknownFromEvidence(evidence); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.PersistenceFailed, failed.Status); Assert.Equal("cyclic-note-attempt-persist-failed", failed.Reason); Assert.Null(failed.Ledger); Assert.Equal(original, File.ReadAllText(path)); var readBack = store.Read(); Assert.Equal(CyclicNoteAttemptFileStatus.Valid, readBack.Status); Assert.Equal(unknown, readBack.Ledger); Assert.Equal(CyclicNoteAttemptPhase.Unknown, Assert.Single(readBack.Ledger!.Entries).Phase);
            }
            finally { File.SetAttributes(path, FileAttributes.Normal); }
            var retried = coordinator.ResolveUnknownFromEvidence(evidence); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, retried.Status); Assert.Equal("cyclic-note-attempt-unknown-resolved-confirmed", retried.Reason); var done = Assert.IsType<CyclicNoteAttemptLedger>(retried.Ledger); Assert.Equal(CyclicNoteAttemptPhase.Confirmed, Assert.Single(done.Entries).Phase); Assert.Equal(done, store.Read().Ledger); Assert.Equal("attempts.json", Path.GetFileName(Assert.Single(Directory.GetFiles(root), f => !f.EndsWith(".lock", StringComparison.Ordinal)))); Assert.True(PersistentLockReleasedProbe.IsReleased(path)); Assert.Empty(Directory.GetFiles(root, "*.tmp"));
        }
        finally { if (File.Exists(path)) File.SetAttributes(path, FileAttributes.Normal); if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }
}