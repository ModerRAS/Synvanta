using System.Collections.Immutable;
using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Rules.CyclicStory;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class CyclicNoteAbandonmentCoordinatorTests
{
    private static readonly CyclicNoteRewardPolicy On = new(true);
    private static readonly string Period = " note day ";
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "mygarden-cyclic-note-abandon-" + Guid.NewGuid().ToString("N"));
    private static CyclicNoteTaskSlot S(long id, CyclicNoteFact claimed = CyclicNoteFact.No, CyclicNoteFact done = CyclicNoteFact.Yes, CyclicNoteFact ready = CyclicNoteFact.Yes) => new(id, done, ready, claimed);
    private static CyclicNoteRewardReadModel Model(params CyclicNoteTaskSlot[] slots) => new(true, 4002, 2, 99, true, true, true, true, true, slots.ToImmutableArray());
    private static CyclicNoteRewardReadModel Before() => Model(S(11), S(22, done: CyclicNoteFact.No), S(33));
    private static CyclicNoteRewardReadModel After() => Model(S(11, claimed: CyclicNoteFact.Yes), S(22, done: CyclicNoteFact.No), S(33));
    private static CyclicNoteAttemptKey K(long task = 11) => new(99, Period, task);
    private static CyclicNoteAttemptCoordinator SeedPending(CyclicNoteAttemptFileStore store, out CyclicNoteAttemptLedger pending)
    {
        var coordinator = new CyclicNoteAttemptCoordinator(store); var admitted = coordinator.AdmitAndReserveFirst(7, On, Before(), Period); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, admitted.Status); pending = Assert.IsType<CyclicNoteAttemptLedger>(admitted.Ledger); Assert.Equal(CyclicNoteAttemptPhase.Pending, Assert.Single(pending.Entries).Phase); return coordinator;
    }

    [Fact]
    public void Explicit_confirmed_abandonment_persists_phase_six_stops_reactivation_and_filters_target_so_real_coordinator_can_reserve_next_candidate()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "attempts.json"); Directory.CreateDirectory(dir);
        try
        {
            var store = new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = SeedPending(store, out var pending); var rawPending = File.ReadAllText(path);
            var unconfirmed = coordinator.AbandonPending(7, false); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Rejected, unconfirmed.Status); Assert.Equal("cyclic-note-attempt-abandon-dispatch-unconfirmed", unconfirmed.Reason); Assert.Equal(pending, unconfirmed.Ledger); Assert.Equal(rawPending, File.ReadAllText(path));
            var abandonedResult = coordinator.AbandonPending(7, true); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, abandonedResult.Status); Assert.Equal("cyclic-note-attempt-abandoned", abandonedResult.Reason); var abandoned = Assert.IsType<CyclicNoteAttemptLedger>(abandonedResult.Ledger); var entry = Assert.Single(abandoned.Entries); Assert.Equal(7, entry.AttemptId); Assert.Equal(K(), entry.Key); Assert.Equal(CyclicNoteAttemptPhase.Abandoned, entry.Phase);
            var abandonedBytes = File.ReadAllText(path); var restartedStore = new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage()); var restarted = new CyclicNoteAttemptCoordinator(restartedStore); var inspected = restarted.Inspect(); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Observed, inspected.Status); Assert.Equal(abandoned, inspected.Ledger);
            var again = restarted.AbandonPending(7, true); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Rejected, again.Status); Assert.Equal("cyclic-note-attempt-not-pending", again.Reason); Assert.Equal(abandoned, again.Ledger); Assert.Equal(abandonedBytes, File.ReadAllText(path));
            var gate = restarted.MarkInFlightIfStillEligible(7, On, Before(), Period); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Rejected, gate.Status); Assert.Equal("cyclic-note-dispatch-attempt-not-pending", gate.Reason); Assert.Equal(abandoned, gate.Ledger); var confirm = restarted.ConfirmInFlightFromEvidence(7, Before(), After(), true, true); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Rejected, confirm.Status); Assert.Equal("cyclic-note-confirmation-attempt-not-inflight", confirm.Reason); Assert.Equal(abandoned, confirm.Ledger); Assert.Equal(abandonedBytes, File.ReadAllText(path));
            var preview = new CyclicNoteRewardAdmissionFilePreflight(restartedStore).Evaluate(On, Before(), Period); Assert.Equal(CyclicNoteRewardAdmissionFileStatus.Candidate, preview.Status); Assert.Equal("cyclic-note-admission-further-checks-candidates", preview.Reason); Assert.Equal(abandoned, preview.ObservedLedger); var remaining = Assert.Single(preview.Candidates); Assert.Equal(33, remaining.TaskId);
            var next = restarted.AdmitAndReserveFirst(8, On, Before(), Period); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, next.Status); Assert.Equal("cyclic-note-attempt-reserved-in-memory", next.Reason); var both = Assert.IsType<CyclicNoteAttemptLedger>(next.Ledger); Assert.Equal(new long[] { 7, 8 }, both.Entries.Select(e => e.AttemptId)); Assert.Equal(new[] { K(11), K(33) }, both.Entries.Select(e => e.Key)); Assert.Equal(new[] { CyclicNoteAttemptPhase.Abandoned, CyclicNoteAttemptPhase.Pending }, both.Entries.Select(e => e.Phase));
            Assert.Equal("attempts.json", Path.GetFileName(Assert.Single(Directory.GetFiles(dir), f => !f.EndsWith(".lock", StringComparison.Ordinal)))); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Only_real_pending_with_positive_confirm_can_be_abandoned_invalid_ids_inflight_unknown_and_resolved_fail_without_overwriting_actual_state()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "attempts.json"); Directory.CreateDirectory(dir);
        try
        {
            var store = new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = SeedPending(store, out var pending); var raw = File.ReadAllText(path);
            Assert.Equal("cyclic-note-attempt-id-invalid", coordinator.AbandonPending(0, true).Reason); Assert.Equal("cyclic-note-attempt-not-found", coordinator.AbandonPending(99, true).Reason); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Rejected, coordinator.AbandonPending(99, true).Status); Assert.Equal(pending, coordinator.Inspect().Ledger); Assert.Equal(raw, File.ReadAllText(path));
            var started = coordinator.MarkInFlightIfStillEligible(7, On, Before(), Period); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, started.Status); var inFlight = Assert.IsType<CyclicNoteAttemptLedger>(started.Ledger); var inFlightRaw = File.ReadAllText(path);
            var lockIn = coordinator.AbandonPending(7, true); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Rejected, lockIn.Status); Assert.Equal("cyclic-note-attempt-not-pending", lockIn.Reason); Assert.Equal(inFlight, lockIn.Ledger); Assert.Equal(inFlightRaw, File.ReadAllText(path));
            var unknownResult = coordinator.SettleInFlight(7, CyclicNoteAttemptOutcome.Unknown); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, unknownResult.Status); var unknown = Assert.IsType<CyclicNoteAttemptLedger>(unknownResult.Ledger); var unknownRaw = File.ReadAllText(path);
            var unknownAttempt = coordinator.AbandonPending(7, true); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Rejected, unknownAttempt.Status); Assert.Equal("cyclic-note-attempt-not-pending", unknownAttempt.Reason); Assert.Equal(unknown, unknownAttempt.Ledger); Assert.Equal(unknownRaw, File.ReadAllText(path));
            var resolved = coordinator.ResolveUnknown(7, CyclicNoteAttemptOutcome.BusinessRejected); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, resolved.Status); var terminal = Assert.IsType<CyclicNoteAttemptLedger>(resolved.Ledger); var terminalRaw = File.ReadAllText(path); var refused = coordinator.AbandonPending(7, true); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Rejected, refused.Status); Assert.Equal("cyclic-note-attempt-not-pending", refused.Reason); Assert.Equal(terminal, refused.Ledger); Assert.Equal(terminalRaw, File.ReadAllText(path));
            Assert.Equal(CyclicNoteAttemptPhase.BusinessRejected, Assert.Single(terminal.Entries).Phase); Assert.Equal("attempts.json", Path.GetFileName(Assert.Single(Directory.GetFiles(dir), f => !f.EndsWith(".lock", StringComparison.Ordinal)))); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Abandonment_requires_cooperative_lease_handles_real_readonly_failure_without_false_terminal_and_corrupt_or_missing_state_conservatively()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "attempts.json"); Directory.CreateDirectory(dir);
        try
        {
            var store = new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = SeedPending(store, out var pending); var original = File.ReadAllText(path);
            var lease = store.TryAcquireExclusiveLease(out var leaseError); Assert.NotNull(lease); Assert.Null(leaseError); var busy = coordinator.AbandonPending(7, true); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Unavailable, busy.Status); Assert.Equal("cyclic-note-attempt-file-lock-busy", busy.Reason); Assert.Null(busy.Ledger); Assert.Equal(original, File.ReadAllText(path)); lease!.Dispose(); Assert.Equal(pending, coordinator.Inspect().Ledger);
            File.SetAttributes(path, FileAttributes.ReadOnly);
            try
            {
                var failed = coordinator.AbandonPending(7, true); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.PersistenceFailed, failed.Status); Assert.Equal("cyclic-note-attempt-persist-failed", failed.Reason); Assert.Null(failed.Ledger); Assert.Equal(original, File.ReadAllText(path));
                var readBack = store.Read(); Assert.Equal(CyclicNoteAttemptFileStatus.Valid, readBack.Status); Assert.Equal(pending, readBack.Ledger); Assert.Equal(CyclicNoteAttemptPhase.Pending, Assert.Single(readBack.Ledger!.Entries).Phase); Assert.Equal("attempts.json", Path.GetFileName(Assert.Single(Directory.GetFiles(dir), f => !f.EndsWith(".lock", StringComparison.Ordinal)))); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
            }
            finally { File.SetAttributes(path, FileAttributes.Normal); }
            var retried = coordinator.AbandonPending(7, true); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, retried.Status); Assert.Equal("cyclic-note-attempt-abandoned", retried.Reason); Assert.Equal(CyclicNoteAttemptPhase.Abandoned, Assert.Single(retried.Ledger!.Entries).Phase); Assert.Equal("attempts.json", Path.GetFileName(Assert.Single(Directory.GetFiles(dir), f => !f.EndsWith(".lock", StringComparison.Ordinal))));
            var missingPath = Path.Combine(dir, "missing.json"); var missing = new CyclicNoteAttemptCoordinator(new CyclicNoteAttemptFileStore(missingPath, new FileSystemLedgerStorage())).AbandonPending(7, true); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Rejected, missing.Status); Assert.Equal("cyclic-note-attempt-not-found", missing.Reason); Assert.Equal(CyclicNoteAttemptLedger.Empty, missing.Ledger); Assert.False(File.Exists(missingPath));
            var brokenPath = Path.Combine(dir, "broken.json"); const string corrupt = "{\"version\":1,\"entries\":[null]}"; File.WriteAllText(brokenPath, corrupt); var broken = new CyclicNoteAttemptCoordinator(new CyclicNoteAttemptFileStore(brokenPath, new FileSystemLedgerStorage())).AbandonPending(7, true); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Unavailable, broken.Status); Assert.Equal("cyclic-note-attempt-schema-invalid", broken.Reason); Assert.Null(broken.Ledger); Assert.Equal(corrupt, File.ReadAllText(brokenPath)); Assert.True(PersistentLockReleasedProbe.IsReleased(brokenPath)); Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
        }
        finally { if (File.Exists(path)) File.SetAttributes(path, FileAttributes.Normal); if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }
}