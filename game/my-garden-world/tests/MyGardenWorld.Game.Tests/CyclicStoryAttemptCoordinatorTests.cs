using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Rules.CyclicStory;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class CyclicStoryAttemptCoordinatorTests
{
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "mygarden-cyclic-story-coordinator-" + Guid.NewGuid().ToString("N"));
    private static CyclicStoryAttemptKey K(long order = 0, string period = "day-1", long batch = 99) => new(batch, period, order);

    [Fact]
    public void Explicit_lifecycle_persists_across_instances_blocks_parallel_or_repeated_targets_and_never_self_dispatches()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "nested", "account-A", "story-attempts.json");
        try
        {
            var store = new CyclicStoryAttemptFileStore(path, new FileSystemLedgerStorage()); var coord = new CyclicStoryAttemptCoordinator(store);
            var initial = coord.Inspect(); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Observed, initial.Status); Assert.Equal("cyclic-story-attempt-state-observed", initial.Reason); Assert.Equal(CyclicStoryAttemptLedger.Empty, initial.Ledger); Assert.False(File.Exists(path));
            var reserved = coord.Reserve(1, K()); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, reserved.Status); Assert.Equal("cyclic-story-attempt-reserved-in-memory", reserved.Reason); var pendingEntry = Assert.Single(reserved.Ledger!.Entries); Assert.Equal(1, pendingEntry.AttemptId); Assert.Equal(K(), pendingEntry.Key); Assert.Equal(CyclicStoryAttemptPhase.Pending, pendingEntry.Phase);
            var restarted = new CyclicStoryAttemptCoordinator(new CyclicStoryAttemptFileStore(path, new FileSystemLedgerStorage())); Assert.Equal(reserved.Ledger, restarted.Inspect().Ledger); Assert.Equal(CyclicStoryAttemptPhase.Pending, restarted.Inspect().Ledger!.Entries.Single().Phase);
            var sameTarget = restarted.Reserve(2, K()); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Rejected, sameTarget.Status); Assert.Equal("cyclic-story-attempt-target-already-recorded", sameTarget.Reason); Assert.Equal(reserved.Ledger, sameTarget.Ledger); Assert.Equal(reserved.Ledger, store.Read().Ledger);
            var parallel = restarted.Reserve(2, K(order: 8)); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Rejected, parallel.Status); Assert.Equal("cyclic-story-attempt-unresolved-blocks", parallel.Reason); Assert.Equal(reserved.Ledger, parallel.Ledger);
            var inFlight = restarted.MarkInFlight(1); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, inFlight.Status); Assert.Equal("cyclic-story-attempt-inflight", inFlight.Reason); Assert.Equal(CyclicStoryAttemptPhase.InFlight, inFlight.Ledger!.Entries.Single().Phase);
            var stale = restarted.MarkInFlight(1); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Rejected, stale.Status); Assert.Equal("cyclic-story-attempt-not-pending", stale.Reason); Assert.Equal(inFlight.Ledger, stale.Ledger);
            var confirmed = restarted.SettleInFlight(1, CyclicStoryAttemptOutcome.Confirmed); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, confirmed.Status); Assert.Equal("cyclic-story-attempt-confirmed", confirmed.Reason); Assert.Equal(CyclicStoryAttemptPhase.Confirmed, confirmed.Ledger!.Entries.Single().Phase); Assert.Equal("cyclic-story-attempt-target-already-recorded", restarted.Reserve(2, K()).Reason);
            var second = restarted.Reserve(4, K(order: 1, period: "day-2", batch: 100)); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, second.Status); Assert.Equal(new long[] { 1, 4 }, second.Ledger!.Entries.Select(e => e.AttemptId)); Assert.Equal(CyclicStoryAttemptPhase.Confirmed, second.Ledger.Entries[0].Phase); Assert.Equal(CyclicStoryAttemptPhase.Pending, second.Ledger.Entries[1].Phase);
            Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, restarted.MarkInFlight(4).Status); var unknown = restarted.SettleInFlight(4, CyclicStoryAttemptOutcome.Unknown); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, unknown.Status); Assert.Equal("cyclic-story-attempt-unknown", unknown.Reason); Assert.Equal(CyclicStoryAttemptPhase.Unknown, unknown.Ledger!.Entries.Last().Phase);
            Assert.Equal("cyclic-story-attempt-unresolved-blocks", restarted.Reserve(5, K(order: 9)).Reason); Assert.Equal(unknown.Ledger, store.Read().Ledger);
            var resolved = restarted.ResolveUnknown(4, CyclicStoryAttemptOutcome.BusinessRejected); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, resolved.Status); Assert.Equal("cyclic-story-attempt-unknown-resolved-business-rejected", resolved.Reason); Assert.Equal(CyclicStoryAttemptPhase.BusinessRejected, resolved.Ledger!.Entries.Last().Phase); Assert.Equal(resolved.Ledger, new CyclicStoryAttemptCoordinator(new CyclicStoryAttemptFileStore(path, new FileSystemLedgerStorage())).Inspect().Ledger);
            Assert.Equal("cyclic-story-attempt-not-unknown", restarted.ResolveUnknown(4, CyclicStoryAttemptOutcome.Confirmed).Reason); Assert.Equal("cyclic-story-attempt-target-already-recorded", restarted.Reserve(6, K(order: 1, period: "day-2", batch: 100)).Reason); Assert.Equal(resolved.Ledger, store.Read().Ledger); Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp")); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Invalid_inputs_and_corrupt_missing_store_state_never_write_and_unknown_period_remains_caller_label()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "attempts.json");
        try
        {
            Assert.Throws<ArgumentNullException>(() => new CyclicStoryAttemptCoordinator(null!));
            var store = new CyclicStoryAttemptFileStore(path, new FileSystemLedgerStorage()); var coord = new CyclicStoryAttemptCoordinator(store);
            var badId = coord.Reserve(0, K()); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Rejected, badId.Status); Assert.Equal("cyclic-story-attempt-id-invalid", badId.Reason); Assert.Empty(badId.Ledger!.Entries); Assert.False(File.Exists(path));
            foreach (var key in new CyclicStoryAttemptKey?[] { null, K(batch: 0), K(order: -1), K(period: ""), K(period: "\t") }) Assert.Equal("cyclic-story-attempt-key-invalid", coord.Reserve(1, key).Reason);
            Assert.Equal("cyclic-story-attempt-not-found", coord.MarkInFlight(1).Reason); Assert.Equal("cyclic-story-attempt-not-found", coord.SettleInFlight(1, CyclicStoryAttemptOutcome.Confirmed).Reason); Assert.Equal("cyclic-story-attempt-not-found", coord.ResolveUnknown(1, CyclicStoryAttemptOutcome.Confirmed).Reason); Assert.False(File.Exists(path));
            Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, coord.Reserve(1, K()).Status); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, coord.MarkInFlight(1).Status); Assert.Equal("cyclic-story-attempt-outcome-invalid", coord.SettleInFlight(1, (CyclicStoryAttemptOutcome)99).Reason); Assert.Equal(CyclicStoryAttemptPhase.InFlight, store.Read().Ledger!.Entries.Single().Phase);
            Directory.CreateDirectory(dir); const string corrupt = "{\"version\":1,\"entries\":[null]}"; File.WriteAllText(path, corrupt);
            foreach (var r in new[] { coord.Inspect(), coord.Reserve(2, K(order: 2)), coord.MarkInFlight(1), coord.SettleInFlight(1, CyclicStoryAttemptOutcome.Confirmed), coord.ResolveUnknown(1, CyclicStoryAttemptOutcome.Confirmed) }) { Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Unavailable, r.Status); Assert.Equal("cyclic-story-attempt-schema-invalid", r.Reason); Assert.Null(r.Ledger); }
            Assert.Equal(corrupt, File.ReadAllText(path)); Assert.Empty(Directory.GetFiles(dir, "*.tmp")); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
            File.WriteAllText(path, ""); Assert.Equal("cyclic-story-attempt-json-empty", coord.Inspect().Reason); Assert.Equal("", File.ReadAllText(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Held_lease_blocks_and_read_only_persisted_state_reports_write_failure_without_changing_phase()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "nested", "attempts.json");
        try
        {
            var store = new CyclicStoryAttemptFileStore(path, new FileSystemLedgerStorage()); var coord = new CyclicStoryAttemptCoordinator(store); var reserved = coord.Reserve(1, K()); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, reserved.Status);
            using (var lease = store.TryAcquireExclusiveLease(out var ignored))
            {
                Assert.Null(ignored); Assert.NotNull(lease);
                foreach (var r in new[] { coord.Inspect(), coord.MarkInFlight(1), coord.Reserve(2, K(order: 2)) }) { Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Unavailable, r.Status); Assert.Equal("cyclic-story-attempt-file-lock-busy", r.Reason); Assert.Null(r.Ledger); }
            }
            Assert.True(PersistentLockReleasedProbe.IsReleased(path)); Assert.Equal(reserved.Ledger, coord.Inspect().Ledger); File.SetAttributes(path, FileAttributes.ReadOnly);
            var failed = coord.MarkInFlight(1); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.PersistenceFailed, failed.Status); Assert.Equal("cyclic-story-attempt-persist-failed", failed.Reason); Assert.Null(failed.Ledger);
            Assert.Equal(CyclicStoryAttemptPhase.Pending, coord.Inspect().Ledger!.Entries.Single().Phase); Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp")); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
            File.SetAttributes(path, FileAttributes.Normal); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, coord.MarkInFlight(1).Status);
        }
        finally { if (File.Exists(path)) File.SetAttributes(path, FileAttributes.Normal); if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

}