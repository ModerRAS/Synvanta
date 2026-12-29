using System.Collections.Immutable;
using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Rules.CyclicStory;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class CyclicNoteRewardAdmissionFilePreflightTests
{
    private static readonly CyclicNoteRewardPolicy On = new(true);
    private static readonly string Period = " note day ";
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "mygarden-cyclic-note-reward-admission-" + Guid.NewGuid().ToString("N"));
    private static CyclicNoteTaskSlot S(long id, CyclicNoteFact done = CyclicNoteFact.Yes, CyclicNoteFact ready = CyclicNoteFact.Yes, CyclicNoteFact claimed = CyclicNoteFact.No) => new(id, done, ready, claimed);
    private static CyclicNoteRewardReadModel Model(params CyclicNoteTaskSlot[] slots) => new(true, 4002, 2, 99, true, true, true, true, true, slots.ToImmutableArray());
    private static CyclicNoteRewardReadModel Green() => Model(S(11), S(22), S(33));
    private static CyclicNoteRewardReadModel One() => Model(S(11), S(22, done: CyclicNoteFact.No), S(33, ready: CyclicNoteFact.No));
    private static CyclicNoteRewardReadModel Only33() => Model(S(33), S(11, done: CyclicNoteFact.No), S(22, ready: CyclicNoteFact.No));
    private static CyclicNoteAttemptKey K(long task = 11, string? period = null, long batch = 99) => new(batch, period ?? Period, task);

    [Fact]
    public void Default_off_and_selection_failures_do_not_touch_storage_while_fresh_green_reads_missing_as_empty_candidate_snapshot()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "nested", "attempts.json");
        try
        {
            Assert.Throws<ArgumentNullException>(() => new CyclicNoteRewardAdmissionFilePreflight(null!));
            var store = new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage()); var preflight = new CyclicNoteRewardAdmissionFilePreflight(store);
            var disabled = preflight.Evaluate(new(false), Green(), null); Assert.Equal(CyclicNoteRewardAdmissionFileStatus.Rejected, disabled.Status); Assert.Equal("cyclic-note-reward-disabled", disabled.Reason); Assert.Null(disabled.ObservedLedger); Assert.Empty(disabled.Candidates); Assert.False(Directory.Exists(dir));
            Assert.Equal("cyclic-note-reward-policy-missing", preflight.Evaluate(null, Green(), Period).Reason); Assert.Equal("cyclic-note-reward-model-missing", preflight.Evaluate(On, null, Period).Reason); Assert.Equal("cyclic-note-phase-not-active", preflight.Evaluate(On, Green() with { Phase = 1 }, Period).Reason); Assert.Equal("cyclic-note-recv-map-unreadable", preflight.Evaluate(On, Green() with { RecvMapReadable = false }, Period).Reason); Assert.Equal("cyclic-note-no-claimable-task", preflight.Evaluate(On, Model(S(11, done: CyclicNoteFact.No), S(22, ready: CyclicNoteFact.No), S(33, claimed: CyclicNoteFact.Yes)), Period).Reason);
            Assert.False(Directory.Exists(dir));
            var fresh = preflight.Evaluate(On, Green(), Period); Assert.Equal(CyclicNoteRewardAdmissionFileStatus.Candidate, fresh.Status); Assert.Equal("cyclic-note-admission-further-checks-candidates", fresh.Reason); Assert.Equal(CyclicNoteAttemptLedger.Empty, fresh.ObservedLedger); Assert.Equal(new long[] { 11, 22, 33 }, fresh.Candidates.Select(c => c.TaskId)); Assert.True(PersistentLockReleasedProbe.IsReleased(path)); Assert.False(File.Exists(path));
            var invalidPeriod = preflight.Evaluate(On, Green(), "  "); Assert.Equal(CyclicNoteRewardAdmissionFileStatus.Rejected, invalidPeriod.Status); Assert.Equal("cyclic-note-admission-period-invalid", invalidPeriod.Reason); Assert.Equal(CyclicNoteAttemptLedger.Empty, invalidPeriod.ObservedLedger); Assert.Empty(invalidPeriod.Candidates); Assert.False(File.Exists(path));
            Directory.CreateDirectory(dir); const string corrupt = "{\"version\":1,\"entries\":[null]}"; File.WriteAllText(path, corrupt);
            var noRead = preflight.Evaluate(new(false), Green(), Period); Assert.Equal(CyclicNoteRewardAdmissionFileStatus.Rejected, noRead.Status); Assert.Equal("cyclic-note-reward-disabled", noRead.Reason); Assert.Null(noRead.ObservedLedger); Assert.Equal(corrupt, File.ReadAllText(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Real_terminal_collision_rejects_whole_plan_unresolved_blocks_other_targets_and_explicit_resolution_reopens_candidates_without_writes()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "attempts.json");
        try
        {
            var store = new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = new CyclicNoteAttemptCoordinator(store); var preflight = new CyclicNoteRewardAdmissionFilePreflight(store);
            Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, coordinator.Reserve(1, K(task: 22)).Status); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, coordinator.MarkInFlight(1).Status); var confirmed = coordinator.SettleInFlight(1, CyclicNoteAttemptOutcome.Confirmed); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, confirmed.Status); var original = File.ReadAllText(path);
            var collision = preflight.Evaluate(On, Green(), Period); Assert.Equal(CyclicNoteRewardAdmissionFileStatus.Rejected, collision.Status); Assert.Equal("cyclic-note-admission-target-already-recorded", collision.Reason); Assert.Equal(confirmed.Ledger, collision.ObservedLedger); Assert.Empty(collision.Candidates); Assert.Equal(original, File.ReadAllText(path));
            var otherPeriod = preflight.Evaluate(On, Green(), "other-day"); Assert.Equal(CyclicNoteRewardAdmissionFileStatus.Candidate, otherPeriod.Status); Assert.Equal(new long[] { 11, 22, 33 }, otherPeriod.Candidates.Select(c => c.TaskId)); Assert.Equal(confirmed.Ledger, otherPeriod.ObservedLedger); Assert.Equal(original, File.ReadAllText(path));
            var otherBatch = preflight.Evaluate(On, Green() with { BatchId = 100 }, Period); Assert.Equal(CyclicNoteRewardAdmissionFileStatus.Candidate, otherBatch.Status); Assert.Equal(confirmed.Ledger, otherBatch.ObservedLedger);
            var allowed = preflight.Evaluate(On, One(), Period); Assert.Equal(CyclicNoteRewardAdmissionFileStatus.Candidate, allowed.Status); Assert.Equal(11, Assert.Single(allowed.Candidates).TaskId); Assert.Equal(original, File.ReadAllText(path));
            Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, coordinator.Reserve(2, K(task: 88)).Status); var pendingOriginal = File.ReadAllText(path); var pending = preflight.Evaluate(On, Green(), Period); Assert.Equal(CyclicNoteRewardAdmissionFileStatus.Rejected, pending.Status); Assert.Equal("cyclic-note-attempt-unresolved-blocks", pending.Reason); Assert.Equal(2, pending.ObservedLedger!.Entries.Length); Assert.Equal(CyclicNoteAttemptPhase.Confirmed, pending.ObservedLedger.Entries[0].Phase); Assert.Equal(CyclicNoteAttemptPhase.Pending, pending.ObservedLedger.Entries[1].Phase); Assert.Empty(pending.Candidates); Assert.Equal(pendingOriginal, File.ReadAllText(path));
            Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, coordinator.MarkInFlight(2).Status); var unknown = coordinator.SettleInFlight(2, CyclicNoteAttemptOutcome.Unknown); var blockedUnknown = preflight.Evaluate(On, Green(), Period); Assert.Equal("cyclic-note-attempt-unresolved-blocks", blockedUnknown.Reason); Assert.Equal(unknown.Ledger, blockedUnknown.ObservedLedger);
            var resolved = coordinator.ResolveUnknown(2, CyclicNoteAttemptOutcome.Confirmed); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, resolved.Status); var reopened = preflight.Evaluate(On, Only33(), Period); Assert.Equal(CyclicNoteRewardAdmissionFileStatus.Candidate, reopened.Status); Assert.Equal(33, Assert.Single(reopened.Candidates).TaskId); Assert.Equal(resolved.Ledger, reopened.ObservedLedger); Assert.Equal(2, reopened.ObservedLedger!.Entries.Length); Assert.Equal(CyclicNoteAttemptPhase.Confirmed, reopened.ObservedLedger.Entries[1].Phase); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Corrupt_busy_and_read_only_ledgers_are_conservative_and_valid_reads_never_reserve_or_write()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "attempts.json");
        try
        {
            var store = new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = new CyclicNoteAttemptCoordinator(store); var preflight = new CyclicNoteRewardAdmissionFilePreflight(store);
            Directory.CreateDirectory(dir); const string corrupt = "{\"version\":1,\"entries\":[null]}"; File.WriteAllText(path, corrupt);
            var broken = preflight.Evaluate(On, Green(), Period); Assert.Equal(CyclicNoteRewardAdmissionFileStatus.AttemptStateUnavailable, broken.Status); Assert.Equal("cyclic-note-attempt-schema-invalid", broken.Reason); Assert.Null(broken.ObservedLedger); Assert.Empty(broken.Candidates); Assert.Equal(corrupt, File.ReadAllText(path));
            store.Write(CyclicNoteAttemptLedger.Empty); using (var lease = store.TryAcquireExclusiveLease(out var ignored)) { Assert.Null(ignored); Assert.NotNull(lease); var busy = preflight.Evaluate(On, Green(), Period); Assert.Equal(CyclicNoteRewardAdmissionFileStatus.AttemptStateUnavailable, busy.Status); Assert.Equal("cyclic-note-attempt-file-lock-busy", busy.Reason); Assert.Null(busy.ObservedLedger); Assert.Empty(busy.Candidates); }
            Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, coordinator.Reserve(1, K(task: 88)).Status); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, coordinator.MarkInFlight(1).Status); var confirmed = coordinator.SettleInFlight(1, CyclicNoteAttemptOutcome.Confirmed).Ledger!; store.Write(confirmed); var original = File.ReadAllText(path); File.SetAttributes(path, FileAttributes.ReadOnly);
            var allowed = preflight.Evaluate(On, One(), Period); Assert.Equal(CyclicNoteRewardAdmissionFileStatus.Candidate, allowed.Status); Assert.Equal(11, Assert.Single(allowed.Candidates).TaskId); Assert.Equal(confirmed, allowed.ObservedLedger); Assert.Equal(original, File.ReadAllText(path));
            var unrelatedTerminal = preflight.Evaluate(On, Green(), Period); Assert.Equal(CyclicNoteRewardAdmissionFileStatus.Candidate, unrelatedTerminal.Status); Assert.Equal(new long[] { 11, 22, 33 }, unrelatedTerminal.Candidates.Select(c => c.TaskId)); Assert.Equal(confirmed, unrelatedTerminal.ObservedLedger); Assert.Equal(original, File.ReadAllText(path)); var collision = preflight.Evaluate(On, Model(S(88), S(11, done: CyclicNoteFact.No), S(22, ready: CyclicNoteFact.No)), Period); Assert.Equal(CyclicNoteRewardAdmissionFileStatus.Rejected, collision.Status); Assert.Equal("cyclic-note-admission-target-already-recorded", collision.Reason); Assert.Equal(confirmed, collision.ObservedLedger); Assert.Empty(collision.Candidates); Assert.Equal(original, File.ReadAllText(path)); File.SetAttributes(path, FileAttributes.Normal); Assert.Equal(confirmed, store.Read().Ledger); Assert.Empty(Directory.GetFiles(dir, "*.tmp")); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (File.Exists(path)) File.SetAttributes(path, FileAttributes.Normal); if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }
}