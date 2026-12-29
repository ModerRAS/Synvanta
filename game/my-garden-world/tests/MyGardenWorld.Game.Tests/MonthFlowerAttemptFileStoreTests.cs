using MyGardenWorld.Game.VipTiming;
using MyGardenWorld.Rules.VipTiming;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class MonthFlowerAttemptFileStoreTests
{
    private static string TempPath() => Path.Combine(Path.GetTempPath(), "mygarden-monthflower-store-" + Guid.NewGuid().ToString("N"), "nested", "month-flower.json");

    [Fact]
    public void Explicit_store_roundtrips_reserved_confirmed_and_unknown_without_mutating_them()
    {
        var path = TempPath(); var directory = Path.GetDirectoryName(Path.GetDirectoryName(path))!;
        try
        {
            var store = new MonthFlowerAttemptFileStore(path, new FileSystemLedgerStorage());
            var missing = store.Read(); Assert.Equal(MonthFlowerAttemptFileStatus.Missing, missing.Status); Assert.Null(missing.State); Assert.Null(missing.Error); Assert.False(File.Exists(path));
            var pending = MonthFlowerAttemptRules.Reserve(MonthFlowerAttemptRules.Empty, 51).State;
            store.Write(pending);
            var reread = new MonthFlowerAttemptFileStore(path, new FileSystemLedgerStorage()).Read(); Assert.Equal(MonthFlowerAttemptFileStatus.Valid, reread.Status); Assert.Equal(pending, reread.State); Assert.Null(reread.Error);
            var flight = MonthFlowerAttemptRules.MarkInFlight(reread.State).State; store.Write(flight);
            var confirmed = MonthFlowerAttemptRules.Settle(flight, MonthFlowerAttemptOutcome.Confirmed).State; store.Write(confirmed);
            var afterConfirm = new MonthFlowerAttemptFileStore(path, new FileSystemLedgerStorage()).Read().State!; Assert.Equal(51, afterConfirm.ConfirmedFlowerId); Assert.Null(afterConfirm.PendingFlowerId); Assert.Equal(1, afterConfirm.AttemptsThisCycle);
            Assert.Equal("month-flower-attempt-cycle-limit", MonthFlowerAttemptRules.Reserve(afterConfirm, 52).Reason); Assert.Equal(confirmed, afterConfirm);
            var rolled = MonthFlowerAttemptRules.RollToNextCycle(afterConfirm).State; store.Write(rolled); Assert.Equal(MonthFlowerAttemptRules.Empty, new MonthFlowerAttemptFileStore(path, new FileSystemLedgerStorage()).Read().State);
            var next = MonthFlowerAttemptRules.Reserve(MonthFlowerAttemptRules.Empty, 52).State; var unknown = MonthFlowerAttemptRules.Settle(MonthFlowerAttemptRules.MarkInFlight(next).State, MonthFlowerAttemptOutcome.Unknown).State; store.Write(unknown);
            var afterUnknown = new MonthFlowerAttemptFileStore(path, new FileSystemLedgerStorage()).Read().State!; Assert.Equal(MonthFlowerPendingPhase.Unknown, afterUnknown.PendingPhase); Assert.Equal(52, afterUnknown.PendingFlowerId);
            Assert.Equal("month-flower-attempt-pending-prevents-roll", MonthFlowerAttemptRules.RollToNextCycle(afterUnknown).Reason);
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp")); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void Corrupt_file_stays_unchanged_when_invalid_write_is_rejected_and_optional_lease_blocks_only_cooperating_callers()
    {
        var path = TempPath(); var directory = Path.GetDirectoryName(Path.GetDirectoryName(path))!;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path, "{bad");
            var store = new MonthFlowerAttemptFileStore(path, new FileSystemLedgerStorage()); var broken = store.Read(); Assert.Equal(MonthFlowerAttemptFileStatus.Invalid, broken.Status); Assert.Null(broken.State); Assert.Equal("month-flower-attempt-json-invalid", broken.Error);
            Assert.Throws<ArgumentException>(() => store.Write(MonthFlowerAttemptRules.Empty with { AttemptsThisCycle = -1 })); Assert.Equal("{bad", File.ReadAllText(path));
            var freshPath = TempPath(); var freshDir = Path.GetDirectoryName(Path.GetDirectoryName(freshPath))!; var fresh = new MonthFlowerAttemptFileStore(freshPath, new FileSystemLedgerStorage());
            Assert.Throws<ArgumentException>(() => fresh.Write(MonthFlowerAttemptRules.Empty with { PendingFlowerId = 1 })); Assert.False(Directory.Exists(freshDir));
            using (var lease = store.TryAcquireExclusiveLease(out var error))
            {
                Assert.NotNull(lease); Assert.Null(error); Assert.Null(store.TryAcquireExclusiveLease(out var same)); Assert.Equal("month-flower-attempt-lock-busy", same);
                Assert.Null(new MonthFlowerAttemptFileStore(path, new FileSystemLedgerStorage()).TryAcquireExclusiveLease(out var other)); Assert.Equal("month-flower-attempt-lock-busy", other);
                store.Write(MonthFlowerAttemptRules.Reserve(MonthFlowerAttemptRules.Empty, 61).State);
                Assert.Equal(MonthFlowerAttemptFileStatus.Valid, new MonthFlowerAttemptFileStore(path, new FileSystemLedgerStorage()).Read().Status);
            }
            using (var second = new MonthFlowerAttemptFileStore(path, new FileSystemLedgerStorage()).TryAcquireExclusiveLease(out var secondError)) { Assert.NotNull(second); Assert.Null(secondError); }
            Assert.Throws<ArgumentException>(() => new MonthFlowerAttemptFileStore("  ", new FileSystemLedgerStorage()));
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp")); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }
}
