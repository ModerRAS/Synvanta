using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Rules.CyclicStory;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class CyclicNoteAttemptCoordinatorTests
{
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "mygarden-cyclic-note-coordinator-" + Guid.NewGuid().ToString("N"));
    private static CyclicNoteAttemptKey K(long task = 11, string period = "day-1", long batch = 99) => new(batch, period, task);

    [Fact]
    public void Explicit_lifecycle_is_persisted_across_instances_blocks_parallel_or_sticky_targets_and_never_sends()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "nested", "account-A", "note-attempts.json");
        try
        {
            var store = new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage()); var coord = new CyclicNoteAttemptCoordinator(store);
            var initial = coord.Inspect(); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Observed, initial.Status); Assert.Equal("cyclic-note-attempt-state-observed", initial.Reason); Assert.Equal(CyclicNoteAttemptLedger.Empty, initial.Ledger); Assert.False(File.Exists(path));
            var reserved = coord.Reserve(1, K()); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, reserved.Status); Assert.Equal("cyclic-note-attempt-reserved-in-memory", reserved.Reason); var entry = Assert.Single(reserved.Ledger!.Entries); Assert.Equal(1, entry.AttemptId); Assert.Equal(K(), entry.Key); Assert.Equal(CyclicNoteAttemptPhase.Pending, entry.Phase);
            var restarted = new CyclicNoteAttemptCoordinator(new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage())); Assert.Equal(reserved.Ledger, restarted.Inspect().Ledger); Assert.Equal(CyclicNoteAttemptPhase.Pending, restarted.Inspect().Ledger!.Entries.Single().Phase);
            var same = restarted.Reserve(2, K()); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Rejected, same.Status); Assert.Equal("cyclic-note-attempt-target-already-recorded", same.Reason); Assert.Equal(reserved.Ledger, same.Ledger); Assert.Equal(reserved.Ledger, store.Read().Ledger);
            var parallel = restarted.Reserve(2, K(task: 22)); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Rejected, parallel.Status); Assert.Equal("cyclic-note-attempt-unresolved-blocks", parallel.Reason); Assert.Equal(reserved.Ledger, parallel.Ledger);
            var inFlight = restarted.MarkInFlight(1); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, inFlight.Status); Assert.Equal("cyclic-note-attempt-inflight", inFlight.Reason); Assert.Equal(CyclicNoteAttemptPhase.InFlight, inFlight.Ledger!.Entries.Single().Phase);
            var stale = restarted.MarkInFlight(1); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Rejected, stale.Status); Assert.Equal("cyclic-note-attempt-not-pending", stale.Reason); Assert.Equal(inFlight.Ledger, stale.Ledger);
            var confirmed = restarted.SettleInFlight(1, CyclicNoteAttemptOutcome.Confirmed); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, confirmed.Status); Assert.Equal("cyclic-note-attempt-confirmed", confirmed.Reason); Assert.Equal(CyclicNoteAttemptPhase.Confirmed, confirmed.Ledger!.Entries.Single().Phase); Assert.Equal("cyclic-note-attempt-target-already-recorded", restarted.Reserve(2, K()).Reason);
            var second = restarted.Reserve(4, K(task: 22, period: "day-2", batch: 100)); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, second.Status); Assert.Equal(new long[] { 1, 4 }, second.Ledger!.Entries.Select(e => e.AttemptId)); Assert.Equal(CyclicNoteAttemptPhase.Confirmed, second.Ledger.Entries[0].Phase); Assert.Equal(CyclicNoteAttemptPhase.Pending, second.Ledger.Entries[1].Phase);
            Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, restarted.MarkInFlight(4).Status); var unknown = restarted.SettleInFlight(4, CyclicNoteAttemptOutcome.Unknown); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, unknown.Status); Assert.Equal("cyclic-note-attempt-unknown", unknown.Reason); Assert.Equal(CyclicNoteAttemptPhase.Unknown, unknown.Ledger!.Entries.Last().Phase);
            Assert.Equal("cyclic-note-attempt-unresolved-blocks", restarted.Reserve(5, K(task: 33)).Reason); Assert.Equal(unknown.Ledger, store.Read().Ledger);
            var resolved = restarted.ResolveUnknown(4, CyclicNoteAttemptOutcome.BusinessRejected); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, resolved.Status); Assert.Equal("cyclic-note-attempt-unknown-resolved-business-rejected", resolved.Reason); Assert.Equal(CyclicNoteAttemptPhase.BusinessRejected, resolved.Ledger!.Entries.Last().Phase); Assert.Equal(resolved.Ledger, new CyclicNoteAttemptCoordinator(new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage())).Inspect().Ledger);
            Assert.Equal("cyclic-note-attempt-not-unknown", restarted.ResolveUnknown(4, CyclicNoteAttemptOutcome.Confirmed).Reason); Assert.Equal("cyclic-note-attempt-target-already-recorded", restarted.Reserve(6, K(task: 22, period: "day-2", batch: 100)).Reason); Assert.Equal(resolved.Ledger, store.Read().Ledger); Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp")); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Invalid_inputs_and_corrupt_store_state_never_write_and_note_reward_natural_progress_is_absent()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "attempts.json");
        try
        {
            Assert.Throws<ArgumentNullException>(() => new CyclicNoteAttemptCoordinator(null!));
            var store = new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage()); var coord = new CyclicNoteAttemptCoordinator(store);
            var badId = coord.Reserve(0, K()); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Rejected, badId.Status); Assert.Equal("cyclic-note-attempt-id-invalid", badId.Reason); Assert.Empty(badId.Ledger!.Entries); Assert.False(File.Exists(path));
            foreach (var key in new CyclicNoteAttemptKey?[] { null, K(batch: 0), K(batch: -1), K(task: 0), K(task: -1), K(period: ""), K(period: "\t") }) Assert.Equal("cyclic-note-attempt-key-invalid", coord.Reserve(1, key).Reason);
            Assert.Equal("cyclic-note-attempt-not-found", coord.MarkInFlight(1).Reason); Assert.Equal("cyclic-note-attempt-not-found", coord.SettleInFlight(1, CyclicNoteAttemptOutcome.Confirmed).Reason); Assert.Equal("cyclic-note-attempt-not-found", coord.ResolveUnknown(1, CyclicNoteAttemptOutcome.Confirmed).Reason); Assert.False(File.Exists(path));
            Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, coord.Reserve(1, K()).Status); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, coord.MarkInFlight(1).Status); Assert.Equal("cyclic-note-attempt-outcome-invalid", coord.SettleInFlight(1, (CyclicNoteAttemptOutcome)99).Reason); Assert.Equal(CyclicNoteAttemptPhase.InFlight, store.Read().Ledger!.Entries.Single().Phase);
            Directory.CreateDirectory(dir); const string corrupt = "{\"version\":1,\"entries\":[null]}"; File.WriteAllText(path, corrupt);
            foreach (var r in new[] { coord.Inspect(), coord.Reserve(2, K(task: 22)), coord.MarkInFlight(1), coord.SettleInFlight(1, CyclicNoteAttemptOutcome.Confirmed), coord.ResolveUnknown(1, CyclicNoteAttemptOutcome.Confirmed) }) { Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Unavailable, r.Status); Assert.Equal("cyclic-note-attempt-schema-invalid", r.Reason); Assert.Null(r.Ledger); }
            Assert.Equal(corrupt, File.ReadAllText(path)); Assert.Empty(Directory.GetFiles(dir, "*.tmp")); Assert.True(PersistentLockReleasedProbe.IsReleased(path)); File.WriteAllText(path, ""); Assert.Equal("cyclic-note-attempt-json-empty", coord.Inspect().Reason); Assert.Equal("", File.ReadAllText(path));
            Assert.DoesNotContain(typeof(CyclicNoteAttemptCoordinator).GetMethods().Where(m => m.DeclaringType == typeof(CyclicNoteAttemptCoordinator)), m => m.Name.Contains("Natural", StringComparison.OrdinalIgnoreCase) || m.Name.Contains("Enter", StringComparison.OrdinalIgnoreCase) || m.Name.Contains("Complete", StringComparison.OrdinalIgnoreCase));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Held_lease_blocks_and_read_only_state_reports_write_failure_without_claiming_a_pending_intent()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "nested", "attempts.json");
        try
        {
            var store = new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage()); var coord = new CyclicNoteAttemptCoordinator(store); var reserved = coord.Reserve(1, K()); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, reserved.Status);
            using (var lease = store.TryAcquireExclusiveLease(out var ignored))
            {
                Assert.Null(ignored); Assert.NotNull(lease);
                foreach (var r in new[] { coord.Inspect(), coord.MarkInFlight(1), coord.Reserve(2, K(task: 22)) }) { Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Unavailable, r.Status); Assert.Equal("cyclic-note-attempt-file-lock-busy", r.Reason); Assert.Null(r.Ledger); }
            }
            Assert.True(PersistentLockReleasedProbe.IsReleased(path)); Assert.Equal(reserved.Ledger, coord.Inspect().Ledger); File.SetAttributes(path, FileAttributes.ReadOnly);
            var failed = coord.MarkInFlight(1); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.PersistenceFailed, failed.Status); Assert.Equal("cyclic-note-attempt-persist-failed", failed.Reason); Assert.Null(failed.Ledger);
            Assert.Equal(CyclicNoteAttemptPhase.Pending, coord.Inspect().Ledger!.Entries.Single().Phase); Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp")); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
            File.SetAttributes(path, FileAttributes.Normal); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, coord.MarkInFlight(1).Status);
        }
        finally { if (File.Exists(path)) File.SetAttributes(path, FileAttributes.Normal); if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }
}