using MyGardenWorld.Game.Cultivation;
using MyGardenWorld.Rules.Cultivation;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class CultivationCooldownFileStoreTests
{
    private static string TempPath() => Path.Combine(Path.GetTempPath(), "mygarden-cultivation-cooldown-" + Guid.NewGuid().ToString("N"), "nested", "cooldowns.json");
    private static CultivationCooldownLedger Ledger(long? start, long? recv) => new(new(start), new(recv));

    [Fact]
    public void Missing_then_independent_chain_ledgers_roundtrip_and_clear_across_store_instances()
    {
        var path = TempPath(); var dir = Path.GetDirectoryName(Path.GetDirectoryName(path))!;
        try
        {
            var store = new CultivationCooldownFileStore(path, new FileSystemLedgerStorage()); var missing = store.Read(); Assert.Equal(CultivationCooldownFileStatus.Missing, missing.Status); Assert.Null(missing.Ledger); Assert.Null(missing.Error); Assert.False(File.Exists(path));
            var startOnly = Ledger(5000, null); store.Write(startOnly); var read = new CultivationCooldownFileStore(path, new FileSystemLedgerStorage()).Read(); Assert.Equal(CultivationCooldownFileStatus.Valid, read.Status); Assert.Equal(startOnly, read.Ledger); Assert.Null(read.Error);
            var both = Ledger(5000, 9000); store.Write(both); Assert.Equal(both, new CultivationCooldownFileStore(path, new FileSystemLedgerStorage()).Read().Ledger);
            var cleared = new CultivationCooldownLedger(CultivationFailureCooldownRules.RecordAuthoritativeSuccess(both.Start).State, both.Recv); store.Write(cleared); var final = new CultivationCooldownFileStore(path, new FileSystemLedgerStorage()).Read(); Assert.Equal(cleared, final.Ledger); Assert.Null(final.Ledger!.Start.BlockedUntilUnixMs); Assert.Equal(9000, final.Ledger.Recv.BlockedUntilUnixMs); Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp")); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Invalid_write_leaves_missing_or_corrupt_file_untouched_and_optional_leases_are_mutually_exclusive()
    {
        var path = TempPath(); var dir = Path.GetDirectoryName(Path.GetDirectoryName(path))!;
        try
        {
            var store = new CultivationCooldownFileStore(path, new FileSystemLedgerStorage());
            Assert.Throws<ArgumentException>(() => store.Write(Ledger(0, null))); Assert.False(Directory.Exists(dir)); Assert.Throws<ArgumentException>(() => new CultivationCooldownFileStore(" ", new FileSystemLedgerStorage()));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!); var corrupt = "{\"version\":2,\"startBlockedUntilUnixMs\":null,\"recvBlockedUntilUnixMs\":null}"; File.WriteAllText(path, corrupt);
            var bad = store.Read(); Assert.Equal(CultivationCooldownFileStatus.Invalid, bad.Status); Assert.Null(bad.Ledger); Assert.Equal("cultivation-cooldown-version-unsupported", bad.Error);
            Assert.Throws<ArgumentException>(() => store.Write(Ledger(null, -1))); Assert.Equal(corrupt, File.ReadAllText(path));
            using (var held = store.TryAcquireExclusiveLease(out var error))
            {
                Assert.NotNull(held); Assert.Null(error); Assert.Null(store.TryAcquireExclusiveLease(out var same)); Assert.Equal("cultivation-cooldown-lock-busy", same); Assert.Null(new CultivationCooldownFileStore(path, new FileSystemLedgerStorage()).TryAcquireExclusiveLease(out var other)); Assert.Equal("cultivation-cooldown-lock-busy", other);
                var replacement = Ledger(null, 8000); store.Write(replacement); Assert.Equal(replacement, new CultivationCooldownFileStore(path, new FileSystemLedgerStorage()).Read().Ledger);
            }
            using (var reacquired = new CultivationCooldownFileStore(path, new FileSystemLedgerStorage()).TryAcquireExclusiveLease(out var after)) { Assert.NotNull(reacquired); Assert.Null(after); }
            Assert.True(PersistentLockReleasedProbe.IsReleased(path)); Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp"));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }
}
