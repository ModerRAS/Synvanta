using MyGardenWorld.Game.Cultivation;
using MyGardenWorld.Rules.Cultivation;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class CultivationAttemptFileStoreTests
{
    private static string TempPath() => Path.Combine(Path.GetTempPath(), "mygarden-cultivation-attempt-" + Guid.NewGuid().ToString("N"), "nested", "attempt.json");

    [Fact]
    public void Missing_then_reserved_settled_unknown_and_rolled_states_roundtrip_without_store_side_effects()
    {
        var path = TempPath(); var dir = Path.GetDirectoryName(Path.GetDirectoryName(path))!;
        try
        {
            var store = new CultivationAttemptFileStore(path, new FileSystemLedgerStorage()); var missing = store.Read(); Assert.Equal(CultivationAttemptFileStatus.Missing, missing.Status); Assert.Null(missing.State); Assert.Null(missing.Error); Assert.False(File.Exists(path));
            var reserved = CultivationAttemptRules.Reserve(CultivationAttemptRules.Empty(CultivationChainKind.Start), 1101).State; store.Write(reserved);
            var reread = new CultivationAttemptFileStore(path, new FileSystemLedgerStorage()).Read(); Assert.Equal(CultivationAttemptFileStatus.Valid, reread.Status); Assert.Equal(reserved, reread.State); Assert.Null(reread.Error);
            var flight = CultivationAttemptRules.MarkInFlight(reread.State).State; store.Write(flight); var confirmed = CultivationAttemptRules.Settle(flight, CultivationAttemptOutcome.Confirmed).State; store.Write(confirmed);
            var afterConfirm = new CultivationAttemptFileStore(path, new FileSystemLedgerStorage()).Read().State!; Assert.Equal(CultivationAttemptPhase.Confirmed, afterConfirm.Phase); Assert.Equal(1, afterConfirm.AttemptsThisRound); Assert.Equal(1, afterConfirm.AttemptsToday); Assert.Null(afterConfirm.PendingFlowerId);
            Assert.Equal("cultivation-attempt-not-idle-or-unresolved", CultivationAttemptRules.Reserve(afterConfirm, 1102).Reason); Assert.Equal(afterConfirm, store.Read().State);
            var rolled = CultivationAttemptRules.RollRound(afterConfirm).State; store.Write(rolled); var second = CultivationAttemptRules.Reserve(rolled, 1102).State; var unknown = CultivationAttemptRules.Settle(CultivationAttemptRules.MarkInFlight(second).State, CultivationAttemptOutcome.Unknown).State; store.Write(unknown);
            var loadedUnknown = new CultivationAttemptFileStore(path, new FileSystemLedgerStorage()).Read().State!; Assert.Equal(unknown, loadedUnknown); Assert.Equal(CultivationAttemptPhase.Unknown, loadedUnknown.Phase); Assert.Equal(1102, loadedUnknown.PendingFlowerId); Assert.Equal(2, loadedUnknown.AttemptsToday); Assert.Equal("cultivation-attempt-unresolved-prevents-roll", CultivationAttemptRules.RollRound(loadedUnknown).Reason);
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp")); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Corrupt_or_missing_store_invalid_write_busy_lease_and_recv_state_have_no_unexpected_mutation()
    {
        var path = TempPath(); var dir = Path.GetDirectoryName(Path.GetDirectoryName(path))!;
        try
        {
            Assert.Throws<ArgumentException>(() => new CultivationAttemptFileStore(" \t", new FileSystemLedgerStorage())); var store = new CultivationAttemptFileStore(path, new FileSystemLedgerStorage());
            Assert.Throws<ArgumentException>(() => store.Write(CultivationAttemptRules.Empty(CultivationChainKind.Start) with { PendingFlowerId = 1 })); Assert.False(Directory.Exists(dir));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path, "{\"version\":1}");
            var bad = store.Read(); Assert.Equal(CultivationAttemptFileStatus.Invalid, bad.Status); Assert.Null(bad.State); Assert.Equal("cultivation-attempt-schema-invalid", bad.Error);
            Assert.Throws<ArgumentException>(() => store.Write(CultivationAttemptRules.Empty(CultivationChainKind.Recv) with { AttemptsToday = 0, AttemptsThisRound = 1, PendingFlowerId = 1, Phase = CultivationAttemptPhase.Pending })); Assert.Equal("{\"version\":1}", File.ReadAllText(path));
            using (var lease = store.TryAcquireExclusiveLease(out var leaseError))
            {
                Assert.NotNull(lease); Assert.Null(leaseError); Assert.Null(store.TryAcquireExclusiveLease(out var busy)); Assert.Equal("cultivation-attempt-lock-busy", busy); Assert.Null(new CultivationAttemptFileStore(path, new FileSystemLedgerStorage()).TryAcquireExclusiveLease(out var other)); Assert.Equal("cultivation-attempt-lock-busy", other);
                var recv = CultivationAttemptRules.Reserve(CultivationAttemptRules.Empty(CultivationChainKind.Recv), 1201).State; store.Write(recv); Assert.Equal(recv, new CultivationAttemptFileStore(path, new FileSystemLedgerStorage()).Read().State); Assert.Equal(1, recv.AttemptsToday); Assert.Equal(1, recv.AttemptsThisRound);
            }
            using (var released = new CultivationAttemptFileStore(path, new FileSystemLedgerStorage()).TryAcquireExclusiveLease(out var after)) { Assert.NotNull(released); Assert.Null(after); }
            Assert.True(PersistentLockReleasedProbe.IsReleased(path)); Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp"));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }
}
