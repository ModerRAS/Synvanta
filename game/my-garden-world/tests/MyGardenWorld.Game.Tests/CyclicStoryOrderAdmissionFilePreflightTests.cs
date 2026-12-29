using System.Collections.Immutable;
using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Rules.CyclicStory;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class CyclicStoryOrderAdmissionFilePreflightTests
{
    private static readonly CyclicStoryOrderPolicy On = new(true, false);
    private static readonly CyclicStoryOrderPolicy Highest = new(true, true);
    private static readonly string Period = " day key ";
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "mygarden-cyclic-story-admission-" + Guid.NewGuid().ToString("N"));
    private static CyclicStoryOrderSnapshot O(long idx, CyclicStoryFact ready = CyclicStoryFact.Yes, CyclicStoryFact cooling = CyclicStoryFact.No, long? remaining = 0, long? exp = 10, bool attempted = false) => new(idx, ready, cooling, remaining, exp, attempted);
    private static CyclicStoryOrderReadModel Model(params CyclicStoryOrderSnapshot[] orders) => new(true, 4003, 2, 99, true, true, true, 1, 5, orders.ToImmutableArray());
    private static CyclicStoryOrderReadModel Green() => Model(O(0), O(1), O(2), O(3));
    private static CyclicStoryAttemptKey K(long order = 0, string? period = null, long batch = 99) => new(batch, period ?? Period, order);

    [Fact]
    public void Default_off_and_selection_failures_do_not_touch_files_while_fresh_green_reads_missing_as_empty_candidate_snapshot()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "nested", "attempts.json");
        try
        {
            Assert.Throws<ArgumentNullException>(() => new CyclicStoryOrderAdmissionFilePreflight(null!));
            var store = new CyclicStoryAttemptFileStore(path, new FileSystemLedgerStorage()); var preflight = new CyclicStoryOrderAdmissionFilePreflight(store);
            var disabled = preflight.Evaluate(new(false, true), Green(), null); Assert.Equal(CyclicStoryOrderAdmissionFileStatus.Rejected, disabled.Status); Assert.Equal("cyclic-story-submit-disabled", disabled.Reason); Assert.Null(disabled.ObservedLedger); Assert.Empty(disabled.Candidates); Assert.False(Directory.Exists(dir));
            Assert.Equal("cyclic-story-policy-missing", preflight.Evaluate(null, Green(), Period).Reason); Assert.Equal("cyclic-story-model-missing", preflight.Evaluate(On, null, Period).Reason); Assert.Equal("cyclic-story-phase-not-active", preflight.Evaluate(On, Green() with { Phase = 3 }, Period).Reason); Assert.Equal("cyclic-story-experience-quota-exhausted", preflight.Evaluate(On, Green() with { ExpOrderNum = 5, ExpOrderMax = 5 }, Period).Reason); Assert.Equal("cyclic-story-no-eligible-order", preflight.Evaluate(On, Model(O(0, ready: CyclicStoryFact.No)), Period).Reason);
            Assert.False(Directory.Exists(dir));
            var fresh = preflight.Evaluate(On, Green(), Period); Assert.Equal(CyclicStoryOrderAdmissionFileStatus.Candidate, fresh.Status); Assert.Equal("cyclic-story-admission-further-checks-candidates", fresh.Reason); Assert.Equal(CyclicStoryAttemptLedger.Empty, fresh.ObservedLedger); Assert.Equal(new long[] { 0, 1, 2 }, fresh.Candidates.Select(c => (long)c.OrderIdx)); Assert.True(PersistentLockReleasedProbe.IsReleased(path)); Assert.False(File.Exists(path));
            var invalidPeriod = preflight.Evaluate(On, Green(), "  "); Assert.Equal(CyclicStoryOrderAdmissionFileStatus.Rejected, invalidPeriod.Status); Assert.Equal("cyclic-story-admission-period-invalid", invalidPeriod.Reason); Assert.Equal(CyclicStoryAttemptLedger.Empty, invalidPeriod.ObservedLedger); Assert.Empty(invalidPeriod.Candidates); Assert.False(File.Exists(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Real_terminal_collision_rejects_whole_plan_unresolved_blocks_other_targets_and_explicit_resolution_reopens_candidates_without_writes()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "attempts.json");
        try
        {
            var store = new CyclicStoryAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = new CyclicStoryAttemptCoordinator(store); var preflight = new CyclicStoryOrderAdmissionFilePreflight(store);
            Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, coordinator.Reserve(1, K(order: 1)).Status); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, coordinator.MarkInFlight(1).Status); var confirmed = coordinator.SettleInFlight(1, CyclicStoryAttemptOutcome.Confirmed); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, confirmed.Status); var original = File.ReadAllText(path);
            var collision = preflight.Evaluate(On, Green(), Period); Assert.Equal(CyclicStoryOrderAdmissionFileStatus.Rejected, collision.Status); Assert.Equal("cyclic-story-admission-target-already-recorded", collision.Reason); Assert.Equal(confirmed.Ledger, collision.ObservedLedger); Assert.Empty(collision.Candidates); Assert.Equal(original, File.ReadAllText(path));
            var otherPeriod = preflight.Evaluate(On, Green(), "other-day"); Assert.Equal(CyclicStoryOrderAdmissionFileStatus.Candidate, otherPeriod.Status); Assert.Equal(new long[] { 0, 1, 2 }, otherPeriod.Candidates.Select(c => (long)c.OrderIdx)); Assert.Equal(confirmed.Ledger, otherPeriod.ObservedLedger); Assert.Equal(original, File.ReadAllText(path));
            var otherBatch = preflight.Evaluate(On, Green() with { BatchId = 100 }, Period); Assert.Equal(CyclicStoryOrderAdmissionFileStatus.Candidate, otherBatch.Status); Assert.Equal(confirmed.Ledger, otherBatch.ObservedLedger);
            var noCollisionModel = Model(O(3), O(4), O(5)); var allowed = preflight.Evaluate(On, noCollisionModel, Period); Assert.Equal(CyclicStoryOrderAdmissionFileStatus.Candidate, allowed.Status); Assert.Equal(new long[] { 3, 4, 5 }, allowed.Candidates.Select(c => (long)c.OrderIdx)); Assert.Equal(original, File.ReadAllText(path));
            Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, coordinator.Reserve(2, K(order: 8)).Status); var pendingOriginal = File.ReadAllText(path); var pending = preflight.Evaluate(On, Green(), Period); Assert.Equal(CyclicStoryOrderAdmissionFileStatus.Rejected, pending.Status); Assert.Equal("cyclic-story-attempt-unresolved-blocks", pending.Reason); Assert.Equal(2, pending.ObservedLedger!.Entries.Length); Assert.Equal(CyclicStoryAttemptPhase.Confirmed, pending.ObservedLedger.Entries[0].Phase); Assert.Equal(CyclicStoryAttemptPhase.Pending, pending.ObservedLedger.Entries[1].Phase); Assert.Empty(pending.Candidates); Assert.Equal(pendingOriginal, File.ReadAllText(path));
            Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, coordinator.MarkInFlight(2).Status); var unknown = coordinator.SettleInFlight(2, CyclicStoryAttemptOutcome.Unknown); var blockedUnknown = preflight.Evaluate(On, Green(), Period); Assert.Equal("cyclic-story-attempt-unresolved-blocks", blockedUnknown.Reason); Assert.Equal(unknown.Ledger, blockedUnknown.ObservedLedger);
            var resolved = coordinator.ResolveUnknown(2, CyclicStoryAttemptOutcome.Confirmed); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, resolved.Status); var reopened = preflight.Evaluate(On, noCollisionModel, Period); Assert.Equal(CyclicStoryOrderAdmissionFileStatus.Candidate, reopened.Status); Assert.Equal(new long[] { 3, 4, 5 }, reopened.Candidates.Select(c => (long)c.OrderIdx)); Assert.Equal(resolved.Ledger, reopened.ObservedLedger); Assert.Equal(2, reopened.ObservedLedger!.Entries.Length); Assert.Equal(CyclicStoryAttemptPhase.Confirmed, reopened.ObservedLedger.Entries[1].Phase); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Bad_busy_read_only_and_high_mode_state_are_reported_conservatively_or_read_only_never_reserved()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "attempts.json");
        try
        {
            var store = new CyclicStoryAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = new CyclicStoryAttemptCoordinator(store); var preflight = new CyclicStoryOrderAdmissionFilePreflight(store);
            Directory.CreateDirectory(dir); const string corrupt = "{\"version\":1,\"entries\":[null]}"; File.WriteAllText(path, corrupt);
            var broken = preflight.Evaluate(On, Green(), Period); Assert.Equal(CyclicStoryOrderAdmissionFileStatus.AttemptStateUnavailable, broken.Status); Assert.Equal("cyclic-story-attempt-schema-invalid", broken.Reason); Assert.Null(broken.ObservedLedger); Assert.Empty(broken.Candidates); Assert.Equal(corrupt, File.ReadAllText(path));
            var disabledBroken = preflight.Evaluate(new(), Green(), Period); Assert.Equal(CyclicStoryOrderAdmissionFileStatus.Rejected, disabledBroken.Status); Assert.Equal("cyclic-story-submit-disabled", disabledBroken.Reason); Assert.Null(disabledBroken.ObservedLedger); Assert.Equal(corrupt, File.ReadAllText(path));
            store.Write(CyclicStoryAttemptLedger.Empty); using (var lease = store.TryAcquireExclusiveLease(out var ignored)) { Assert.Null(ignored); Assert.NotNull(lease); var busy = preflight.Evaluate(On, Green(), Period); Assert.Equal(CyclicStoryOrderAdmissionFileStatus.AttemptStateUnavailable, busy.Status); Assert.Equal("cyclic-story-attempt-file-lock-busy", busy.Reason); Assert.Null(busy.ObservedLedger); Assert.Empty(busy.Candidates); }
            Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, coordinator.Reserve(1, K(order: 8)).Status); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, coordinator.MarkInFlight(1).Status); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, coordinator.SettleInFlight(1, CyclicStoryAttemptOutcome.Confirmed).Status);
            Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, coordinator.Reserve(2, K(order: 2)).Status); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, coordinator.MarkInFlight(2).Status); var confirmed = coordinator.SettleInFlight(2, CyclicStoryAttemptOutcome.Confirmed).Ledger!; Assert.Equal(2, confirmed.Entries.Length); store.Write(confirmed); var original = File.ReadAllText(path); File.SetAttributes(path, FileAttributes.ReadOnly);
            var bestModel = Model(O(3, exp: 50), O(2, exp: 100), O(7, exp: 100), O(4, exp: 999, remaining: 1)); var best = preflight.Evaluate(Highest, bestModel, "other-day"); Assert.Equal(CyclicStoryOrderAdmissionFileStatus.Candidate, best.Status); Assert.Equal(2, Assert.Single(best.Candidates).OrderIdx); Assert.Equal(confirmed, best.ObservedLedger); Assert.Equal(original, File.ReadAllText(path));
            var collision = preflight.Evaluate(Highest, bestModel, Period); Assert.Equal(CyclicStoryOrderAdmissionFileStatus.Rejected, collision.Status); Assert.Equal("cyclic-story-admission-target-already-recorded", collision.Reason); Assert.Equal(confirmed, collision.ObservedLedger); Assert.Empty(collision.Candidates); Assert.Equal(original, File.ReadAllText(path)); File.SetAttributes(path, FileAttributes.Normal); Assert.Equal(confirmed, store.Read().Ledger); Assert.Empty(Directory.GetFiles(dir, "*.tmp")); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (File.Exists(path)) File.SetAttributes(path, FileAttributes.Normal); if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

}