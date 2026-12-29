using MyGardenWorld.Game.CustomerOrders;
using MyGardenWorld.Rules.CustomerOrders;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class CustomerOrderRejectCooldownCoordinatorTests
{
    private const long Now = 1_800_000_000_000;
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "mygarden-customer-reject-coordinator-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Explicit_failure_blocks_only_that_npc_for_ten_minutes_across_restarts_and_never_shortens_or_auto_clears_expiry()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "nested", "account-A", "reject-cooldown.json");
        try
        {
            var store = new CustomerOrderRejectCooldownFileStore(path, new FileSystemLedgerStorage()); var coord = new CustomerOrderRejectCooldownCoordinator(store);
            var initial = coord.Inspect(5, Now); Assert.Equal(CustomerOrderRejectCooldownCoordinatorStatus.Inspected, initial.Status); Assert.False(initial.Blocked); Assert.Equal("customer-order-reject-cooldown-not-blocked", initial.Reason); Assert.Empty(initial.Snapshot!.Entries); Assert.False(File.Exists(path));
            var recorded = coord.RecordExplicitRejectCallFailure(5, Now); Assert.Equal(CustomerOrderRejectCooldownCoordinatorStatus.Applied, recorded.Status); Assert.Equal("customer-order-reject-cooldown-recorded", recorded.Reason); Assert.Equal(Now + 600_000, Assert.Single(recorded.Snapshot!.Entries).BlockedUntilUnixMs); Assert.Null(recorded.Blocked);
            var restarted = new CustomerOrderRejectCooldownCoordinator(new CustomerOrderRejectCooldownFileStore(path, new FileSystemLedgerStorage()));
            var inside = restarted.Inspect(5, Now + 599_999); Assert.Equal(CustomerOrderRejectCooldownCoordinatorStatus.Inspected, inside.Status); Assert.True(inside.Blocked); Assert.Equal("customer-order-reject-cooldown-blocked", inside.Reason); Assert.Equal(Now + 600_000, inside.Snapshot!.Entries.Single().BlockedUntilUnixMs);
            var boundary = restarted.Inspect(5, Now + 600_000); Assert.False(boundary.Blocked); Assert.Equal("customer-order-reject-cooldown-not-blocked", boundary.Reason); Assert.Single(boundary.Snapshot!.Entries); Assert.Equal(Now + 600_000, boundary.Snapshot.Entries[0].BlockedUntilUnixMs); Assert.False(restarted.Inspect(7, Now + 1).Blocked);
            var other = restarted.RecordExplicitRejectCallFailure(2, Now + 100); Assert.Equal(CustomerOrderRejectCooldownCoordinatorStatus.Applied, other.Status); Assert.Equal(new long[] { 2, 5 }, other.Snapshot!.Entries.Select(e => e.NpcId)); Assert.Equal(new long[] { Now + 600_100, Now + 600_000 }, other.Snapshot.Entries.Select(e => e.BlockedUntilUnixMs));
            var earlier = restarted.RecordExplicitRejectCallFailure(5, Now - 500_000); Assert.Equal(CustomerOrderRejectCooldownCoordinatorStatus.Applied, earlier.Status); Assert.Equal("customer-order-reject-cooldown-recorded", earlier.Reason); Assert.Equal(Now + 600_000, earlier.Snapshot!.Entries.Single(e => e.NpcId == 5).BlockedUntilUnixMs);
            var extended = restarted.RecordExplicitRejectCallFailure(5, Now + 1_000); Assert.Equal(Now + 601_000, extended.Snapshot!.Entries.Single(e => e.NpcId == 5).BlockedUntilUnixMs); Assert.Equal(Now + 600_100, extended.Snapshot.Entries.Single(e => e.NpcId == 2).BlockedUntilUnixMs);
            var persisted = new CustomerOrderRejectCooldownCoordinator(new CustomerOrderRejectCooldownFileStore(path, new FileSystemLedgerStorage())).Inspect(5, Now + 600_500); Assert.True(persisted.Blocked); Assert.Equal(Now + 601_000, persisted.Snapshot!.Entries.Single(e => e.NpcId == 5).BlockedUntilUnixMs); Assert.Equal(Now + 600_100, persisted.Snapshot.Entries.Single(e => e.NpcId == 2).BlockedUntilUnixMs);
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp")); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Invalid_arguments_corrupt_or_empty_state_never_write_and_inspect_uses_conservative_block_for_bad_arguments()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "reject-cooldown.json");
        try
        {
            Assert.Throws<ArgumentNullException>(() => new CustomerOrderRejectCooldownCoordinator(null!));
            var store = new CustomerOrderRejectCooldownFileStore(path, new FileSystemLedgerStorage()); var coord = new CustomerOrderRejectCooldownCoordinator(store);
            foreach (var (npc, now) in new[] { (0L, Now), (-1L, Now), (5L, 0L), (5L, -1L) })
            {
                var recorded = coord.RecordExplicitRejectCallFailure(npc, now); Assert.Equal(CustomerOrderRejectCooldownCoordinatorStatus.Rejected, recorded.Status); Assert.Equal("customer-order-reject-cooldown-arguments-invalid", recorded.Reason); Assert.Empty(recorded.Snapshot!.Entries); Assert.Null(recorded.Blocked);
                var inspected = coord.Inspect(npc, now); Assert.Equal(CustomerOrderRejectCooldownCoordinatorStatus.Inspected, inspected.Status); Assert.True(inspected.Blocked); Assert.Equal("customer-order-reject-cooldown-arguments-invalid-conservative", inspected.Reason); Assert.Empty(inspected.Snapshot!.Entries);
            }
            Assert.False(File.Exists(path)); Directory.CreateDirectory(dir); const string corrupt = "{\"version\":1,\"entries\":[null]}"; File.WriteAllText(path, corrupt);
            foreach (var result in new[] { coord.Inspect(5, Now), coord.RecordExplicitRejectCallFailure(5, Now) }) { Assert.Equal(CustomerOrderRejectCooldownCoordinatorStatus.Unavailable, result.Status); Assert.Equal("customer-order-cooldown-schema-invalid", result.Reason); Assert.Null(result.Snapshot); Assert.Null(result.Blocked); }
            Assert.Equal(corrupt, File.ReadAllText(path)); File.WriteAllText(path, ""); Assert.Equal("customer-order-cooldown-json-empty", coord.RecordExplicitRejectCallFailure(5, Now).Reason); Assert.Equal("", File.ReadAllText(path)); Assert.Empty(Directory.GetFiles(dir, "*.tmp")); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Held_lease_prevents_operations_and_read_only_valid_state_yields_persistence_failed_without_claiming_or_changing_cooldown()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "reject-cooldown.json");
        try
        {
            var store = new CustomerOrderRejectCooldownFileStore(path, new FileSystemLedgerStorage()); var coord = new CustomerOrderRejectCooldownCoordinator(store); store.Write(CustomerOrderRejectCooldownRules.Empty);
            using (var lease = store.TryAcquireExclusiveLease(out var ignored))
            {
                Assert.Null(ignored); Assert.NotNull(lease);
                foreach (var r in new[] { coord.Inspect(5, Now), coord.RecordExplicitRejectCallFailure(5, Now) }) { Assert.Equal(CustomerOrderRejectCooldownCoordinatorStatus.Unavailable, r.Status); Assert.Equal("customer-order-cooldown-file-lock-busy", r.Reason); Assert.Null(r.Snapshot); Assert.Null(r.Blocked); }
            }
            Assert.Empty(store.Read().Snapshot!.Entries); Assert.True(PersistentLockReleasedProbe.IsReleased(path)); File.SetAttributes(path, FileAttributes.ReadOnly);
            var failed = coord.RecordExplicitRejectCallFailure(5, Now); Assert.Equal(CustomerOrderRejectCooldownCoordinatorStatus.PersistenceFailed, failed.Status); Assert.Equal("customer-order-reject-cooldown-persist-failed", failed.Reason); Assert.Null(failed.Snapshot); Assert.Null(failed.Blocked);
            var still = coord.Inspect(5, Now); Assert.Equal(CustomerOrderRejectCooldownCoordinatorStatus.Inspected, still.Status); Assert.False(still.Blocked); Assert.Empty(still.Snapshot!.Entries); Assert.Empty(Directory.GetFiles(dir, "*.tmp")); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
            File.SetAttributes(path, FileAttributes.Normal); var recovered = coord.RecordExplicitRejectCallFailure(5, Now); Assert.Equal(CustomerOrderRejectCooldownCoordinatorStatus.Applied, recovered.Status); Assert.Equal(Now + 600_000, recovered.Snapshot!.Entries.Single().BlockedUntilUnixMs);
        }
        finally { if (File.Exists(path)) File.SetAttributes(path, FileAttributes.Normal); if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }
}