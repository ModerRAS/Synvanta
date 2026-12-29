using System.Collections.Immutable;
using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Rules.CyclicStory;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class CyclicNoteGuardedReservationTests
{
    private static readonly CyclicNoteRewardPolicy On = new(true);
    private static readonly string Period = " note day ";
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "mygarden-cyclic-note-guarded-reservation-" + Guid.NewGuid().ToString("N"));
    private static CyclicNoteTaskSlot S(long id, CyclicNoteFact done = CyclicNoteFact.Yes, CyclicNoteFact ready = CyclicNoteFact.Yes, CyclicNoteFact claimed = CyclicNoteFact.No) => new(id, done, ready, claimed);
    private static CyclicNoteRewardReadModel Model(params CyclicNoteTaskSlot[] slots) => new(true, 4002, 2, 99, true, true, true, true, true, slots.ToImmutableArray());
    private static CyclicNoteRewardReadModel Green() => Model(S(11), S(22), S(33));
    private static CyclicNoteRewardReadModel Only33() => Model(S(11, claimed: CyclicNoteFact.Yes), S(22, done: CyclicNoteFact.No), S(33));
    private static CyclicNoteAttemptKey K(long task) => new(99, Period, task);

    [Fact]
    public void Guarded_reservation_persists_only_first_candidate_and_stale_target_plan_rejects_until_model_reflects_terminal_task()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "attempts.json"); Directory.CreateDirectory(dir);
        try
        {
            var store = new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = new CyclicNoteAttemptCoordinator(store);
            var reserved = coordinator.AdmitAndReserveFirst(7, On, Green(), Period);
            Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, reserved.Status); Assert.Equal("cyclic-note-attempt-reserved-in-memory", reserved.Reason);
            var pending = Assert.IsType<CyclicNoteAttemptLedger>(reserved.Ledger); var entry = Assert.Single(pending.Entries);
            Assert.Equal(7, entry.AttemptId); Assert.Equal(K(task: 11), entry.Key); Assert.Equal(CyclicNoteAttemptPhase.Pending, entry.Phase);
            var pendingBytes = File.ReadAllText(path);
            var observed = new CyclicNoteRewardAdmissionFilePreflight(store).Evaluate(On, Green(), Period);
            Assert.Equal(CyclicNoteRewardAdmissionFileStatus.Rejected, observed.Status); Assert.Equal("cyclic-note-attempt-unresolved-blocks", observed.Reason); Assert.Equal(pending, observed.ObservedLedger); Assert.Empty(observed.Candidates); Assert.Equal(pendingBytes, File.ReadAllText(path));
            var restartedStore = new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage()); var restarted = new CyclicNoteAttemptCoordinator(restartedStore);
            var inspected = restarted.Inspect(); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Observed, inspected.Status); Assert.Equal(pending, inspected.Ledger);
            var parallel = restarted.AdmitAndReserveFirst(8, On, Green(), Period);
            Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Rejected, parallel.Status); Assert.Equal("cyclic-note-attempt-unresolved-blocks", parallel.Reason); Assert.Equal(pending, parallel.Ledger); Assert.Equal(pendingBytes, File.ReadAllText(path));
            var started = restarted.MarkInFlight(7); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, started.Status); Assert.Equal("cyclic-note-attempt-inflight", started.Reason);
            var settled = restarted.SettleInFlight(7, CyclicNoteAttemptOutcome.Confirmed); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, settled.Status); var confirmed = Assert.IsType<CyclicNoteAttemptLedger>(settled.Ledger); Assert.Equal(CyclicNoteAttemptPhase.Confirmed, Assert.Single(confirmed.Entries).Phase);
            var terminalBytes = File.ReadAllText(path);
            var stale = restarted.AdmitAndReserveFirst(8, On, Green(), Period);
            Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Rejected, stale.Status); Assert.Equal("cyclic-note-admission-target-already-recorded", stale.Reason); Assert.Equal(confirmed, stale.Ledger); Assert.Equal(terminalBytes, File.ReadAllText(path));
            var next = restarted.AdmitAndReserveFirst(8, On, Only33(), Period);
            Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, next.Status); Assert.Equal("cyclic-note-attempt-reserved-in-memory", next.Reason);
            var two = Assert.IsType<CyclicNoteAttemptLedger>(next.Ledger); Assert.Equal(new long[] { 7, 8 }, two.Entries.Select(e => e.AttemptId)); Assert.Equal(new[] { K(task: 11), K(task: 33) }, two.Entries.Select(e => e.Key)); Assert.Equal(new[] { CyclicNoteAttemptPhase.Confirmed, CyclicNoteAttemptPhase.Pending }, two.Entries.Select(e => e.Phase));
            var blocked = restarted.AdmitAndReserveFirst(9, On, Only33(), Period);
            Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Rejected, blocked.Status); Assert.Equal("cyclic-note-attempt-unresolved-blocks", blocked.Reason); Assert.Equal(two, blocked.Ledger);
            Assert.Equal("attempts.json", Path.GetFileName(Assert.Single(Directory.GetFiles(dir), f => !f.EndsWith(".lock", StringComparison.Ordinal)))); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Guarded_reservation_reads_actual_state_first_then_rejects_default_off_or_invalid_arguments_without_writing()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "attempts.json"); Directory.CreateDirectory(dir);
        try
        {
            var coordinator = new CyclicNoteAttemptCoordinator(new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage()));
            var none = Model(S(11, done: CyclicNoteFact.No), S(22, ready: CyclicNoteFact.No), S(33, claimed: CyclicNoteFact.Yes));
            var off = coordinator.AdmitAndReserveFirst(1, new(false), Green(), Period); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Rejected, off.Status); Assert.Equal("cyclic-note-reward-disabled", off.Reason); Assert.Equal(CyclicNoteAttemptLedger.Empty, off.Ledger);
            Assert.Equal("cyclic-note-reward-policy-missing", coordinator.AdmitAndReserveFirst(1, null, Green(), Period).Reason); Assert.Equal("cyclic-note-reward-model-missing", coordinator.AdmitAndReserveFirst(1, On, null, Period).Reason);
            Assert.Equal("cyclic-note-phase-not-active", coordinator.AdmitAndReserveFirst(1, On, Green() with { Phase = 1 }, Period).Reason); Assert.Equal("cyclic-note-recv-map-unreadable", coordinator.AdmitAndReserveFirst(1, On, Green() with { RecvMapReadable = false }, Period).Reason); Assert.Equal("cyclic-note-no-claimable-task", coordinator.AdmitAndReserveFirst(1, On, none, Period).Reason);
            var blank = coordinator.AdmitAndReserveFirst(1, On, Green(), "\t"); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Rejected, blank.Status); Assert.Equal("cyclic-note-admission-period-invalid", blank.Reason); Assert.Equal(CyclicNoteAttemptLedger.Empty, blank.Ledger);
            var badId = coordinator.AdmitAndReserveFirst(0, On, Green(), Period); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Rejected, badId.Status); Assert.Equal("cyclic-note-attempt-id-invalid", badId.Reason); Assert.Equal(CyclicNoteAttemptLedger.Empty, badId.Ledger);
            Assert.All(Directory.GetFiles(dir), f => f.EndsWith(".lock", StringComparison.Ordinal));
            const string corrupt = "{\"version\":1,\"entries\":[null]}"; File.WriteAllText(path, corrupt);
            var disabledWithBrokenState = coordinator.AdmitAndReserveFirst(1, new(false), Green(), Period); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Unavailable, disabledWithBrokenState.Status); Assert.Equal("cyclic-note-attempt-schema-invalid", disabledWithBrokenState.Reason); Assert.Null(disabledWithBrokenState.Ledger);
            Assert.Equal("cyclic-note-attempt-schema-invalid", coordinator.AdmitAndReserveFirst(1, On, Green(), Period).Reason); Assert.Equal(corrupt, File.ReadAllText(path)); Assert.Equal("attempts.json", Path.GetFileName(Assert.Single(Directory.GetFiles(dir), f => !f.EndsWith(".lock", StringComparison.Ordinal)))); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void One_cooperative_lease_spans_read_to_readback_busy_reports_unavailable_and_real_readonly_failure_leaves_no_recorded_intent()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "attempts.json"); Directory.CreateDirectory(dir);
        try
        {
            var store = new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = new CyclicNoteAttemptCoordinator(store);
            var lease = store.TryAcquireExclusiveLease(out var leaseError); Assert.NotNull(lease); Assert.Null(leaseError);
            var busy = coordinator.AdmitAndReserveFirst(1, On, Green(), Period);
            Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Unavailable, busy.Status); Assert.Equal("cyclic-note-attempt-file-lock-busy", busy.Reason); Assert.Null(busy.Ledger); lease!.Dispose(); Assert.All(Directory.GetFiles(dir), f => f.EndsWith(".lock", StringComparison.Ordinal));
            Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, coordinator.Reserve(3, K(task: 88)).Status); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, coordinator.MarkInFlight(3).Status); var seeded = coordinator.SettleInFlight(3, CyclicNoteAttemptOutcome.Confirmed); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, seeded.Status); var confirmed = Assert.IsType<CyclicNoteAttemptLedger>(seeded.Ledger);
            var original = File.ReadAllText(path); File.SetAttributes(path, FileAttributes.ReadOnly);
            var failed = coordinator.AdmitAndReserveFirst(4, On, Only33(), Period); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.PersistenceFailed, failed.Status); Assert.Equal("cyclic-note-attempt-persist-failed", failed.Reason); Assert.Null(failed.Ledger); Assert.Equal(original, File.ReadAllText(path));
            var readBack = store.Read(); Assert.Equal(CyclicNoteAttemptFileStatus.Valid, readBack.Status); Assert.Equal(confirmed, readBack.Ledger); Assert.Equal("attempts.json", Path.GetFileName(Assert.Single(Directory.GetFiles(dir), f => !f.EndsWith(".lock", StringComparison.Ordinal)))); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
            File.SetAttributes(path, FileAttributes.Normal);
            var retried = coordinator.AdmitAndReserveFirst(4, On, Only33(), Period); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, retried.Status); Assert.Equal("cyclic-note-attempt-reserved-in-memory", retried.Reason); var both = Assert.IsType<CyclicNoteAttemptLedger>(retried.Ledger);
            Assert.Equal(new long[] { 3, 4 }, both.Entries.Select(e => e.AttemptId)); Assert.Equal(new[] { K(task: 88), K(task: 33) }, both.Entries.Select(e => e.Key)); Assert.Equal(new[] { CyclicNoteAttemptPhase.Confirmed, CyclicNoteAttemptPhase.Pending }, both.Entries.Select(e => e.Phase));
            var bytesAfterRetry = File.ReadAllText(path); var blocked = coordinator.AdmitAndReserveFirst(5, On, Only33(), Period); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Rejected, blocked.Status); Assert.Equal("cyclic-note-attempt-unresolved-blocks", blocked.Reason); Assert.Equal(both, blocked.Ledger); Assert.Equal(bytesAfterRetry, File.ReadAllText(path));
            Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, coordinator.MarkInFlight(4).Status); var unknown = coordinator.SettleInFlight(4, CyclicNoteAttemptOutcome.Unknown); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, unknown.Status); var resolved = coordinator.ResolveUnknown(4, CyclicNoteAttemptOutcome.BusinessRejected); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, resolved.Status); Assert.Equal(2, resolved.Ledger!.Entries.Length); Assert.All(resolved.Ledger.Entries, e => Assert.NotEqual(CyclicNoteAttemptPhase.Pending, e.Phase)); Assert.Equal("attempts.json", Path.GetFileName(Assert.Single(Directory.GetFiles(dir), f => !f.EndsWith(".lock", StringComparison.Ordinal))));
        }
        finally { if (File.Exists(path)) File.SetAttributes(path, FileAttributes.Normal); if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }
}