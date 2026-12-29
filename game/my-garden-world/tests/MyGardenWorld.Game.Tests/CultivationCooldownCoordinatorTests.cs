using MyGardenWorld.Game.Cultivation;
using MyGardenWorld.Rules.Cultivation;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class CultivationCooldownCoordinatorTests
{
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "mygarden-cultivation-coordinator-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Explicit_rejections_persist_per_chain_and_only_explicit_success_clears_after_expiry()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "cooldowns.json");
        try
        {
            var coordinator = new CultivationCooldownCoordinator(new CultivationCooldownFileStore(path, new FileSystemLedgerStorage()));
            var start = coordinator.RecordBusinessRejection(CultivationChainKind.Start, 1000); Assert.Equal(CultivationCooldownCoordinatorStatus.Applied, start.Status); Assert.Equal("cultivation-business-rejection-recorded", start.Reason); Assert.Equal(1_801_000, start.Ledger!.Start.BlockedUntilUnixMs); Assert.Null(start.Ledger.Recv.BlockedUntilUnixMs);
            var restarted = new CultivationCooldownCoordinator(new CultivationCooldownFileStore(path, new FileSystemLedgerStorage())); var recv = restarted.RecordBusinessRejection(CultivationChainKind.Recv, 500); Assert.Equal(CultivationCooldownCoordinatorStatus.Applied, recv.Status); Assert.Equal(1_801_000, recv.Ledger!.Start.BlockedUntilUnixMs); Assert.Equal(1_800_500, recv.Ledger.Recv.BlockedUntilUnixMs);
            var later = restarted.RecordBusinessRejection(CultivationChainKind.Start, 1100); Assert.Equal(1_801_100, later.Ledger!.Start.BlockedUntilUnixMs); Assert.Equal(1_800_500, later.Ledger.Recv.BlockedUntilUnixMs);
            Assert.False(CultivationFailureCooldownRules.IsBlocked(later.Ledger.Recv, 1_800_500)); Assert.Equal(1_800_500, new CultivationCooldownFileStore(path, new FileSystemLedgerStorage()).Read().Ledger!.Recv.BlockedUntilUnixMs);
            var cleared = restarted.RecordAuthoritativeSuccess(CultivationChainKind.Recv); Assert.Equal(CultivationCooldownCoordinatorStatus.Applied, cleared.Status); Assert.Equal("cultivation-cooldown-cleared", cleared.Reason); Assert.Null(cleared.Ledger!.Recv.BlockedUntilUnixMs); Assert.Equal(1_801_100, cleared.Ledger.Start.BlockedUntilUnixMs);
            Assert.Equal(cleared.Ledger, new CultivationCooldownFileStore(path, new FileSystemLedgerStorage()).Read().Ledger); Assert.True(PersistentLockReleasedProbe.IsReleased(path)); Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Invalid_chain_or_clock_writes_nothing_and_idempotent_success_on_missing_does_not_create_ledger()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "cooldowns.json");
        try
        {
            var store = new CultivationCooldownFileStore(path, new FileSystemLedgerStorage()); var coordinator = new CultivationCooldownCoordinator(store);
            foreach (var bad in new[] { (CultivationChainKind)99, (CultivationChainKind)(-1) }) { var r = coordinator.RecordBusinessRejection(bad, 1000); Assert.Equal(CultivationCooldownCoordinatorStatus.Rejected, r.Status); Assert.Equal("cultivation-cooldown-chain-invalid", r.Reason); Assert.Null(r.Ledger); Assert.Equal(CultivationCooldownCoordinatorStatus.Rejected, coordinator.RecordAuthoritativeSuccess(bad).Status); }
            Assert.False(Directory.Exists(dir));
            var noClock = coordinator.RecordBusinessRejection(CultivationChainKind.Start, 0); Assert.Equal(CultivationCooldownCoordinatorStatus.Rejected, noClock.Status); Assert.Equal("cultivation-cooldown-clock-invalid", noClock.Reason); Assert.Equal(CultivationFailureCooldownRules.Empty, noClock.Ledger!.Start); Assert.False(File.Exists(path));
            var alreadyClear = coordinator.RecordAuthoritativeSuccess(CultivationChainKind.Start); Assert.Equal(CultivationCooldownCoordinatorStatus.Applied, alreadyClear.Status); Assert.Equal("cultivation-cooldown-cleared", alreadyClear.Reason); Assert.False(File.Exists(path));
            var stored = coordinator.RecordBusinessRejection(CultivationChainKind.Start, 2000); Assert.True(File.Exists(path)); var before = File.ReadAllText(path); var again = coordinator.RecordAuthoritativeSuccess(CultivationChainKind.Start); Assert.Equal(CultivationCooldownCoordinatorStatus.Applied, again.Status); Assert.NotEqual(before, File.ReadAllText(path)); Assert.Null(again.Ledger!.Start.BlockedUntilUnixMs); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Busy_lease_or_corrupt_file_is_unavailable_without_overwriting_or_persisting_and_success_works_after_release()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "cooldowns.json");
        try
        {
            Directory.CreateDirectory(dir); var unsupported = "{\"version\":2,\"startBlockedUntilUnixMs\":null,\"recvBlockedUntilUnixMs\":null}"; File.WriteAllText(path, unsupported);
            var store = new CultivationCooldownFileStore(path, new FileSystemLedgerStorage()); var coordinator = new CultivationCooldownCoordinator(store);
            var bad = coordinator.RecordBusinessRejection(CultivationChainKind.Start, 1000); Assert.Equal(CultivationCooldownCoordinatorStatus.Unavailable, bad.Status); Assert.Equal("cultivation-cooldown-version-unsupported", bad.Reason); Assert.Null(bad.Ledger); Assert.Equal(unsupported, File.ReadAllText(path)); Assert.Equal(CultivationCooldownCoordinatorStatus.Unavailable, coordinator.RecordAuthoritativeSuccess(CultivationChainKind.Recv).Status); Assert.Equal(unsupported, File.ReadAllText(path));
            File.Delete(path);
            using (var held = store.TryAcquireExclusiveLease(out _))
            {
                Assert.NotNull(held); var busy = new CultivationCooldownCoordinator(new CultivationCooldownFileStore(path, new FileSystemLedgerStorage())).RecordBusinessRejection(CultivationChainKind.Recv, 2000); Assert.Equal(CultivationCooldownCoordinatorStatus.Unavailable, busy.Status); Assert.Equal("cultivation-cooldown-lock-busy", busy.Reason); Assert.Null(busy.Ledger); Assert.False(File.Exists(path));
            }
            var applied = coordinator.RecordBusinessRejection(CultivationChainKind.Recv, 2000); Assert.Equal(CultivationCooldownCoordinatorStatus.Applied, applied.Status); Assert.Equal(1_802_000, new CultivationCooldownFileStore(path, new FileSystemLedgerStorage()).Read().Ledger!.Recv.BlockedUntilUnixMs); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }
}
