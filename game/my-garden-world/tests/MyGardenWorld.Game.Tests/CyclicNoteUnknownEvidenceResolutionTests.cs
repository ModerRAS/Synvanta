using System.Collections.Immutable;
using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Rules.CyclicStory;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class CyclicNoteUnknownEvidenceResolutionTests
{
    private static readonly CyclicNoteRewardPolicy On = new(true);
    private static readonly string Period = " note day ";
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "mygarden-cyclic-note-unknown-evidence-" + Guid.NewGuid().ToString("N"));
    private static CyclicNoteTaskSlot S(long id, CyclicNoteFact claimed = CyclicNoteFact.No, CyclicNoteFact done = CyclicNoteFact.Yes, CyclicNoteFact ready = CyclicNoteFact.Yes) => new(id, done, ready, claimed);
    private static CyclicNoteRewardReadModel Model(params CyclicNoteTaskSlot[] slots) => new(true, 4002, 2, 99, true, true, true, true, true, slots.ToImmutableArray());
    private static CyclicNoteRewardReadModel Before() => Model(S(11), S(22, done: CyclicNoteFact.No), S(33));
    private static CyclicNoteRewardReadModel After(CyclicNoteFact claimed = CyclicNoteFact.Yes, CyclicNoteFact done = CyclicNoteFact.Yes, CyclicNoteFact ready = CyclicNoteFact.Yes) => Model(S(11, claimed, done, ready), S(22, done: CyclicNoteFact.No), S(33));
    private static CyclicNoteAttemptKey K(long task = 11) => new(99, Period, task);
    private static CyclicNoteAttemptCoordinator InUnknown(CyclicNoteAttemptFileStore store, out CyclicNoteAttemptLedger unknown)
    {
        var coordinator = new CyclicNoteAttemptCoordinator(store);
        Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, coordinator.AdmitAndReserveFirst(7, On, Before(), Period).Status);
        Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, coordinator.MarkInFlight(7).Status);
        var unknownResult = coordinator.SettleInFlight(7, CyclicNoteAttemptOutcome.Unknown); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, unknownResult.Status);
        unknown = Assert.IsType<CyclicNoteAttemptLedger>(unknownResult.Ledger); Assert.Equal(CyclicNoteAttemptPhase.Unknown, Assert.Single(unknown.Entries).Phase);
        return coordinator;
    }

    [Fact]
    public void Evidence_explicitly_resolves_persisted_unknown_once_without_making_inflight_evaluator_or_other_phases_eligible()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "attempts.json"); Directory.CreateDirectory(dir);
        try
        {
            var store = new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = InUnknown(store, out var unknown);
            var unknownBytes = File.ReadAllText(path); Assert.Equal(7, Assert.Single(unknown.Entries).AttemptId); Assert.Equal(K(), Assert.Single(unknown.Entries).Key);
            var wrongDoor = coordinator.ConfirmInFlightFromEvidence(7, Before(), After(), true, true); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Rejected, wrongDoor.Status); Assert.Equal("cyclic-note-confirmation-attempt-not-inflight", wrongDoor.Reason); Assert.Equal(unknown, wrongDoor.Ledger); Assert.Equal(unknownBytes, File.ReadAllText(path));
            var resolved = coordinator.ResolveUnknownFromEvidence(7, Before(), After(), true, true);
            Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, resolved.Status); Assert.Equal("cyclic-note-attempt-unknown-resolved-confirmed", resolved.Reason);
            var done = Assert.IsType<CyclicNoteAttemptLedger>(resolved.Ledger); var entry = Assert.Single(done.Entries); Assert.Equal(7, entry.AttemptId); Assert.Equal(K(), entry.Key); Assert.Equal(CyclicNoteAttemptPhase.Confirmed, entry.Phase);
            var doneBytes = File.ReadAllText(path); var restartedStore = new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage()); var inspected = new CyclicNoteAttemptCoordinator(restartedStore).Inspect(); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Observed, inspected.Status); Assert.Equal(done, inspected.Ledger);
            var again = coordinator.ResolveUnknownFromEvidence(7, Before(), After(), true, true); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Rejected, again.Status); Assert.Equal("cyclic-note-confirmation-attempt-not-unknown", again.Reason); Assert.Equal(done, again.Ledger); Assert.Equal(doneBytes, File.ReadAllText(path));
            var preflight = new CyclicNoteRewardAdmissionFilePreflight(restartedStore); var stale = preflight.Evaluate(On, Before(), Period); Assert.Equal(CyclicNoteRewardAdmissionFileStatus.Rejected, stale.Status); Assert.Equal("cyclic-note-admission-target-already-recorded", stale.Reason); Assert.Equal(done, stale.ObservedLedger); Assert.Empty(stale.Candidates);
            var refreshed = preflight.Evaluate(On, After(), Period); Assert.Equal(CyclicNoteRewardAdmissionFileStatus.Candidate, refreshed.Status); Assert.Equal(done, refreshed.ObservedLedger); Assert.Equal(33, Assert.Single(refreshed.Candidates).TaskId);
            Assert.Equal("attempts.json", Path.GetFileName(Assert.Single(Directory.GetFiles(dir), f => !f.EndsWith(".lock", StringComparison.Ordinal)))); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Unknown_evidence_failures_busy_lease_missing_and_pending_entries_never_resolve_or_modify_the_actual_unknown()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "attempts.json"); Directory.CreateDirectory(dir);
        try
        {
            var store = new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = InUnknown(store, out var unknown); var original = File.ReadAllText(path);
            var checks = new (CyclicNoteAttemptCoordinatorResult Result, string Reason)[]
            {
                (coordinator.ResolveUnknownFromEvidence(7, Before(), Before(), true, true), "cyclic-note-confirmation-claimed-state-unconfirmed"),
                (coordinator.ResolveUnknownFromEvidence(7, Before(), After(done: CyclicNoteFact.No), true, true), "cyclic-note-confirmation-completion-unconfirmed"),
                (coordinator.ResolveUnknownFromEvidence(7, Before(), After(), false, true), "cyclic-note-confirmation-evidence-not-independent"),
                (coordinator.ResolveUnknownFromEvidence(7, Before(), After(), true, false), "cyclic-note-confirmation-attribution-unproven"),
                (coordinator.ResolveUnknownFromEvidence(7, null, After(), true, true), "cyclic-note-confirmation-snapshot-not-trusted"),
                (coordinator.ResolveUnknownFromEvidence(7, Before() with { BatchId = 100 }, After(), true, true), "cyclic-note-confirmation-batch-mismatch"),
                (coordinator.ResolveUnknownFromEvidence(7, Model(S(22, done: CyclicNoteFact.No), S(33), S(44)), After(), true, true), "cyclic-note-confirmation-target-missing"),
                (coordinator.ResolveUnknownFromEvidence(7, After(), After(), true, true), "cyclic-note-confirmation-baseline-not-claimable"),
                (coordinator.ResolveUnknownFromEvidence(8, Before(), After(), true, true), "cyclic-note-confirmation-attempt-not-found"),
            };
            foreach (var check in checks) { Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Rejected, check.Result.Status); Assert.Equal(check.Reason, check.Result.Reason); Assert.Equal(unknown, check.Result.Ledger); }
            Assert.Equal(original, File.ReadAllText(path)); Assert.Equal(unknown, coordinator.Inspect().Ledger);
            var lease = store.TryAcquireExclusiveLease(out var leaseError); Assert.NotNull(lease); Assert.Null(leaseError);
            var busy = coordinator.ResolveUnknownFromEvidence(7, Before(), After(), true, true); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Unavailable, busy.Status); Assert.Equal("cyclic-note-attempt-file-lock-busy", busy.Reason); Assert.Null(busy.Ledger); Assert.Equal(original, File.ReadAllText(path));
            lease!.Dispose(); Assert.Equal(unknown, coordinator.Inspect().Ledger);
            var missingPath = Path.Combine(dir, "missing.json"); var missing = new CyclicNoteAttemptCoordinator(new CyclicNoteAttemptFileStore(missingPath, new FileSystemLedgerStorage())).ResolveUnknownFromEvidence(7, Before(), After(), true, true); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Rejected, missing.Status); Assert.Equal("cyclic-note-confirmation-attempt-not-found", missing.Reason); Assert.Equal(CyclicNoteAttemptLedger.Empty, missing.Ledger); Assert.False(File.Exists(missingPath));
            var pendingPath = Path.Combine(dir, "pending.json"); var pendingCoordinator = new CyclicNoteAttemptCoordinator(new CyclicNoteAttemptFileStore(pendingPath, new FileSystemLedgerStorage())); var pending = Assert.IsType<CyclicNoteAttemptLedger>(pendingCoordinator.Reserve(1, K()).Ledger); var pendingBytes = File.ReadAllText(pendingPath);
            var refused = pendingCoordinator.ResolveUnknownFromEvidence(1, Before(), After(), true, true); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Rejected, refused.Status); Assert.Equal("cyclic-note-confirmation-attempt-not-unknown", refused.Reason); Assert.Equal(pending, refused.Ledger); Assert.Equal(pendingBytes, File.ReadAllText(pendingPath));
            var names = Directory.GetFiles(dir).Where(f => !f.EndsWith(".lock", StringComparison.Ordinal)).Select(p => Path.GetFileName(p)!).Order().ToArray(); Assert.Equal(2, names.Length); Assert.Contains("attempts.json", names); Assert.Contains("pending.json", names); Assert.True(PersistentLockReleasedProbe.IsReleased(path)); Assert.True(PersistentLockReleasedProbe.IsReleased(pendingPath));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Unknown_evidence_resolution_obeys_cooperative_readonly_persistence_failure_and_corrupt_state_guards_without_false_confirmation()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "attempts.json"); Directory.CreateDirectory(dir);
        try
        {
            var store = new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = InUnknown(store, out var unknown); var original = File.ReadAllText(path);
            File.SetAttributes(path, FileAttributes.ReadOnly);
            try
            {
                var failed = coordinator.ResolveUnknownFromEvidence(7, Before(), After(), true, true); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.PersistenceFailed, failed.Status); Assert.Equal("cyclic-note-attempt-persist-failed", failed.Reason); Assert.Null(failed.Ledger); Assert.Equal(original, File.ReadAllText(path));
                var readBack = store.Read(); Assert.Equal(CyclicNoteAttemptFileStatus.Valid, readBack.Status); Assert.Equal(unknown, readBack.Ledger); Assert.Equal("attempts.json", Path.GetFileName(Assert.Single(Directory.GetFiles(dir), f => !f.EndsWith(".lock", StringComparison.Ordinal)))); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
            }
            finally { File.SetAttributes(path, FileAttributes.Normal); }
            var retried = coordinator.ResolveUnknownFromEvidence(7, Before(), After(), true, true); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, retried.Status); Assert.Equal("cyclic-note-attempt-unknown-resolved-confirmed", retried.Reason); var confirmed = Assert.IsType<CyclicNoteAttemptLedger>(retried.Ledger); Assert.Equal(CyclicNoteAttemptPhase.Confirmed, Assert.Single(confirmed.Entries).Phase); Assert.Equal("attempts.json", Path.GetFileName(Assert.Single(Directory.GetFiles(dir), f => !f.EndsWith(".lock", StringComparison.Ordinal))));
            var brokenPath = Path.Combine(dir, "broken.json"); const string corrupt = "{\"version\":1,\"entries\":[null]}"; File.WriteAllText(brokenPath, corrupt);
            var broken = new CyclicNoteAttemptCoordinator(new CyclicNoteAttemptFileStore(brokenPath, new FileSystemLedgerStorage())).ResolveUnknownFromEvidence(7, Before(), After(), true, true); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Unavailable, broken.Status); Assert.Equal("cyclic-note-attempt-schema-invalid", broken.Reason); Assert.Null(broken.Ledger); Assert.Equal(corrupt, File.ReadAllText(brokenPath)); Assert.True(PersistentLockReleasedProbe.IsReleased(brokenPath)); Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
        }
        finally { if (File.Exists(path)) File.SetAttributes(path, FileAttributes.Normal); if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }
}