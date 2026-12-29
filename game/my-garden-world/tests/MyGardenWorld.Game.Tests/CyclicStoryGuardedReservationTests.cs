using System.Collections.Immutable;
using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Rules.CyclicStory;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class CyclicStoryGuardedReservationTests
{
    private static readonly CyclicStoryOrderPolicy On = new(true, false);
    private static readonly CyclicStoryOrderPolicy Highest = new(true, true);
    private static readonly string Period = " day key ";
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "mygarden-cyclic-story-guarded-" + Guid.NewGuid().ToString("N"));
    private static CyclicStoryOrderSnapshot O(long idx, CyclicStoryFact ready = CyclicStoryFact.Yes, CyclicStoryFact cooling = CyclicStoryFact.No, long? remaining = 0, long? exp = 10, bool attempted = false) => new(idx, ready, cooling, remaining, exp, attempted);
    private static CyclicStoryOrderReadModel Model(params CyclicStoryOrderSnapshot[] orders) => new(true, 4003, 2, 99, true, true, true, 1, 5, orders.ToImmutableArray());
    private static CyclicStoryOrderReadModel Green() => Model(O(0), O(1), O(2), O(3));
    private static CyclicStoryAttemptKey K(long order = 0, string? period = null, long batch = 99) => new(batch, period ?? Period, order);

    [Fact]
    public void Admitted_green_plan_persists_first_pending_intent_then_requires_caller_updated_attempted_facts_to_reserve_next()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "nested", "account-A", "story-attempts.json");
        try
        {
            var store = new CyclicStoryAttemptFileStore(path, new FileSystemLedgerStorage()); var coord = new CyclicStoryAttemptCoordinator(store);
            var initial = coord.Inspect(); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Observed, initial.Status); Assert.Equal(CyclicStoryAttemptLedger.Empty, initial.Ledger); Assert.False(File.Exists(path));
            var reserved = coord.AdmitAndReserveFirst(7, On, Green(), Period); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, reserved.Status); Assert.Equal("cyclic-story-attempt-reserved-in-memory", reserved.Reason); var entry = Assert.Single(reserved.Ledger!.Entries); Assert.Equal(7, entry.AttemptId); Assert.Equal(K(order: 0), entry.Key); Assert.Equal(CyclicStoryAttemptPhase.Pending, entry.Phase);
            var restarted = new CyclicStoryAttemptCoordinator(new CyclicStoryAttemptFileStore(path, new FileSystemLedgerStorage())); Assert.Equal(reserved.Ledger, restarted.Inspect().Ledger); Assert.Equal(CyclicStoryAttemptPhase.Pending, restarted.Inspect().Ledger!.Entries.Single().Phase);
            var parallel = restarted.AdmitAndReserveFirst(8, On, Green(), Period); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Rejected, parallel.Status); Assert.Equal("cyclic-story-attempt-unresolved-blocks", parallel.Reason); Assert.Equal(reserved.Ledger, parallel.Ledger); Assert.Equal(reserved.Ledger, store.Read().Ledger);
            Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, restarted.MarkInFlight(7).Status); var confirmed = restarted.SettleInFlight(7, CyclicStoryAttemptOutcome.Confirmed); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, confirmed.Status); Assert.Equal(CyclicStoryAttemptPhase.Confirmed, confirmed.Ledger!.Entries.Single().Phase);
            var stalePlan = restarted.AdmitAndReserveFirst(8, On, Green(), Period); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Rejected, stalePlan.Status); Assert.Equal("cyclic-story-admission-target-already-recorded", stalePlan.Reason); Assert.Equal(confirmed.Ledger, stalePlan.Ledger); Assert.Equal(confirmed.Ledger, store.Read().Ledger);
            var correctedModel = Model(O(0, attempted: true), O(1), O(2));
            var next = restarted.AdmitAndReserveFirst(8, On, correctedModel, Period); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, next.Status); Assert.Equal("cyclic-story-attempt-reserved-in-memory", next.Reason); Assert.Equal(new long[] { 7, 8 }, next.Ledger!.Entries.Select(e => e.AttemptId)); Assert.Equal(CyclicStoryAttemptPhase.Confirmed, next.Ledger.Entries[0].Phase); Assert.Equal(CyclicStoryAttemptPhase.Pending, next.Ledger.Entries[1].Phase); Assert.Equal(K(order: 1), next.Ledger.Entries[1].Key);
            Assert.Equal(next.Ledger, new CyclicStoryAttemptCoordinator(new CyclicStoryAttemptFileStore(path, new FileSystemLedgerStorage())).Inspect().Ledger); Assert.Single(confirmed.Ledger.Entries); Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp")); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Disabled_policy_invalid_model_or_attempt_id_never_writes_and_highest_mode_reserves_only_its_selected_first_candidate()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "attempts.json");
        try
        {
            var store = new CyclicStoryAttemptFileStore(path, new FileSystemLedgerStorage()); var coord = new CyclicStoryAttemptCoordinator(store);
            var disabled = coord.AdmitAndReserveFirst(1, new(false, true), Green(), Period); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Rejected, disabled.Status); Assert.Equal("cyclic-story-submit-disabled", disabled.Reason); Assert.Empty(disabled.Ledger!.Entries); Assert.False(File.Exists(path));
            Assert.Equal("cyclic-story-policy-missing", coord.AdmitAndReserveFirst(1, null, Green(), Period).Reason); Assert.Equal("cyclic-story-model-missing", coord.AdmitAndReserveFirst(1, On, null, Period).Reason);
            Assert.Equal("cyclic-story-phase-not-active", coord.AdmitAndReserveFirst(1, On, Green() with { Phase = 3 }, Period).Reason); Assert.Equal("cyclic-story-no-highest-experience-eligible-order", coord.AdmitAndReserveFirst(1, Highest, Model(O(0, exp: null), O(1, remaining: 5)), Period).Reason);
            Assert.Equal("cyclic-story-admission-period-invalid", coord.AdmitAndReserveFirst(1, On, Green(), "   ").Reason);
            var badId = coord.AdmitAndReserveFirst(0, On, Green(), Period); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Rejected, badId.Status); Assert.Equal("cyclic-story-attempt-id-invalid", badId.Reason); Assert.Empty(badId.Ledger!.Entries); Assert.False(File.Exists(path));
            var bestPath = Path.Combine(dir, "best.json"); var bestStore = new CyclicStoryAttemptFileStore(bestPath, new FileSystemLedgerStorage()); var bestCoord = new CyclicStoryAttemptCoordinator(bestStore);
            var bestModel = Model(O(3, exp: 50), O(7, exp: 100), O(2, exp: 100), O(4, exp: 999, remaining: 1), O(5, exp: null));
            var chosen = bestCoord.AdmitAndReserveFirst(5, Highest, bestModel, Period); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, chosen.Status); Assert.Equal("cyclic-story-attempt-reserved-in-memory", chosen.Reason); var entry = Assert.Single(chosen.Ledger!.Entries); Assert.Equal(CyclicStoryAttemptPhase.Pending, entry.Phase); Assert.Equal(5, entry.AttemptId); Assert.Equal(K(order: 2), entry.Key);
            var bestRestart = new CyclicStoryAttemptCoordinator(new CyclicStoryAttemptFileStore(bestPath, new FileSystemLedgerStorage())); Assert.Equal(chosen.Ledger, bestRestart.Inspect().Ledger); Assert.Equal("cyclic-story-attempt-unresolved-blocks", bestRestart.AdmitAndReserveFirst(6, Highest, bestModel, Period).Reason); Assert.Equal(chosen.Ledger, bestStore.Read().Ledger);
            Assert.Empty(Directory.GetFiles(dir, "*.tmp")); Assert.True(PersistentLockReleasedProbe.IsReleased(path)); Assert.True(PersistentLockReleasedProbe.IsReleased(bestPath));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Corrupt_busy_or_read_only_state_never_returns_applied_and_read_only_failure_leaves_no_pending_intent()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "attempts.json");
        try
        {
            var store = new CyclicStoryAttemptFileStore(path, new FileSystemLedgerStorage()); var coord = new CyclicStoryAttemptCoordinator(store);
            Directory.CreateDirectory(dir); const string corrupt = "{\"version\":1,\"entries\":[null]}"; File.WriteAllText(path, corrupt);
            var broken = coord.AdmitAndReserveFirst(1, On, Green(), Period); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Unavailable, broken.Status); Assert.Equal("cyclic-story-attempt-schema-invalid", broken.Reason); Assert.Null(broken.Ledger); Assert.Equal(corrupt, File.ReadAllText(path));
            var disabledBroken = coord.AdmitAndReserveFirst(1, new(false, true), Green(), Period); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Unavailable, disabledBroken.Status); Assert.Equal(corrupt, File.ReadAllText(path));
            store.Write(CyclicStoryAttemptLedger.Empty);
            using (var lease = store.TryAcquireExclusiveLease(out var ignored))
            {
                Assert.Null(ignored); Assert.NotNull(lease); var busy = coord.AdmitAndReserveFirst(1, On, Green(), Period); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Unavailable, busy.Status); Assert.Equal("cyclic-story-attempt-file-lock-busy", busy.Reason); Assert.Null(busy.Ledger);
            }
            Assert.Equal(CyclicStoryAttemptLedger.Empty, store.Read().Ledger); Assert.True(PersistentLockReleasedProbe.IsReleased(path)); File.SetAttributes(path, FileAttributes.ReadOnly);
            var failed = coord.AdmitAndReserveFirst(9, On, Green(), Period); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.PersistenceFailed, failed.Status); Assert.Equal("cyclic-story-attempt-persist-failed", failed.Reason); Assert.Null(failed.Ledger);
            Assert.Equal(CyclicStoryAttemptLedger.Empty, coord.Inspect().Ledger); Assert.Empty(Directory.GetFiles(dir, "*.tmp")); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
            File.SetAttributes(path, FileAttributes.Normal); var recovered = coord.AdmitAndReserveFirst(9, On, Green(), Period); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, recovered.Status); var entry = Assert.Single(recovered.Ledger!.Entries); Assert.Equal(CyclicStoryAttemptPhase.Pending, entry.Phase); Assert.Equal(K(order: 0), entry.Key);
        }
        finally { if (File.Exists(path)) File.SetAttributes(path, FileAttributes.Normal); if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }
}