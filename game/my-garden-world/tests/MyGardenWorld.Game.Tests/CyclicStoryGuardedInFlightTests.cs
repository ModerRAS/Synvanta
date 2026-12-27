using System.Collections.Immutable;
using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Rules.CyclicStory;
namespace MyGardenWorld.Game.Tests;
public sealed class CyclicStoryGuardedInFlightTests
{
    private static readonly CyclicStoryOrderPolicy On = new(true, false);
    private static readonly string Period = " day key ";
    private static CyclicStoryOrderSnapshot O(long idx, CyclicStoryFact ready = CyclicStoryFact.Yes, CyclicStoryFact cooling = CyclicStoryFact.No, long? remaining = 0, long? exp = 10, bool attempted = false) => new(idx, ready, cooling, remaining, exp, attempted);
    private static CyclicStoryOrderReadModel Model(params CyclicStoryOrderSnapshot[] orders) => new(true, 4003, 2, 99, true, true, true, 1, 5, orders.ToImmutableArray());
    private static CyclicStoryOrderReadModel Green() => Model(O(0), O(1), O(2), O(3));
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "mygarden-story-inflight-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Fresh_admission_with_own_pending_projected_away_marks_inflight_once_and_repeat_is_rejected_without_write()
    {
        var root = TempDir(); var path = Path.Combine(root, "attempts.json");
        try
        {
            var coordinator = new CyclicStoryAttemptCoordinator(new CyclicStoryAttemptFileStore(path)); var admitted = coordinator.AdmitAndReserveFirst(7, On, Green(), Period); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, admitted.Status); var pending = Assert.IsType<CyclicStoryAttemptLedger>(admitted.Ledger); Assert.Equal(CyclicStoryAttemptPhase.Pending, Assert.Single(pending.Entries).Phase);
            var marked = coordinator.MarkInFlightIfStillEligible(7, On, Green(), Period); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, marked.Status); var inflight = Assert.IsType<CyclicStoryAttemptLedger>(marked.Ledger); var entry = Assert.Single(inflight.Entries); Assert.Equal(CyclicStoryAttemptPhase.InFlight, entry.Phase); Assert.Equal(new CyclicStoryAttemptKey(99, Period, 0), entry.Key); Assert.Equal(inflight, coordinator.Inspect().Ledger); var raw = File.ReadAllText(path);
            var repeated = coordinator.MarkInFlightIfStillEligible(7, On, Green(), Period); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Rejected, repeated.Status); Assert.Equal("cyclic-story-attempt-not-pending", repeated.Reason); Assert.Equal(inflight, repeated.Ledger); Assert.Equal(raw, File.ReadAllText(path));
            Assert.Equal("attempts.json", Path.GetFileName(Assert.Single(Directory.GetFiles(root)))); Assert.False(File.Exists(path + ".lock")); Assert.Empty(Directory.GetFiles(root, "*.tmp"));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Disabled_changed_plan_wrong_key_or_unknown_attempt_is_rejected_with_pending_ledger_and_bytes_unchanged()
    {
        var cases = new (CyclicStoryOrderPolicy? Policy, CyclicStoryOrderReadModel? Model, string? Period, long Id, string? Reason)[]
        {
            (new(false, false), Green(), Period, 7, null),
            (On, Green() with { ActivityExists = false }, Period, 7, null),
            (On, Green(), "other period", 7, "cyclic-story-attempt-key-not-current"),
            (On, Green() with { BatchId = 100 }, Period, 7, "cyclic-story-attempt-key-not-current"),
            (On, Model(O(1), O(2)), Period, 7, "cyclic-story-attempt-target-not-current-candidate"),
            (On, null, Period, 7, null),
            (On, Green(), Period, 99, "cyclic-story-attempt-not-found"),
        };
        foreach (var c in cases)
        {
            var root = TempDir(); var path = Path.Combine(root, "attempts.json");
            try
            {
                var coordinator = new CyclicStoryAttemptCoordinator(new CyclicStoryAttemptFileStore(path)); var admitted = coordinator.AdmitAndReserveFirst(7, On, Green(), Period); var pending = Assert.IsType<CyclicStoryAttemptLedger>(admitted.Ledger); var raw = File.ReadAllText(path);
                var rejected = coordinator.MarkInFlightIfStillEligible(c.Id, c.Policy, c.Model, c.Period); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Rejected, rejected.Status); Assert.Equal(pending, rejected.Ledger); Assert.Equal(CyclicStoryAttemptPhase.Pending, Assert.Single(Assert.IsType<CyclicStoryAttemptLedger>(coordinator.Inspect().Ledger).Entries).Phase); Assert.Equal(raw, File.ReadAllText(path)); if (c.Reason is not null) Assert.Equal(c.Reason, rejected.Reason);
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
        }
    }

    [Fact]
    public void Read_only_review_matches_gate_without_writing_and_reports_busy_lease_or_nonpending_as_ineligible()
    {
        var root = TempDir(); var path = Path.Combine(root, "attempts.json"); CyclicStoryAttemptFileLease? held = null;
        try
        {
            var store = new CyclicStoryAttemptFileStore(path); var coordinator = new CyclicStoryAttemptCoordinator(store); var admitted = coordinator.AdmitAndReserveFirst(7, On, Green(), Period); var pending = Assert.IsType<CyclicStoryAttemptLedger>(admitted.Ledger); var raw = File.ReadAllText(path);
            var eligible = coordinator.ReviewInFlightEligibility(7, On, Green(), Period); Assert.True(eligible.Eligible); Assert.Equal("cyclic-story-attempt-inflight", eligible.Reason); Assert.Equal(pending, eligible.Ledger); Assert.Equal(raw, File.ReadAllText(path));
            var disabled = coordinator.ReviewInFlightEligibility(7, new CyclicStoryOrderPolicy(false, false), Green(), Period); Assert.False(disabled.Eligible); Assert.Equal(pending, disabled.Ledger); Assert.Equal(raw, File.ReadAllText(path));
            held = store.TryAcquireExclusiveLease(out var error); Assert.NotNull(held); Assert.Null(error); var busy = coordinator.ReviewInFlightEligibility(7, On, Green(), Period); Assert.False(busy.Eligible); Assert.Equal("cyclic-story-attempt-file-lock-busy", busy.Reason); Assert.Null(busy.Ledger); held.Dispose(); held = null;
            var marked = coordinator.MarkInFlightIfStillEligible(7, On, Green(), Period); var inflight = Assert.IsType<CyclicStoryAttemptLedger>(marked.Ledger); var after = coordinator.ReviewInFlightEligibility(7, On, Green(), Period); Assert.False(after.Eligible); Assert.Equal("cyclic-story-attempt-not-pending", after.Reason); Assert.Equal(inflight, after.Ledger);
        }
        finally { held?.Dispose(); if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }
}