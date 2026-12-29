using MyGardenWorld.Game.CustomerOrders;
using MyGardenWorld.Rules.CustomerOrders;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class CustomerOrderRejectCooldownFileStoreTests
{
    private const long Now = 1_800_000_000_000;
    private static string TempPath() => Path.Combine(Path.GetTempPath(), "mygarden-customer-reject-cooldown-" + Guid.NewGuid().ToString("N"), "nested", "cooldown.json");
    private static CustomerOrderRejectCooldownSnapshot Empty => CustomerOrderRejectCooldownRules.Empty;

    [Fact]
    public void Missing_empty_recorded_and_multi_npc_snapshots_roundtrip_across_instances_without_auto_clearing_expiry()
    {
        var path = TempPath(); var dir = Path.GetDirectoryName(Path.GetDirectoryName(path))!;
        try
        {
            var store = new CustomerOrderRejectCooldownFileStore(path, new FileSystemLedgerStorage()); var missing = store.Read();
            Assert.Equal(CustomerOrderRejectCooldownFileStatus.Missing, missing.Status); Assert.Null(missing.Snapshot); Assert.Null(missing.Error); Assert.False(File.Exists(path));
            store.Write(Empty); var empty = new CustomerOrderRejectCooldownFileStore(path, new FileSystemLedgerStorage()).Read();
            Assert.Equal(CustomerOrderRejectCooldownFileStatus.Valid, empty.Status); Assert.Empty(empty.Snapshot!.Entries); Assert.Null(empty.Error); Assert.Equal("{\"version\":1,\"entries\":[]}", File.ReadAllText(path));
            var failed5 = CustomerOrderRejectCooldownRules.RecordRejectCallFailure(Empty, 5, Now).Snapshot!; store.Write(failed5);
            var read5 = new CustomerOrderRejectCooldownFileStore(path, new FileSystemLedgerStorage()).Read(); Assert.Equal(CustomerOrderRejectCooldownFileStatus.Valid, read5.Status); var entry5 = Assert.Single(read5.Snapshot!.Entries); Assert.Equal(5, entry5.NpcId); Assert.Equal(Now + 600_000, entry5.BlockedUntilUnixMs);
            Assert.True(CustomerOrderRejectCooldownRules.IsBlocked(read5.Snapshot, 5, Now + 599_999)); Assert.False(CustomerOrderRejectCooldownRules.IsBlocked(read5.Snapshot, 5, Now + 600_000)); Assert.Equal(Now + 600_000, read5.Snapshot.Entries.Single().BlockedUntilUnixMs);
            var extended = CustomerOrderRejectCooldownRules.RecordRejectCallFailure(read5.Snapshot, 5, Now + 1_000).Snapshot!;
            var with2 = CustomerOrderRejectCooldownRules.RecordRejectCallFailure(extended, 2, Now).Snapshot!; store.Write(with2);
            var readBoth = new CustomerOrderRejectCooldownFileStore(path, new FileSystemLedgerStorage()).Read(); Assert.Equal(new long[] { 2, 5 }, readBoth.Snapshot!.Entries.Select(e => e.NpcId)); Assert.Equal(new long[] { Now + 600_000, Now + 601_000 }, readBoth.Snapshot.Entries.Select(e => e.BlockedUntilUnixMs));
            var earlier = CustomerOrderRejectCooldownRules.RecordRejectCallFailure(readBoth.Snapshot, 5, Now + 500).Snapshot!; store.Write(earlier); var afterEarlier = new CustomerOrderRejectCooldownFileStore(path, new FileSystemLedgerStorage()).Read().Snapshot!; Assert.Equal(Now + 601_000, afterEarlier.Entries.Single(e => e.NpcId == 5).BlockedUntilUnixMs);
            Assert.Single(failed5.Entries); Assert.Equal(Now + 600_000, failed5.Entries[0].BlockedUntilUnixMs); Assert.Equal(2, readBoth.Snapshot.Entries.Count);
            var ordered = CustomerOrderRejectCooldownCodec.Serialize(new CustomerOrderRejectCooldownSnapshot(new[] { new CustomerOrderRejectCooldownEntry(9, 900), new CustomerOrderRejectCooldownEntry(3, 300) })); store.Write(new CustomerOrderRejectCooldownSnapshot(new[] { new CustomerOrderRejectCooldownEntry(9, 900), new CustomerOrderRejectCooldownEntry(3, 300) }));
            var canonical = new CustomerOrderRejectCooldownFileStore(path, new FileSystemLedgerStorage()).Read().Snapshot!; Assert.Equal(new long[] { 3, 9 }, canonical.Entries.Select(e => e.NpcId)); Assert.Equal(ordered, File.ReadAllText(path));
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp")); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Invalid_inputs_write_nothing_and_corrupt_files_stay_byte_for_byte_unchanged_until_explicit_valid_write()
    {
        var path = TempPath(); var dir = Path.GetDirectoryName(Path.GetDirectoryName(path))!;
        try
        {
            foreach (var blank in new string?[] { null, "", "  " }) Assert.Throws<ArgumentException>(() => new CustomerOrderRejectCooldownFileStore(blank!, new FileSystemLedgerStorage()));
            var store = new CustomerOrderRejectCooldownFileStore(path, new FileSystemLedgerStorage()); Assert.Throws<ArgumentNullException>(() => store.Write(null!));
            Assert.Throws<ArgumentException>(() => store.Write(new CustomerOrderRejectCooldownSnapshot(null!)));
            Assert.Throws<ArgumentException>(() => store.Write(new CustomerOrderRejectCooldownSnapshot(new[] { new CustomerOrderRejectCooldownEntry(0, Now) })));
            Assert.Throws<ArgumentException>(() => store.Write(new CustomerOrderRejectCooldownSnapshot(new[] { new CustomerOrderRejectCooldownEntry(5, 0) })));
            Assert.Throws<ArgumentException>(() => store.Write(new CustomerOrderRejectCooldownSnapshot(new[] { new CustomerOrderRejectCooldownEntry(5, 10), new CustomerOrderRejectCooldownEntry(5, 20) })));
            Assert.False(Directory.Exists(dir));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!); const string corrupt = "{\"version\":1,\"entries\":[null]}"; File.WriteAllText(path, corrupt);
            var bad = store.Read(); Assert.Equal(CustomerOrderRejectCooldownFileStatus.Invalid, bad.Status); Assert.Null(bad.Snapshot); Assert.Equal("customer-order-cooldown-schema-invalid", bad.Error);
            Assert.Throws<ArgumentException>(() => store.Write(new CustomerOrderRejectCooldownSnapshot(new[] { new CustomerOrderRejectCooldownEntry(5, -1) }))); Assert.Equal(corrupt, File.ReadAllText(path));
            File.WriteAllText(path, "{not-json"); Assert.Equal("customer-order-cooldown-json-invalid", new CustomerOrderRejectCooldownFileStore(path, new FileSystemLedgerStorage()).Read().Error); Assert.Equal("{not-json", File.ReadAllText(path));
            store.Write(Empty); var recovered = new CustomerOrderRejectCooldownFileStore(path, new FileSystemLedgerStorage()).Read(); Assert.Equal(CustomerOrderRejectCooldownFileStatus.Valid, recovered.Status); Assert.Empty(recovered.Snapshot!.Entries);
            var directoryTarget = Path.Combine(Path.GetDirectoryName(path)!, "directory-at-data-path"); Directory.CreateDirectory(directoryTarget); var directoryRead = new CustomerOrderRejectCooldownFileStore(directoryTarget, new FileSystemLedgerStorage()).Read();
            Assert.Equal(CustomerOrderRejectCooldownFileStatus.Invalid, directoryRead.Status); Assert.Null(directoryRead.Snapshot); Assert.Equal("customer-order-cooldown-file-read-failed", directoryRead.Error);
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp"));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Optional_exclusive_lease_is_nonwaiting_releasable_and_never_auto_locks_writes()
    {
        var path = TempPath(); var dir = Path.GetDirectoryName(Path.GetDirectoryName(path))!;
        try
        {
            var store = new CustomerOrderRejectCooldownFileStore(path, new FileSystemLedgerStorage()); var lease = store.TryAcquireExclusiveLease(out var error);
            Assert.NotNull(lease); Assert.Null(error); Assert.True(File.Exists(path + ".lock"));
            Assert.Null(store.TryAcquireExclusiveLease(out var sameError)); Assert.Equal("customer-order-cooldown-file-lock-busy", sameError);
            Assert.Null(new CustomerOrderRejectCooldownFileStore(path, new FileSystemLedgerStorage()).TryAcquireExclusiveLease(out var otherError)); Assert.Equal("customer-order-cooldown-file-lock-busy", otherError);
            var stored = CustomerOrderRejectCooldownRules.RecordRejectCallFailure(Empty, 5, Now).Snapshot!; store.Write(stored);
            Assert.Equal(Now + 600_000, store.Read().Snapshot!.Entries.Single().BlockedUntilUnixMs); lease!.Dispose(); lease.Dispose(); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
            var next = store.TryAcquireExclusiveLease(out error); Assert.NotNull(next); Assert.Null(error); next!.Dispose(); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }
}