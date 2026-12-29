using System.Collections.Immutable;
using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Rules.CyclicStory;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class CyclicNoteGuardedDispatchTests
{
    private static readonly CyclicNoteRewardPolicy On = new(true);
    private static readonly string Period = " note day ";
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "mygarden-cyclic-note-guarded-dispatch-" + Guid.NewGuid().ToString("N"));
    private static CyclicNoteTaskSlot S(long id, CyclicNoteFact claimed = CyclicNoteFact.No, CyclicNoteFact done = CyclicNoteFact.Yes, CyclicNoteFact ready = CyclicNoteFact.Yes) => new(id, done, ready, claimed);
    private static CyclicNoteRewardReadModel Model(params CyclicNoteTaskSlot[] slots) => new(true, 4002, 2, 99, true, true, true, true, true, slots.ToImmutableArray());
    private static CyclicNoteRewardReadModel Before() => Model(S(11), S(22, done: CyclicNoteFact.No), S(33));
    private static CyclicNoteRewardReadModel After(CyclicNoteFact claimed = CyclicNoteFact.Yes, CyclicNoteFact done = CyclicNoteFact.Yes) => Model(S(11, claimed, done), S(22, done: CyclicNoteFact.No), S(33));
    private static CyclicNoteAttemptKey K() => new(99, Period, 11);
    private static CyclicNoteAttemptCoordinator SeedPending(CyclicNoteAttemptFileStore store, out CyclicNoteAttemptLedger pending)
    {
        var coordinator = new CyclicNoteAttemptCoordinator(store);
        var admitted = coordinator.AdmitAndReserveFirst(7, On, Before(), Period); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, admitted.Status); Assert.Equal("cyclic-note-attempt-reserved-in-memory", admitted.Reason);
        pending = Assert.IsType<CyclicNoteAttemptLedger>(admitted.Ledger); var entry = Assert.Single(pending.Entries); Assert.Equal(7, entry.AttemptId); Assert.Equal(K(), entry.Key); Assert.Equal(CyclicNoteAttemptPhase.Pending, entry.Phase);
        return coordinator;
    }

    [Fact]
    public void Fresh_gate_moves_real_pending_to_inflight_persists_it_once_and_then_evidence_can_confirm_without_any_send_step()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "attempts.json"); Directory.CreateDirectory(dir);
        try
        {
            var store = new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = SeedPending(store, out var pending); var rawPending = File.ReadAllText(path);
            var started = coordinator.MarkInFlightIfStillEligible(7, On, Before(), Period); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, started.Status); Assert.Equal("cyclic-note-attempt-inflight", started.Reason);
            var inFlight = Assert.IsType<CyclicNoteAttemptLedger>(started.Ledger); var entry = Assert.Single(inFlight.Entries); Assert.Equal(7, entry.AttemptId); Assert.Equal(K(), entry.Key); Assert.Equal(CyclicNoteAttemptPhase.InFlight, entry.Phase); Assert.NotEqual(rawPending, File.ReadAllText(path));
            var restarted = new CyclicNoteAttemptCoordinator(new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage())); Assert.Equal(CyclicNoteAttemptPhase.InFlight, Assert.Single(Assert.IsType<CyclicNoteAttemptLedger>(restarted.Inspect().Ledger).Entries).Phase);
            var rawInFlight = File.ReadAllText(path); var again = restarted.MarkInFlightIfStillEligible(7, On, Before(), Period); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Rejected, again.Status); Assert.Equal("cyclic-note-dispatch-attempt-not-pending", again.Reason); Assert.Equal(inFlight, again.Ledger); Assert.Equal(rawInFlight, File.ReadAllText(path));
            var confirmed = restarted.ConfirmInFlightFromEvidence(7, Before(), After(), true, true); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, confirmed.Status); Assert.Equal("cyclic-note-attempt-confirmed", confirmed.Reason); Assert.Equal(CyclicNoteAttemptPhase.Confirmed, Assert.Single(Assert.IsType<CyclicNoteAttemptLedger>(confirmed.Ledger).Entries).Phase);
            Assert.Equal("attempts.json", Path.GetFileName(Assert.Single(Directory.GetFiles(dir), f => !f.EndsWith(".lock", StringComparison.Ordinal)))); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Disabled_null_inactive_unreadable_blank_wrong_batch_or_stale_target_and_foreign_lease_all_reject_the_actual_pending_without_writing()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "attempts.json"); Directory.CreateDirectory(dir);
        try
        {
            var store = new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = SeedPending(store, out var pending); var original = File.ReadAllText(path);
            var checks = new (CyclicNoteAttemptCoordinatorResult Result, string Reason)[]
            {
                (coordinator.MarkInFlightIfStillEligible(7, new(false), Before(), Period), "cyclic-note-reward-disabled"),
                (coordinator.MarkInFlightIfStillEligible(7, null, Before(), Period), "cyclic-note-reward-policy-missing"),
                (coordinator.MarkInFlightIfStillEligible(7, On, null, Period), "cyclic-note-reward-model-missing"),
                (coordinator.MarkInFlightIfStillEligible(7, On, Before() with { Phase = 1 }, Period), "cyclic-note-phase-not-active"),
                (coordinator.MarkInFlightIfStillEligible(7, On, Before() with { RecvMapReadable = false }, Period), "cyclic-note-recv-map-unreadable"),
                (coordinator.MarkInFlightIfStillEligible(7, On, Before(), "\t"), "cyclic-note-admission-period-invalid"),
                (coordinator.MarkInFlightIfStillEligible(7, On, Before() with { BatchId = 100 }, Period), "cyclic-note-dispatch-target-mismatch"),
                (coordinator.MarkInFlightIfStillEligible(7, On, Before(), "other-day"), "cyclic-note-dispatch-target-mismatch"),
                (coordinator.MarkInFlightIfStillEligible(7, On, After(), Period), "cyclic-note-dispatch-target-not-claimable"),
                (coordinator.MarkInFlightIfStillEligible(7, On, After(done: CyclicNoteFact.No), Period), "cyclic-note-dispatch-target-not-claimable"),
                (coordinator.MarkInFlightIfStillEligible(8, On, Before(), Period), "cyclic-note-dispatch-attempt-not-found"),
            };
            foreach (var check in checks) { Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Rejected, check.Result.Status); Assert.Equal(check.Reason, check.Result.Reason); Assert.Equal(pending, check.Result.Ledger); }
            Assert.Equal(original, File.ReadAllText(path)); Assert.Equal(pending, coordinator.Inspect().Ledger);
            var lease = store.TryAcquireExclusiveLease(out var leaseError); Assert.NotNull(lease); Assert.Null(leaseError);
            var busy = coordinator.MarkInFlightIfStillEligible(7, On, Before(), Period); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Unavailable, busy.Status); Assert.Equal("cyclic-note-attempt-file-lock-busy", busy.Reason); Assert.Null(busy.Ledger); Assert.Equal(original, File.ReadAllText(path));
            lease!.Dispose(); Assert.Equal(pending, coordinator.Inspect().Ledger);
            var missingPath = Path.Combine(dir, "missing.json"); var missing = new CyclicNoteAttemptCoordinator(new CyclicNoteAttemptFileStore(missingPath, new FileSystemLedgerStorage())).MarkInFlightIfStillEligible(7, On, Before(), Period); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Rejected, missing.Status); Assert.Equal("cyclic-note-dispatch-attempt-not-found", missing.Reason); Assert.Equal(CyclicNoteAttemptLedger.Empty, missing.Ledger); Assert.False(File.Exists(missingPath));
            Assert.Equal("attempts.json", Path.GetFileName(Assert.Single(Directory.GetFiles(dir), f => !f.EndsWith(".lock", StringComparison.Ordinal)))); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Guarded_transition_keeps_pending_on_real_readonly_write_failure_and_corrupt_state_unavailable_then_restore_retry_succeeds()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "attempts.json"); Directory.CreateDirectory(dir);
        try
        {
            var store = new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = SeedPending(store, out var pending); var original = File.ReadAllText(path);
            File.SetAttributes(path, FileAttributes.ReadOnly);
            try
            {
                var failed = coordinator.MarkInFlightIfStillEligible(7, On, Before(), Period); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.PersistenceFailed, failed.Status); Assert.Equal("cyclic-note-attempt-persist-failed", failed.Reason); Assert.Null(failed.Ledger); Assert.Equal(original, File.ReadAllText(path));
                var readBack = store.Read(); Assert.Equal(CyclicNoteAttemptFileStatus.Valid, readBack.Status); Assert.Equal(pending, readBack.Ledger); Assert.Equal("attempts.json", Path.GetFileName(Assert.Single(Directory.GetFiles(dir), f => !f.EndsWith(".lock", StringComparison.Ordinal)))); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
            }
            finally { File.SetAttributes(path, FileAttributes.Normal); }
            var retried = coordinator.MarkInFlightIfStillEligible(7, On, Before(), Period); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, retried.Status); Assert.Equal("cyclic-note-attempt-inflight", retried.Reason); var confirmedStarted = Assert.IsType<CyclicNoteAttemptLedger>(retried.Ledger); Assert.Equal(CyclicNoteAttemptPhase.InFlight, Assert.Single(confirmedStarted.Entries).Phase); Assert.Equal("attempts.json", Path.GetFileName(Assert.Single(Directory.GetFiles(dir), f => !f.EndsWith(".lock", StringComparison.Ordinal))));
            var brokenPath = Path.Combine(dir, "broken.json"); const string corrupt = "{\"version\":1,\"entries\":[null]}"; File.WriteAllText(brokenPath, corrupt);
            var broken = new CyclicNoteAttemptCoordinator(new CyclicNoteAttemptFileStore(brokenPath, new FileSystemLedgerStorage())).MarkInFlightIfStillEligible(7, On, Before(), Period); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Unavailable, broken.Status); Assert.Equal("cyclic-note-attempt-schema-invalid", broken.Reason); Assert.Null(broken.Ledger); Assert.Equal(corrupt, File.ReadAllText(brokenPath)); Assert.True(PersistentLockReleasedProbe.IsReleased(brokenPath)); Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
        }
        finally { if (File.Exists(path)) File.SetAttributes(path, FileAttributes.Normal); if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }
}