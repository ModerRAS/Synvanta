using MyGardenWorld.Game.WeeklyRewards;
using MyGardenWorld.Rules.WeeklyRewards;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class WeeklyRewardAdmissionFilePreflightTests
{
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "mygarden-weekly-admission-preflight-" + Guid.NewGuid().ToString("N"));
    private static WeeklyRewardActionIdentity A() => new(WeeklyRewardActionKind.WeeklyActivity, "account-A", WeeklyTaskId: 30260001, BusinessWeekKey: "week-1");
    private static WeeklyRewardActionIdentity B() => new(WeeklyRewardActionKind.ScoreBox, "account-A", GradeIndex: 0);
    private static WeeklyRewardActionIdentity C() => new(WeeklyRewardActionKind.SysLevel, "account-A", Classify: 1, Level: 5);
    private static WeeklyRewardActionIdentity D() => new(WeeklyRewardActionKind.RoadNode, "account-A", RoadNodeId: 1001);
    private static WeeklyActivityRewardEvidence Weekly() => new(30260001, 100, 150, WeeklyRewardFact.Yes, WeeklyRewardFact.Yes, WeeklyRewardFact.No, false);
    private static ScoreBoxRewardEvidence Box() => new(0, 10, 25, WeeklyRewardFact.Yes, WeeklyRewardFact.Yes, WeeklyRewardFact.No, false);
    private static SysLevelRewardEvidence Level() => new(1, 5, 5, 30, WeeklyRewardFact.Yes, WeeklyRewardFact.Yes, WeeklyRewardFact.No, false);
    private static RoadNodeRewardEvidence Node() => new(1001, 10, null, 12, WeeklyRewardFact.Yes, WeeklyRewardFact.Yes, WeeklyRewardFact.No, false);

    [Fact]
    public void Missing_budget_and_cooldown_are_empty_for_all_four_families_and_no_files_are_created()
    {
        var dir = TempDir(); var budgetPath = Path.Combine(dir, "budget.json"); var cooldownPath = Path.Combine(dir, "cooldown.json");
        try
        {
            var budget = new WeeklyRewardRoundBudgetFileStore(budgetPath, new FileSystemLedgerStorage()); var cooldown = new WeeklyRewardActionCooldownFileStore(cooldownPath, new FileSystemLedgerStorage());
            var a = WeeklyRewardAdmissionFilePreflight.EvaluateWeeklyActivity(new(true), Weekly(), A(), 1000, budget, cooldown); Assert.True(a.Evaluated); Assert.Null(a.Error); Assert.Equal(WeeklyRewardRoundBudgetRules.Empty, a.Budget); Assert.Equal(A(), a.Cooldown!.Identity); Assert.Null(a.Cooldown.BlockedUntilUnixMs); Assert.True(a.Eligibility!.Eligible); Assert.True(a.Admission!.Admissible);
            var b = WeeklyRewardAdmissionFilePreflight.EvaluateScoreBox(new(true), Box(), B(), 1000, budget, cooldown); Assert.True(b.Admission!.Admissible); Assert.Equal(0, b.Cooldown!.Identity!.GradeIndex);
            var c = WeeklyRewardAdmissionFilePreflight.EvaluateSysLevel(new(true), Level(), C(), 1000, budget, cooldown); Assert.True(c.Admission!.Admissible); Assert.Equal(5, c.Cooldown!.Identity!.Level);
            var d = WeeklyRewardAdmissionFilePreflight.EvaluateRoadNode(new(true), Node(), D(), 1000, budget, cooldown); Assert.True(d.Admission!.Admissible); Assert.Equal(1001, d.Cooldown!.Identity!.RoadNodeId);
            Assert.False(WeeklyRewardAdmissionFilePreflight.EvaluateWeeklyActivity(new(), Weekly(), A(), 1000, budget, cooldown).Admission!.Admissible); Assert.False(Directory.Exists(dir)); Assert.True(PersistentLockReleasedProbe.IsReleased(budgetPath)); Assert.True(PersistentLockReleasedProbe.IsReleased(cooldownPath));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Persisted_budget_and_cooldown_and_caller_time_compose_to_conservative_admission()
    {
        var dir = TempDir(); var budgetPath = Path.Combine(dir, "budget.json"); var cooldownPath = Path.Combine(dir, "cooldown.json");
        try
        {
            var budget = new WeeklyRewardRoundBudgetFileStore(budgetPath, new FileSystemLedgerStorage()); var cooldown = new WeeklyRewardActionCooldownFileStore(cooldownPath, new FileSystemLedgerStorage());
            var budgetCoord = new WeeklyRewardRoundBudgetCoordinator(budget); var cooldownCoord = new WeeklyRewardActionCooldownCoordinator(cooldown, A()); budgetCoord.Reserve(A()); cooldownCoord.RecordBusinessRejection(1000);
            var blocked = WeeklyRewardAdmissionFilePreflight.EvaluateWeeklyActivity(new(true), Weekly(), A(), 2000, budget, cooldown); Assert.True(blocked.Evaluated); Assert.Equal(WeeklyRewardRoundPhase.Pending, blocked.Budget!.Phase); Assert.Equal(601_000, blocked.Cooldown!.BlockedUntilUnixMs); Assert.Equal("weekly-admission-cooldown-blocked", blocked.Admission!.Reason); Assert.True(blocked.Eligibility!.Eligible);
            cooldownCoord.RecordAuthoritativeSuccess(); var pendingBudget = WeeklyRewardAdmissionFilePreflight.EvaluateWeeklyActivity(new(true), Weekly(), A(), 2000, budget, cooldown); Assert.Equal("weekly-admission-pending-or-unknown-blocks", pendingBudget.Admission!.Reason); Assert.Null(pendingBudget.Cooldown!.BlockedUntilUnixMs);
            Assert.Equal(WeeklyRewardBudgetCoordinatorStatus.Applied, budgetCoord.MarkInFlight().Status); Assert.Equal(WeeklyRewardBudgetCoordinatorStatus.Applied, budgetCoord.Settle(WeeklyRewardRoundOutcome.BusinessRejected).Status); var admitted = WeeklyRewardAdmissionFilePreflight.EvaluateWeeklyActivity(new(true), Weekly(), A(), 2000, budget, cooldown); Assert.True(admitted.Admission!.Admissible); Assert.Equal(1, admitted.Budget!.AttemptsStarted); Assert.Equal(WeeklyRewardRoundPhase.Ready, admitted.Budget.Phase);
            var wrongCooldown = WeeklyRewardAdmissionFilePreflight.EvaluateScoreBox(new(true), Box(), B(), 2000, budget, cooldown); Assert.True(wrongCooldown.Evaluated); Assert.Equal("weekly-admission-cooldown-identity-mismatch", wrongCooldown.Admission!.Reason); Assert.Equal(A(), wrongCooldown.Cooldown!.Identity);
            Assert.True(WeeklyRewardRoundBudgetRules.IsValid(admitted.Budget)); Assert.Equal(admitted.Budget, new WeeklyRewardRoundBudgetFileStore(budgetPath, new FileSystemLedgerStorage()).Read().State); Assert.Equal(admitted.Cooldown, new WeeklyRewardActionCooldownFileStore(cooldownPath, new FileSystemLedgerStorage()).Read().Cooldown);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Evidence_action_mismatch_or_bad_files_or_missing_stores_is_not_a_positive_admission_and_is_not_overwritten()
    {
        var dir = TempDir(); var budgetPath = Path.Combine(dir, "budget.json"); var cooldownPath = Path.Combine(dir, "cooldown.json");
        try
        {
            var budget = new WeeklyRewardRoundBudgetFileStore(budgetPath, new FileSystemLedgerStorage()); var cooldown = new WeeklyRewardActionCooldownFileStore(cooldownPath, new FileSystemLedgerStorage());
            var wrongTarget = WeeklyRewardAdmissionFilePreflight.EvaluateWeeklyActivity(new(true), Weekly(), A() with { WeeklyTaskId = 30260002 }, 1000, budget, cooldown); Assert.False(wrongTarget.Evaluated); Assert.Equal("weekly-admission-action-evidence-mismatch", wrongTarget.Error); Assert.True(wrongTarget.Eligibility!.Eligible); Assert.Null(wrongTarget.Admission); Assert.Null(wrongTarget.Budget); Assert.Null(wrongTarget.Cooldown);
            var wrongFamily = WeeklyRewardAdmissionFilePreflight.EvaluateSysLevel(new(true), Level(), C() with { Classify = 2 }, 1000, budget, cooldown); Assert.False(wrongFamily.Evaluated); Assert.Equal("weekly-admission-action-evidence-mismatch", wrongFamily.Error);
            Assert.Equal("weekly-round-file-store-missing", WeeklyRewardAdmissionFilePreflight.EvaluateRoadNode(new(true), Node(), D(), 1000, null, cooldown).Error); Assert.Equal("weekly-cooldown-file-store-missing", WeeklyRewardAdmissionFilePreflight.EvaluateRoadNode(new(true), Node(), D(), 1000, budget, null).Error);
            Directory.CreateDirectory(dir); var badBudget = "{\"version\":2,\"attemptsStarted\":0,\"phase\":0,\"activeAction\":null}"; File.WriteAllText(budgetPath, badBudget);
            var badB = WeeklyRewardAdmissionFilePreflight.EvaluateScoreBox(new(true), Box(), B(), 1000, budget, cooldown); Assert.False(badB.Evaluated); Assert.Equal("weekly-round-version-unsupported", badB.Error); Assert.Null(badB.Budget); Assert.Null(badB.Admission); Assert.Equal(badBudget, File.ReadAllText(budgetPath)); Assert.False(File.Exists(cooldownPath));
            File.Delete(budgetPath); var badCooldown = "{\"version\":1}"; File.WriteAllText(cooldownPath, badCooldown);
            var badC = WeeklyRewardAdmissionFilePreflight.EvaluateScoreBox(new(true), Box(), B(), 1000, budget, cooldown); Assert.False(badC.Evaluated); Assert.Equal("weekly-cooldown-schema-invalid", badC.Error); Assert.NotNull(badC.Budget); Assert.Null(badC.Cooldown); Assert.Null(badC.Admission); Assert.Equal(badCooldown, File.ReadAllText(cooldownPath)); Assert.False(File.Exists(budgetPath));
            File.Delete(cooldownPath);
            var missingEvidence = WeeklyRewardAdmissionFilePreflight.EvaluateRoadNode(new(true), null, D(), 1000, budget, cooldown); Assert.True(missingEvidence.Evaluated); Assert.False(missingEvidence.Admission!.Admissible); Assert.Equal("weekly-admission-eligibility-not-eligible", missingEvidence.Admission.Reason); Assert.False(missingEvidence.Eligibility!.Eligible); Assert.Equal(D(), missingEvidence.Cooldown!.Identity);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void UnderLease_missing_files_evaluate_all_four_families_and_leave_no_lock_files()
    {
        var dir = TempDir(); var budgetPath = Path.Combine(dir, "budget.json"); var cooldownPath = Path.Combine(dir, "cooldown.json");
        try
        {
            var budget = new WeeklyRewardRoundBudgetFileStore(budgetPath, new FileSystemLedgerStorage()); var cooldown = new WeeklyRewardActionCooldownFileStore(cooldownPath, new FileSystemLedgerStorage());
            var a = WeeklyRewardAdmissionFilePreflight.EvaluateWeeklyActivityUnderLease(new(true), Weekly(), A(), 1000, budget, cooldown); Assert.True(a.Evaluated); Assert.Null(a.Error); Assert.Equal(WeeklyRewardRoundBudgetRules.Empty, a.Budget); Assert.True(a.Admission!.Admissible);
            var b = WeeklyRewardAdmissionFilePreflight.EvaluateScoreBoxUnderLease(new(true), Box(), B(), 1000, budget, cooldown); Assert.True(b.Admission!.Admissible);
            var c = WeeklyRewardAdmissionFilePreflight.EvaluateSysLevelUnderLease(new(true), Level(), C(), 1000, budget, cooldown); Assert.True(c.Admission!.Admissible);
            var d = WeeklyRewardAdmissionFilePreflight.EvaluateRoadNodeUnderLease(new(true), Node(), D(), 1000, budget, cooldown); Assert.True(d.Admission!.Admissible);
            Assert.True(PersistentLockReleasedProbe.IsReleased(budgetPath)); Assert.False(File.Exists(cooldownPath)); Assert.False(File.Exists(budgetPath)); Assert.True(PersistentLockReleasedProbe.IsReleased(cooldownPath));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void UnderLease_busy_lease_is_not_evaluated_and_first_lease_is_released_when_second_is_busy()
    {
        var dir = TempDir(); var budgetPath = Path.Combine(dir, "budget.json"); var cooldownPath = Path.Combine(dir, "cooldown.json");
        try
        {
            var budget = new WeeklyRewardRoundBudgetFileStore(budgetPath, new FileSystemLedgerStorage()); var cooldown = new WeeklyRewardActionCooldownFileStore(cooldownPath, new FileSystemLedgerStorage());
            using var budgetLease = budget.TryAcquireExclusiveLease(out var _); Assert.NotNull(budgetLease);
            var busyBudget = WeeklyRewardAdmissionFilePreflight.EvaluateWeeklyActivityUnderLease(new(true), Weekly(), A(), 1000, budget, cooldown);
            Assert.False(busyBudget.Evaluated); Assert.Equal("weekly-round-file-lock-busy", busyBudget.Error); Assert.Null(busyBudget.Admission);
            budgetLease.Dispose();
            using var cooldownLease = cooldown.TryAcquireExclusiveLease(out var _); Assert.NotNull(cooldownLease);
            var busyCooldown = WeeklyRewardAdmissionFilePreflight.EvaluateWeeklyActivityUnderLease(new(true), Weekly(), A(), 1000, budget, cooldown);
            Assert.False(busyCooldown.Evaluated); Assert.Equal("weekly-cooldown-file-lock-busy", busyCooldown.Error);
            using var reacquired = budget.TryAcquireExclusiveLease(out var _); Assert.NotNull(reacquired);
            reacquired.Dispose();
            cooldownLease.Dispose();
            var ok = WeeklyRewardAdmissionFilePreflight.EvaluateWeeklyActivityUnderLease(new(true), Weekly(), A(), 1000, budget, cooldown); Assert.True(ok.Evaluated); Assert.True(ok.Admission!.Admissible);
            Assert.True(PersistentLockReleasedProbe.IsReleased(budgetPath)); Assert.True(PersistentLockReleasedProbe.IsReleased(cooldownPath));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void UnderLease_bad_budget_file_is_not_evaluated_and_not_overwritten()
    {
        var dir = TempDir(); var budgetPath = Path.Combine(dir, "budget.json"); var cooldownPath = Path.Combine(dir, "cooldown.json");
        try
        {
            var budget = new WeeklyRewardRoundBudgetFileStore(budgetPath, new FileSystemLedgerStorage()); var cooldown = new WeeklyRewardActionCooldownFileStore(cooldownPath, new FileSystemLedgerStorage());
            Directory.CreateDirectory(dir); var badBudget = "{\"version\":2,\"attemptsStarted\":0,\"phase\":0,\"activeAction\":null}"; File.WriteAllText(budgetPath, badBudget);
            var bad = WeeklyRewardAdmissionFilePreflight.EvaluateWeeklyActivityUnderLease(new(true), Weekly(), A(), 1000, budget, cooldown);
            Assert.False(bad.Evaluated); Assert.Equal("weekly-round-version-unsupported", bad.Error); Assert.Null(bad.Admission);
            Assert.Equal(badBudget, File.ReadAllText(budgetPath)); Assert.True(PersistentLockReleasedProbe.IsReleased(budgetPath)); Assert.True(PersistentLockReleasedProbe.IsReleased(cooldownPath));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }
}
