using System.Collections.Immutable;
using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Rules.CyclicStory;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class CyclicNoteEvidenceConfirmationCoordinatorTests
{
    private static readonly CyclicNoteRewardPolicy On = new(true);
    private static readonly string Period = " note day ";
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "mygarden-cyclic-note-evidence-confirm-" + Guid.NewGuid().ToString("N"));
    private static CyclicNoteTaskSlot S(long id, CyclicNoteFact claimed = CyclicNoteFact.No, CyclicNoteFact done = CyclicNoteFact.Yes, CyclicNoteFact ready = CyclicNoteFact.Yes) => new(id, done, ready, claimed);
    private static CyclicNoteRewardReadModel Model(params CyclicNoteTaskSlot[] slots) => new(true, 4002, 2, 99, true, true, true, true, true, slots.ToImmutableArray());
    private static CyclicNoteRewardReadModel Before() => Model(S(11), S(22, done: CyclicNoteFact.No), S(33));
    private static CyclicNoteRewardReadModel After(CyclicNoteFact claimed = CyclicNoteFact.Yes, CyclicNoteFact done = CyclicNoteFact.Yes, CyclicNoteFact ready = CyclicNoteFact.Yes) => Model(S(11, claimed, done, ready), S(22, done: CyclicNoteFact.No), S(33));
    private static CyclicNoteAttemptKey K(long task = 11) => new(99, Period, task);
    private static CyclicNoteAttemptCoordinator InFlight(CyclicNoteAttemptFileStore store, out CyclicNoteAttemptLedger inFlight)
    {
        var coordinator = new CyclicNoteAttemptCoordinator(store);
        Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, coordinator.AdmitAndReserveFirst(7, On, Before(), Period).Status);
        var started = coordinator.MarkInFlight(7); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, started.Status);
        inFlight = Assert.IsType<CyclicNoteAttemptLedger>(started.Ledger); Assert.Equal(CyclicNoteAttemptPhase.InFlight, Assert.Single(inFlight.Entries).Phase);
        return coordinator;
    }

    [Fact]
    public void Evidence_confirms_actual_persisted_inflight_entry_only_once_and_corrected_claimable_model_can_preflight_next_task()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "attempts.json"); Directory.CreateDirectory(dir);
        try
        {
            var store = new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = InFlight(store, out var inFlight);
            Assert.Equal(7, Assert.Single(inFlight.Entries).AttemptId); Assert.Equal(K(), Assert.Single(inFlight.Entries).Key);
            var confirmed = coordinator.ConfirmInFlightFromEvidence(7, Before(), After(), true, true);
            Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, confirmed.Status); Assert.Equal("cyclic-note-attempt-confirmed", confirmed.Reason);
            var done = Assert.IsType<CyclicNoteAttemptLedger>(confirmed.Ledger); var entry = Assert.Single(done.Entries); Assert.Equal(7, entry.AttemptId); Assert.Equal(K(), entry.Key); Assert.Equal(CyclicNoteAttemptPhase.Confirmed, entry.Phase);
            var doneBytes = File.ReadAllText(path); var restartedStore = new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage()); var restarted = new CyclicNoteAttemptCoordinator(restartedStore);
            var inspected = restarted.Inspect(); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Observed, inspected.Status); Assert.Equal(done, inspected.Ledger);
            var again = restarted.ConfirmInFlightFromEvidence(7, Before(), After(), true, true); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Rejected, again.Status); Assert.Equal("cyclic-note-confirmation-attempt-not-inflight", again.Reason); Assert.Equal(done, again.Ledger); Assert.Equal(doneBytes, File.ReadAllText(path));
            var preflight = new CyclicNoteRewardAdmissionFilePreflight(restartedStore);
            var stale = preflight.Evaluate(On, Before(), Period); Assert.Equal(CyclicNoteRewardAdmissionFileStatus.Rejected, stale.Status); Assert.Equal("cyclic-note-admission-target-already-recorded", stale.Reason); Assert.Equal(done, stale.ObservedLedger); Assert.Empty(stale.Candidates);
            var refreshed = preflight.Evaluate(On, After(), Period); Assert.Equal(CyclicNoteRewardAdmissionFileStatus.Candidate, refreshed.Status); Assert.Equal(done, refreshed.ObservedLedger); Assert.Equal(33, Assert.Single(refreshed.Candidates).TaskId); Assert.Equal(doneBytes, File.ReadAllText(path));
            Assert.Equal("attempts.json", Path.GetFileName(Assert.Single(Directory.GetFiles(dir), f => !f.EndsWith(".lock", StringComparison.Ordinal)))); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Unproven_evidence_busy_lease_missing_or_pending_ledger_rejects_or_unavailable_without_writing_the_real_inflight_state()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "attempts.json"); Directory.CreateDirectory(dir);
        try
        {
            var store = new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = InFlight(store, out var inFlight); var original = File.ReadAllText(path);
            var stale = coordinator.ConfirmInFlightFromEvidence(7, Before(), Before(), true, true); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Rejected, stale.Status); Assert.Equal("cyclic-note-confirmation-claimed-state-unconfirmed", stale.Reason); Assert.Equal(inFlight, stale.Ledger);
            var unfinished = coordinator.ConfirmInFlightFromEvidence(7, Before(), After(done: CyclicNoteFact.No), true, true); Assert.Equal("cyclic-note-confirmation-completion-unconfirmed", unfinished.Reason); Assert.Equal(inFlight, unfinished.Ledger);
            var notIndependent = coordinator.ConfirmInFlightFromEvidence(7, Before(), After(), false, true); Assert.Equal("cyclic-note-confirmation-evidence-not-independent", notIndependent.Reason); Assert.Equal(inFlight, notIndependent.Ledger);
            var notExclusive = coordinator.ConfirmInFlightFromEvidence(7, Before(), After(), true, false); Assert.Equal("cyclic-note-confirmation-attribution-unproven", notExclusive.Reason); Assert.Equal(inFlight, notExclusive.Ledger);
            Assert.Equal("cyclic-note-confirmation-snapshot-not-trusted", coordinator.ConfirmInFlightFromEvidence(7, null, After(), true, true).Reason); Assert.Equal("cyclic-note-confirmation-batch-mismatch", coordinator.ConfirmInFlightFromEvidence(7, Before() with { BatchId = 100 }, After(), true, true).Reason);
            Assert.Equal("cyclic-note-confirmation-attempt-not-found", coordinator.ConfirmInFlightFromEvidence(8, Before(), After(), true, true).Reason); Assert.Equal("cyclic-note-confirmation-target-missing", coordinator.ConfirmInFlightFromEvidence(7, Model(S(22, done: CyclicNoteFact.No), S(33), S(44)), After(), true, true).Reason); Assert.Equal("cyclic-note-confirmation-baseline-not-claimable", coordinator.ConfirmInFlightFromEvidence(7, After(), After(), true, true).Reason);
            foreach (var rejected in new[] { stale, unfinished, notIndependent, notExclusive }) Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Rejected, rejected.Status);
            Assert.Equal(original, File.ReadAllText(path)); Assert.Equal(inFlight, coordinator.Inspect().Ledger);
            var lease = store.TryAcquireExclusiveLease(out var leaseError); Assert.NotNull(lease); Assert.Null(leaseError);
            var busy = coordinator.ConfirmInFlightFromEvidence(7, Before(), After(), true, true); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Unavailable, busy.Status); Assert.Equal("cyclic-note-attempt-file-lock-busy", busy.Reason); Assert.Null(busy.Ledger); Assert.Equal(original, File.ReadAllText(path));
            lease!.Dispose(); Assert.Equal(inFlight, coordinator.Inspect().Ledger);
            var missingStore = new CyclicNoteAttemptFileStore(Path.Combine(dir, "missing.json"), new FileSystemLedgerStorage()); var missing = new CyclicNoteAttemptCoordinator(missingStore).ConfirmInFlightFromEvidence(7, Before(), After(), true, true); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Rejected, missing.Status); Assert.Equal("cyclic-note-confirmation-attempt-not-found", missing.Reason); Assert.Equal(CyclicNoteAttemptLedger.Empty, missing.Ledger); Assert.False(File.Exists(Path.Combine(dir, "missing.json")));
            var pendingPath = Path.Combine(dir, "pending.json"); var pendingCoordinator = new CyclicNoteAttemptCoordinator(new CyclicNoteAttemptFileStore(pendingPath, new FileSystemLedgerStorage())); var pending = Assert.IsType<CyclicNoteAttemptLedger>(pendingCoordinator.Reserve(1, K()).Ledger); var pendingBytes = File.ReadAllText(pendingPath);
            var refused = pendingCoordinator.ConfirmInFlightFromEvidence(1, Before(), After(), true, true); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Rejected, refused.Status); Assert.Equal("cyclic-note-confirmation-attempt-not-inflight", refused.Reason); Assert.Equal(pending, refused.Ledger); Assert.Equal(pendingBytes, File.ReadAllText(pendingPath));
            var names = Directory.GetFiles(dir).Where(f => !f.EndsWith(".lock", StringComparison.Ordinal)).Select(p => Path.GetFileName(p)!).Order().ToArray(); Assert.Equal(2, names.Length); Assert.Contains("attempts.json", names); Assert.Contains("pending.json", names); Assert.True(PersistentLockReleasedProbe.IsReleased(path)); Assert.True(PersistentLockReleasedProbe.IsReleased(pendingPath));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Real_readonly_write_failure_keeps_confirmed_unproven_and_corrupt_state_unavailable_then_retry_succeeds_after_restore()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "attempts.json"); Directory.CreateDirectory(dir);
        try
        {
            var store = new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = InFlight(store, out var inFlight); var original = File.ReadAllText(path);
            File.SetAttributes(path, FileAttributes.ReadOnly);
            try
            {
                var failed = coordinator.ConfirmInFlightFromEvidence(7, Before(), After(), true, true); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.PersistenceFailed, failed.Status); Assert.Equal("cyclic-note-attempt-persist-failed", failed.Reason); Assert.Null(failed.Ledger); Assert.Equal(original, File.ReadAllText(path));
                var readBack = store.Read(); Assert.Equal(CyclicNoteAttemptFileStatus.Valid, readBack.Status); Assert.Equal(inFlight, readBack.Ledger); Assert.Equal("attempts.json", Path.GetFileName(Assert.Single(Directory.GetFiles(dir), f => !f.EndsWith(".lock", StringComparison.Ordinal)))); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
            }
            finally { File.SetAttributes(path, FileAttributes.Normal); }
            var retried = coordinator.ConfirmInFlightFromEvidence(7, Before(), After(), true, true); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, retried.Status); Assert.Equal("cyclic-note-attempt-confirmed", retried.Reason); var confirmed = Assert.IsType<CyclicNoteAttemptLedger>(retried.Ledger); Assert.Equal(CyclicNoteAttemptPhase.Confirmed, Assert.Single(confirmed.Entries).Phase); Assert.Equal("attempts.json", Path.GetFileName(Assert.Single(Directory.GetFiles(dir), f => !f.EndsWith(".lock", StringComparison.Ordinal))));
            var brokenPath = Path.Combine(dir, "broken.json"); const string corrupt = "{\"version\":1,\"entries\":[null]}"; File.WriteAllText(brokenPath, corrupt);
            var broken = new CyclicNoteAttemptCoordinator(new CyclicNoteAttemptFileStore(brokenPath, new FileSystemLedgerStorage())).ConfirmInFlightFromEvidence(7, Before(), After(), true, true); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Unavailable, broken.Status); Assert.Equal("cyclic-note-attempt-schema-invalid", broken.Reason); Assert.Null(broken.Ledger); Assert.Equal(corrupt, File.ReadAllText(brokenPath)); Assert.True(PersistentLockReleasedProbe.IsReleased(brokenPath)); Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
        }
        finally { if (File.Exists(path)) File.SetAttributes(path, FileAttributes.Normal); if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }
}