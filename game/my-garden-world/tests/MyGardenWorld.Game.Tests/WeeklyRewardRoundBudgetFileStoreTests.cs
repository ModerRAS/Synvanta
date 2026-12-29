using MyGardenWorld.Game.WeeklyRewards;
using MyGardenWorld.Rules.WeeklyRewards;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class WeeklyRewardRoundBudgetFileStoreTests
{
    private static string TempPath() => Path.Combine(Path.GetTempPath(), "mygarden-weekly-round-budget-" + Guid.NewGuid().ToString("N"), "nested", "round.json");
    private static WeeklyRewardActionIdentity A() => new(WeeklyRewardActionKind.WeeklyActivity, "account-A", WeeklyTaskId: 1, BusinessWeekKey: "week-1");
    private static WeeklyRewardActionIdentity Box(int index = 0) => new(WeeklyRewardActionKind.ScoreBox, "account-A", GradeIndex: index);

    [Fact]
    public void Missing_then_reserved_unknown_settled_and_max_ready_states_roundtrip_without_store_side_effects()
    {
        var path = TempPath(); var dir = Path.GetDirectoryName(Path.GetDirectoryName(path))!;
        try
        {
            var store = new WeeklyRewardRoundBudgetFileStore(path, new FileSystemLedgerStorage()); var missing = store.Read(); Assert.Equal(WeeklyRewardRoundBudgetFileStatus.Missing, missing.Status); Assert.Null(missing.State); Assert.Null(missing.Error); Assert.False(File.Exists(path));
            var reserved = WeeklyRewardRoundBudgetRules.Reserve(WeeklyRewardRoundBudgetRules.Empty, A()).State; store.Write(reserved); var reread = new WeeklyRewardRoundBudgetFileStore(path, new FileSystemLedgerStorage()).Read(); Assert.Equal(WeeklyRewardRoundBudgetFileStatus.Valid, reread.Status); Assert.Null(reread.Error); Assert.Equal(reserved, reread.State);
            var flight = WeeklyRewardRoundBudgetRules.MarkInFlight(reread.State).State; store.Write(flight); var unknown = WeeklyRewardRoundBudgetRules.Settle(flight, WeeklyRewardRoundOutcome.Unknown).State; store.Write(unknown);
            var loadedUnknown = new WeeklyRewardRoundBudgetFileStore(path, new FileSystemLedgerStorage()).Read().State!; Assert.Equal(unknown, loadedUnknown); Assert.Equal(1, loadedUnknown.AttemptsStarted); Assert.Equal(A(), loadedUnknown.ActiveAction); Assert.Equal("weekly-round-pending-or-unknown-blocks", WeeklyRewardRoundBudgetRules.Reserve(loadedUnknown, Box()).Reason); Assert.Equal("weekly-round-unresolved-prevents-roll", WeeklyRewardRoundBudgetRules.RollToNextRound(loadedUnknown).Reason);
            var settled = WeeklyRewardRoundBudgetRules.Settle(flight, WeeklyRewardRoundOutcome.BusinessRejected).State; store.Write(settled); Assert.Equal(settled, new WeeklyRewardRoundBudgetFileStore(path, new FileSystemLedgerStorage()).Read().State); Assert.Equal(1, settled.AttemptsStarted); Assert.Null(settled.ActiveAction);
            var maxReady = new WeeklyRewardRoundState(5, null, WeeklyRewardRoundPhase.Ready); store.Write(maxReady); var loadedMax = new WeeklyRewardRoundBudgetFileStore(path, new FileSystemLedgerStorage()).Read().State!; Assert.Equal(maxReady, loadedMax); Assert.Equal("weekly-round-limit", WeeklyRewardRoundBudgetRules.Reserve(loadedMax, A()).Reason);
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp")); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Invalid_write_does_not_create_or_overwrite_and_optional_lease_blocks_only_cooperating_holders()
    {
        var path = TempPath(); var dir = Path.GetDirectoryName(Path.GetDirectoryName(path))!;
        try
        {
            Assert.Throws<ArgumentException>(() => new WeeklyRewardRoundBudgetFileStore(" \t", new FileSystemLedgerStorage())); var store = new WeeklyRewardRoundBudgetFileStore(path, new FileSystemLedgerStorage());
            Assert.Throws<ArgumentException>(() => store.Write(WeeklyRewardRoundBudgetRules.Empty with { AttemptsStarted = 6 })); Assert.False(Directory.Exists(dir)); Assert.Throws<ArgumentException>(() => store.Write(WeeklyRewardRoundBudgetRules.Empty with { Phase = WeeklyRewardRoundPhase.Pending })); Assert.False(Directory.Exists(dir));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!); var corrupt = "{\"version\":1,\"attemptsStarted\":0,\"phase\":0,\"activeAction\":null} extra"; File.WriteAllText(path, corrupt); var bad = store.Read(); Assert.Equal(WeeklyRewardRoundBudgetFileStatus.Invalid, bad.Status); Assert.Null(bad.State); Assert.Equal("weekly-round-json-invalid", bad.Error);
            Assert.Throws<ArgumentException>(() => store.Write(new WeeklyRewardRoundState(0, A(), WeeklyRewardRoundPhase.Ready))); Assert.Equal(corrupt, File.ReadAllText(path));
            using (var held = store.TryAcquireExclusiveLease(out var error))
            {
                Assert.NotNull(held); Assert.Null(error); Assert.Null(store.TryAcquireExclusiveLease(out var busy)); Assert.Equal("weekly-round-file-lock-busy", busy); Assert.Null(new WeeklyRewardRoundBudgetFileStore(path, new FileSystemLedgerStorage()).TryAcquireExclusiveLease(out var other)); Assert.Equal("weekly-round-file-lock-busy", other);
                var reserved = WeeklyRewardRoundBudgetRules.Reserve(WeeklyRewardRoundBudgetRules.Empty, Box(0)).State; store.Write(reserved); Assert.Equal(reserved, new WeeklyRewardRoundBudgetFileStore(path, new FileSystemLedgerStorage()).Read().State);
            }
            using (var released = new WeeklyRewardRoundBudgetFileStore(path, new FileSystemLedgerStorage()).TryAcquireExclusiveLease(out var after)) { Assert.NotNull(released); Assert.Null(after); }
            Assert.True(PersistentLockReleasedProbe.IsReleased(path)); Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp"));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }
}
