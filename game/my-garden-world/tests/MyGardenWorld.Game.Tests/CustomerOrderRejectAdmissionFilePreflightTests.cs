using MyGardenWorld.Game.CustomerOrders;
using MyGardenWorld.Rules.CustomerOrders;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class CustomerOrderRejectAdmissionFilePreflightTests
{
    private const long Now = 1_800_000_000_000;
    private static readonly CustomerOrderRejectPolicy On = new(true, true);
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "mygarden-customer-reject-admission-" + Guid.NewGuid().ToString("N"));
    private static CustomerOrderRejectEvidence Ready(long npc = 5, long now = Now, CustomerOrderRejectCooldownSnapshot? cooldown = null, bool pending = false, bool guards = true, bool writable = true, CustomerOrderTriState safe = CustomerOrderTriState.Yes) => new(npc, now, safe, pending, guards, writable, cooldown ?? CustomerOrderRejectCooldownRules.Empty);

    [Fact]
    public void Disabled_policy_is_rejected_without_touching_files_while_enabled_candidate_reads_empty_missing_state_without_creating_it()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "nested", "cooldown.json");
        try
        {
            Assert.Throws<ArgumentNullException>(() => new CustomerOrderRejectAdmissionFilePreflight(null!));
            var store = new CustomerOrderRejectCooldownFileStore(path, new FileSystemLedgerStorage()); var preflight = new CustomerOrderRejectAdmissionFilePreflight(store);
            var activeCallerClaim = CustomerOrderRejectCooldownRules.RecordRejectCallFailure(CustomerOrderRejectCooldownRules.Empty, 5, Now).Snapshot!;
            var disabled = preflight.Evaluate(new CustomerOrderRejectPolicy(), Ready(cooldown: activeCallerClaim)); Assert.Equal(CustomerOrderRejectAdmissionFileStatus.Rejected, disabled.Status); Assert.Equal("customer-order-reject-disabled", disabled.Reason); Assert.Null(disabled.ObservedSnapshot); Assert.False(Directory.Exists(dir));
            Assert.Equal(CustomerOrderRejectAdmissionFileStatus.Rejected, preflight.Evaluate(null, Ready()).Status); Assert.Equal("customer-order-reject-policy-missing", preflight.Evaluate(null, Ready()).Reason);
            Assert.Equal("customer-order-reject-not-explicitly-confirmed", preflight.Evaluate(new CustomerOrderRejectPolicy(true, false), Ready()).Reason); Assert.False(Directory.Exists(dir));
            Assert.Equal("customer-order-reject-evidence-missing", preflight.Evaluate(On, null).Reason); Assert.False(Directory.Exists(dir));
            var candidate = preflight.Evaluate(On, Ready(cooldown: activeCallerClaim)); Assert.Equal(CustomerOrderRejectAdmissionFileStatus.Candidate, candidate.Status); Assert.Equal("customer-order-reject-admission-further-checks-candidate", candidate.Reason); Assert.Empty(candidate.ObservedSnapshot!.Entries); Assert.True(PersistentLockReleasedProbe.IsReleased(path)); Assert.False(File.Exists(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Persisted_cooldown_overrides_caller_snapshot_for_the_same_npc_and_boundary_but_does_not_block_other_npcs_or_write()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "cooldown.json");
        try
        {
            var store = new CustomerOrderRejectCooldownFileStore(path, new FileSystemLedgerStorage()); var coordinator = new CustomerOrderRejectCooldownCoordinator(store); var preflight = new CustomerOrderRejectAdmissionFilePreflight(store);
            Assert.Equal(CustomerOrderRejectCooldownCoordinatorStatus.Applied, coordinator.RecordExplicitRejectCallFailure(5, Now).Status); var original = File.ReadAllText(path);
            var blocked = preflight.Evaluate(On, Ready(cooldown: CustomerOrderRejectCooldownRules.Empty)); Assert.Equal(CustomerOrderRejectAdmissionFileStatus.Rejected, blocked.Status); Assert.Equal("customer-order-reject-cooldown-active", blocked.Reason); Assert.Equal(Now + 600_000, Assert.Single(blocked.ObservedSnapshot!.Entries).BlockedUntilUnixMs); Assert.Equal(original, File.ReadAllText(path));
            var boundary = preflight.Evaluate(On, Ready(now: Now + 600_000, cooldown: blocked.ObservedSnapshot)); Assert.Equal(CustomerOrderRejectAdmissionFileStatus.Candidate, boundary.Status); Assert.Equal("customer-order-reject-admission-further-checks-candidate", boundary.Reason); Assert.Equal(Now + 600_000, Assert.Single(boundary.ObservedSnapshot!.Entries).BlockedUntilUnixMs);
            var otherNpc = preflight.Evaluate(On, Ready(npc: 6, cooldown: blocked.ObservedSnapshot)); Assert.Equal(CustomerOrderRejectAdmissionFileStatus.Candidate, otherNpc.Status); Assert.Single(otherNpc.ObservedSnapshot!.Entries); Assert.Equal(original, File.ReadAllText(path)); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Guard_failures_keep_pure_rejection_bad_or_busy_state_is_unavailable_and_read_only_file_is_only_caller_asserted_writable()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "cooldown.json");
        try
        {
            var store = new CustomerOrderRejectCooldownFileStore(path, new FileSystemLedgerStorage()); var coordinator = new CustomerOrderRejectCooldownCoordinator(store); var preflight = new CustomerOrderRejectAdmissionFilePreflight(store);
            Assert.Equal("customer-order-reject-arguments-invalid", preflight.Evaluate(On, Ready(npc: 0)).Reason); Assert.Equal("customer-order-reject-arguments-invalid", preflight.Evaluate(On, Ready(now: 0)).Reason);
            Assert.Equal("customer-order-reject-session-or-guard-blocks", preflight.Evaluate(On, Ready(guards: false)).Reason); Assert.Equal("customer-order-reject-safety-unconfirmed", preflight.Evaluate(On, Ready(safe: CustomerOrderTriState.Unknown)).Reason); Assert.Equal("customer-order-reject-pending-or-uncertain-blocks", preflight.Evaluate(On, Ready(pending: true)).Reason); Assert.Equal("customer-order-reject-cooldown-ledger-not-writable", preflight.Evaluate(On, Ready(writable: false)).Reason); Assert.False(File.Exists(path));
            Assert.Equal(CustomerOrderRejectCooldownCoordinatorStatus.Applied, coordinator.RecordExplicitRejectCallFailure(5, Now).Status); var original = File.ReadAllText(path);
            using (var lease = store.TryAcquireExclusiveLease(out var leaseError))
            {
                Assert.Null(leaseError); Assert.NotNull(lease); var busy = preflight.Evaluate(On, Ready()); Assert.Equal(CustomerOrderRejectAdmissionFileStatus.CooldownStateUnavailable, busy.Status); Assert.Equal("customer-order-cooldown-file-lock-busy", busy.Reason); Assert.Null(busy.ObservedSnapshot);
            }
            Assert.Equal(original, File.ReadAllText(path)); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
            File.SetAttributes(path, FileAttributes.ReadOnly);
            var readOnlyBlocked = preflight.Evaluate(On, Ready(now: Now + 700_000, writable: true)); Assert.Equal(CustomerOrderRejectAdmissionFileStatus.Rejected, readOnlyBlocked.Status); Assert.Equal("customer-order-reject-cooldown-file-readonly", readOnlyBlocked.Reason); Assert.Equal(Now + 600_000, Assert.Single(readOnlyBlocked.ObservedSnapshot!.Entries).BlockedUntilUnixMs); Assert.Equal(original, File.ReadAllText(path));
            var declaredNotWritable = preflight.Evaluate(On, Ready(now: Now + 700_000, writable: false)); Assert.Equal("customer-order-reject-cooldown-ledger-not-writable", declaredNotWritable.Reason); Assert.NotNull(declaredNotWritable.ObservedSnapshot);
            File.SetAttributes(path, FileAttributes.Normal);
            File.WriteAllText(path, "{\"version\":1,\"entries\":[null]}"); var corruptText = File.ReadAllText(path); var broken = preflight.Evaluate(On, Ready()); Assert.Equal(CustomerOrderRejectAdmissionFileStatus.CooldownStateUnavailable, broken.Status); Assert.Equal("customer-order-cooldown-schema-invalid", broken.Reason); Assert.Null(broken.ObservedSnapshot); Assert.Equal(corruptText, File.ReadAllText(path));
            Assert.Equal("customer-order-reject-disabled", preflight.Evaluate(new CustomerOrderRejectPolicy(), Ready()).Reason); Assert.Equal(corruptText, File.ReadAllText(path));
        }
        finally { if (File.Exists(path)) File.SetAttributes(path, FileAttributes.Normal); if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

}