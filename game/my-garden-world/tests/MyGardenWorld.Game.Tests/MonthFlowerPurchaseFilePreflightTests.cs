using MyGardenWorld.Game.VipTiming;
using MyGardenWorld.Rules.VipTiming;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class MonthFlowerPurchaseFilePreflightTests
{
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "mygarden-monthflower-preflight-" + Guid.NewGuid().ToString("N"));
    private static MonthFlowerPurchaseEvidence Ready(long flower = 101) => new(true, flower, 100, VipFactState.Yes, VipFactState.Yes, 0, VipFactState.Yes, 500, 0, MonthFlowerLedgerStatus.Unknown);

    [Fact]
    public void Missing_file_projects_clean_but_does_not_enable_default_or_override_policy_or_nonfresh_facts()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "attempts.json");
        try
        {
            var store = new MonthFlowerAttemptFileStore(path, new FileSystemLedgerStorage());
            var defaults = MonthFlowerPurchaseFilePreflight.Evaluate(new(), Ready() with { LedgerStatus = MonthFlowerLedgerStatus.ConfirmedCurrentFlower }, store);
            Assert.True(defaults.Evaluated); Assert.Null(defaults.Error); Assert.Equal(MonthFlowerLedgerStatus.Clean, defaults.LedgerStatus); Assert.False(defaults.Eligibility!.Eligible); Assert.Equal("month-flower-purchase-disabled", defaults.Eligibility.Reason); Assert.Equal(MonthFlowerAttemptFileStatus.Missing, store.Read().Status);
            var enabled = MonthFlowerPurchaseFilePreflight.Evaluate(new(true), Ready() with { LedgerStatus = MonthFlowerLedgerStatus.Unknown }, store);
            Assert.True(enabled.Evaluated); Assert.Equal(MonthFlowerLedgerStatus.Clean, enabled.LedgerStatus); Assert.True(enabled.Eligibility!.Eligible); Assert.Equal("month-flower-purchase-further-checks-candidate", enabled.Eligibility.Reason);
            var stale = MonthFlowerPurchaseFilePreflight.Evaluate(new(true), Ready() with { SnapshotFresh = false, LedgerStatus = MonthFlowerLedgerStatus.Clean }, store); Assert.True(stale.Evaluated); Assert.Equal("month-flower-snapshot-not-fresh", stale.Eligibility!.Reason); Assert.False(stale.Eligibility.Eligible);
            Assert.Equal("month-flower-purchase-disabled", MonthFlowerPurchaseFilePreflight.Evaluate(new(), Ready() with { SnapshotFresh = false }, store).Eligibility!.Reason);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Under_lease_missing_file_evaluates_clean_and_leaves_no_lock_or_data_file()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "attempts.json");
        try
        {
            var store = new MonthFlowerAttemptFileStore(path, new FileSystemLedgerStorage());
            var result = MonthFlowerPurchaseFilePreflight.EvaluateUnderLease(new(true), Ready(), store);
            Assert.True(result.Evaluated); Assert.Null(result.Error); Assert.Equal(MonthFlowerLedgerStatus.Clean, result.LedgerStatus);
            Assert.True(result.Eligibility!.Eligible);
            Assert.True(PersistentLockReleasedProbe.IsReleased(path)); Assert.False(File.Exists(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Under_lease_busy_lock_is_not_evaluated_and_recovers_after_release()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "attempts.json");
        try
        {
            var store = new MonthFlowerAttemptFileStore(path, new FileSystemLedgerStorage());
            using var held = store.TryAcquireExclusiveLease(out _);
            Assert.NotNull(held);
            var busy = MonthFlowerPurchaseFilePreflight.EvaluateUnderLease(new(true), Ready(), store);
            Assert.False(busy.Evaluated); Assert.Equal("month-flower-attempt-lock-busy", busy.Error);
            Assert.Equal(MonthFlowerLedgerStatus.Unknown, busy.LedgerStatus); Assert.Null(busy.Eligibility);
            held.Dispose();
            var after = MonthFlowerPurchaseFilePreflight.EvaluateUnderLease(new(true), Ready(), store);
            Assert.True(after.Evaluated); Assert.True(after.Eligibility!.Eligible);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Under_lease_invalid_file_is_not_evaluated_and_file_is_unchanged()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "attempts.json");
        try
        {
            Directory.CreateDirectory(dir); File.WriteAllText(path, "{\"version\":1,\"attemptsThisCycle\":0}");
            var store = new MonthFlowerAttemptFileStore(path, new FileSystemLedgerStorage());
            var before = File.ReadAllText(path);
            var result = MonthFlowerPurchaseFilePreflight.EvaluateUnderLease(new(true), Ready(), store);
            Assert.False(result.Evaluated); Assert.Equal("month-flower-attempt-schema-invalid", result.Error);
            Assert.Equal(before, File.ReadAllText(path)); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Persisted_confirmed_state_selects_current_vs_other_and_rejects_caller_projected_status_spoof()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "attempts.json");
        try
        {
            var store = new MonthFlowerAttemptFileStore(path, new FileSystemLedgerStorage()); store.Write(new MonthFlowerAttemptState(1, 201, null, MonthFlowerPendingPhase.None));
            var same = MonthFlowerPurchaseFilePreflight.Evaluate(new(true), Ready(201) with { LedgerStatus = MonthFlowerLedgerStatus.Clean }, store);
            Assert.True(same.Evaluated); Assert.Equal(MonthFlowerLedgerStatus.ConfirmedCurrentFlower, same.LedgerStatus); Assert.Equal("month-flower-cycle-attempt-limit-or-invalid", same.Eligibility!.Reason);
            var other = MonthFlowerPurchaseFilePreflight.Evaluate(new(true, 168, 202), Ready(202) with { LedgerStatus = MonthFlowerLedgerStatus.Corrupt }, store);
            Assert.True(other.Evaluated); Assert.Equal(MonthFlowerLedgerStatus.ConfirmedOtherFlower, other.LedgerStatus); Assert.False(other.Eligibility!.Eligible); Assert.Equal("month-flower-cycle-attempt-limit-or-invalid", other.Eligibility.Reason);
            var mismatch = MonthFlowerPurchaseFilePreflight.Evaluate(new(true), Ready(202) with { FlowerId = 201 }, store); Assert.Equal(MonthFlowerLedgerStatus.ConfirmedCurrentFlower, mismatch.LedgerStatus); Assert.False(mismatch.Eligibility!.Eligible);
            Assert.Equal(201, store.Read().State!.ConfirmedFlowerId); Assert.Equal(1, store.Read().State!.AttemptsThisCycle);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Invalid_or_pending_inflight_unknown_file_never_becomes_a_candidate_even_with_clean_caller_claim()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "attempts.json");
        try
        {
            Directory.CreateDirectory(dir); File.WriteAllText(path, "{\"version\":1,\"attemptsThisCycle\":0}");
            var store = new MonthFlowerAttemptFileStore(path, new FileSystemLedgerStorage());
            var broken = MonthFlowerPurchaseFilePreflight.Evaluate(new(true), Ready() with { LedgerStatus = MonthFlowerLedgerStatus.Clean }, store);
            Assert.False(broken.Evaluated); Assert.Equal("month-flower-attempt-schema-invalid", broken.Error); Assert.Equal(MonthFlowerLedgerStatus.Unknown, broken.LedgerStatus); Assert.Null(broken.Eligibility); Assert.False(new MonthFlowerPurchasePreflightResult(false, "x", MonthFlowerLedgerStatus.Clean, new(true, "x")).Evaluated);
            File.Delete(path);
            var reserved = MonthFlowerAttemptRules.Reserve(MonthFlowerAttemptRules.Empty, 301).State; store.Write(reserved);
            var pending = MonthFlowerPurchaseFilePreflight.Evaluate(new(true), Ready(301) with { LedgerStatus = MonthFlowerLedgerStatus.Clean }, store); Assert.Equal(MonthFlowerLedgerStatus.Pending, pending.LedgerStatus); Assert.Equal("month-flower-cycle-attempt-limit-or-invalid", pending.Eligibility!.Reason);
            var flight = MonthFlowerAttemptRules.MarkInFlight(reserved).State; store.Write(flight);
            var inflight = MonthFlowerPurchaseFilePreflight.Evaluate(new(true), Ready(301), store); Assert.Equal(MonthFlowerLedgerStatus.InFlight, inflight.LedgerStatus); Assert.False(inflight.Eligibility!.Eligible);
            var unknown = MonthFlowerAttemptRules.Settle(flight, MonthFlowerAttemptOutcome.Unknown).State; store.Write(unknown);
            var uncertain = MonthFlowerPurchaseFilePreflight.Evaluate(new(true), Ready(301), store); Assert.Equal(MonthFlowerLedgerStatus.DeliveryUnknown, uncertain.LedgerStatus); Assert.False(uncertain.Eligibility!.Eligible); Assert.Equal(MonthFlowerLedgerStatus.Unknown, MonthFlowerPurchaseFilePreflight.Evaluate(new(), null, store).LedgerStatus);
            Assert.Equal("month-flower-evidence-missing", MonthFlowerPurchaseFilePreflight.Evaluate(new(true), null, store).Eligibility!.Reason);
            Assert.Equal("month-flower-purchase-disabled", MonthFlowerPurchaseFilePreflight.Evaluate(new(), null, store).Eligibility!.Reason);
            Assert.False(MonthFlowerPurchaseFilePreflight.Evaluate(new(true), Ready(301), null).Evaluated); Assert.Equal("month-flower-attempt-store-missing", MonthFlowerPurchaseFilePreflight.Evaluate(new(true), Ready(301), null).Error);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }
}
