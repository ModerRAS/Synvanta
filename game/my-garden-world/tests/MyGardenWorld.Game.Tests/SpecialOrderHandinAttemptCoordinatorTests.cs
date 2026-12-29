using MyGardenWorld.Game.SpecialOrders;
using MyGardenWorld.Rules.SpecialOrders;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class SpecialOrderHandinAttemptCoordinatorTests
{
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "mygarden-handin-attempt-coordinator-" + Guid.NewGuid().ToString("N"));
    private static SpecialOrderFingerprint Fp(long npc = 1) => SpecialOrderStockFreezeRules.TryCreateFingerprint(npc, 2, 3, 1000, new long[] { 10, 20 })!;

    [Fact]
    public void Explicit_reserve_inflight_settle_and_resolve_unknown_persist_across_coordinators_without_automatic_retry_or_dispatch()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "nested", "attempts.json");
        try
        {
            var store = new SpecialOrderHandinAttemptFileStore(path, new FileSystemLedgerStorage()); var coord = new SpecialOrderHandinAttemptCoordinator(store);
            var initial = coord.Inspect(); Assert.Equal(SpecialOrderHandinAttemptCoordinatorStatus.Observed, initial.Status); Assert.Equal(SpecialOrderHandinAttemptLedger.Empty, initial.Ledger); Assert.False(File.Exists(path));
            var reserved = coord.Reserve(1, SpecialOrderKind.Satin, Fp()); Assert.Equal(SpecialOrderHandinAttemptCoordinatorStatus.Applied, reserved.Status); Assert.Equal("special-handin-attempt-reserved-in-memory", reserved.Reason); Assert.Equal(SpecialOrderHandinAttemptPhase.Pending, reserved.Ledger!.Entries.Single().Phase);
            var restarted = new SpecialOrderHandinAttemptCoordinator(new SpecialOrderHandinAttemptFileStore(path, new FileSystemLedgerStorage())); Assert.Equal(reserved.Ledger, restarted.Inspect().Ledger);
            var blocked = restarted.Reserve(2, SpecialOrderKind.Decorate, Fp(npc: 9)); Assert.Equal(SpecialOrderHandinAttemptCoordinatorStatus.Rejected, blocked.Status); Assert.Equal("special-handin-attempt-unresolved-blocks", blocked.Reason); Assert.Equal(reserved.Ledger, blocked.Ledger); Assert.Equal(reserved.Ledger, store.Read().Ledger);
            var inFlight = restarted.MarkInFlight(1); Assert.Equal(SpecialOrderHandinAttemptCoordinatorStatus.Applied, inFlight.Status); Assert.Equal("special-handin-attempt-inflight", inFlight.Reason); Assert.Equal(SpecialOrderHandinAttemptPhase.InFlight, inFlight.Ledger!.Entries.Single().Phase);
            var settleTwice = restarted.SettleInFlight(1, SpecialOrderHandinOutcome.Confirmed); Assert.Equal(SpecialOrderHandinAttemptCoordinatorStatus.Applied, settleTwice.Status); Assert.Equal("special-handin-attempt-confirmed", settleTwice.Reason); Assert.Equal(SpecialOrderHandinAttemptPhase.Confirmed, settleTwice.Ledger!.Entries.Single().Phase);
            var staleMark = restarted.MarkInFlight(1); Assert.Equal(SpecialOrderHandinAttemptCoordinatorStatus.Rejected, staleMark.Status); Assert.Equal("special-handin-attempt-not-pending", staleMark.Reason); Assert.Equal(settleTwice.Ledger, staleMark.Ledger);
            Assert.Equal("special-handin-attempt-order-already-recorded", restarted.Reserve(2, SpecialOrderKind.Satin, Fp()).Reason); Assert.Equal(settleTwice.Ledger, restarted.Inspect().Ledger);
            var second = restarted.Reserve(4, SpecialOrderKind.Decorate, Fp(npc: 9)); Assert.Equal(SpecialOrderHandinAttemptCoordinatorStatus.Applied, second.Status);
            var secondInFlight = restarted.MarkInFlight(4); Assert.Equal(SpecialOrderHandinAttemptCoordinatorStatus.Applied, secondInFlight.Status);
            var unknown = restarted.SettleInFlight(4, SpecialOrderHandinOutcome.Unknown); Assert.Equal(SpecialOrderHandinAttemptCoordinatorStatus.Applied, unknown.Status); Assert.Equal("special-handin-attempt-unknown", unknown.Reason); Assert.Equal(SpecialOrderHandinAttemptPhase.Unknown, unknown.Ledger!.Entries.Last().Phase); Assert.Equal(SpecialOrderHandinAttemptPhase.Confirmed, unknown.Ledger.Entries.First().Phase);
            Assert.Equal("special-handin-attempt-unresolved-blocks", restarted.Reserve(6, SpecialOrderKind.Satin, Fp(npc: 77)).Reason); Assert.Equal(unknown.Ledger, store.Read().Ledger);
            var resolved = restarted.ResolveUnknown(4, SpecialOrderHandinOutcome.BusinessRejected); Assert.Equal(SpecialOrderHandinAttemptCoordinatorStatus.Applied, resolved.Status); Assert.Equal("special-handin-attempt-unknown-resolved-business-rejected", resolved.Reason); Assert.Equal(SpecialOrderHandinAttemptPhase.BusinessRejected, resolved.Ledger!.Entries.Last().Phase); Assert.Equal(resolved.Ledger, new SpecialOrderHandinAttemptCoordinator(new SpecialOrderHandinAttemptFileStore(path, new FileSystemLedgerStorage())).Inspect().Ledger);
            Assert.Equal("special-handin-attempt-not-unknown", restarted.ResolveUnknown(4, SpecialOrderHandinOutcome.Confirmed).Reason); Assert.Equal("special-handin-attempt-order-already-recorded", restarted.Reserve(5, SpecialOrderKind.Decorate, Fp(npc: 9)).Reason); Assert.Equal(resolved.Ledger, store.Read().Ledger);
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp")); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Invalid_inputs_and_corrupt_or_missing_store_state_are_rejected_or_unavailable_without_mutating_files()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "attempts.json");
        try
        {
            Assert.Throws<ArgumentNullException>(() => new SpecialOrderHandinAttemptCoordinator(null!));
            var store = new SpecialOrderHandinAttemptFileStore(path, new FileSystemLedgerStorage()); var coord = new SpecialOrderHandinAttemptCoordinator(store);
            var badId = coord.Reserve(0, SpecialOrderKind.Satin, Fp()); Assert.Equal(SpecialOrderHandinAttemptCoordinatorStatus.Rejected, badId.Status); Assert.Equal("special-handin-attempt-id-invalid", badId.Reason); Assert.Empty(badId.Ledger!.Entries); Assert.False(File.Exists(path));
            Assert.Equal("special-handin-attempt-kind-invalid", coord.Reserve(1, (SpecialOrderKind)9, Fp()).Reason); Assert.Equal("special-handin-attempt-fingerprint-invalid", coord.Reserve(1, SpecialOrderKind.Satin, null!).Reason);
            Assert.Equal("special-handin-attempt-not-found", coord.MarkInFlight(1).Reason); Assert.Equal("special-handin-attempt-not-found", coord.SettleInFlight(1, SpecialOrderHandinOutcome.Confirmed).Reason); Assert.Equal("special-handin-attempt-not-found", coord.ResolveUnknown(1, SpecialOrderHandinOutcome.Confirmed).Reason); Assert.False(File.Exists(path));
            Directory.CreateDirectory(dir); const string corrupt = "{\"version\":1,\"entries\":[null]}"; File.WriteAllText(path, corrupt);
            foreach (var r in new[] { coord.Inspect(), coord.Reserve(1, SpecialOrderKind.Satin, Fp()), coord.MarkInFlight(1), coord.SettleInFlight(1, SpecialOrderHandinOutcome.Confirmed), coord.ResolveUnknown(1, SpecialOrderHandinOutcome.Confirmed) })
            { Assert.Equal(SpecialOrderHandinAttemptCoordinatorStatus.Unavailable, r.Status); Assert.Equal("special-handin-attempt-schema-invalid", r.Reason); Assert.Null(r.Ledger); }
            Assert.Equal(corrupt, File.ReadAllText(path)); Assert.Empty(Directory.GetFiles(dir, "*.tmp")); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
            File.WriteAllText(path, ""); Assert.Equal(SpecialOrderHandinAttemptCoordinatorStatus.Unavailable, coord.Inspect().Status); Assert.Equal("special-handin-attempt-json-empty", coord.Inspect().Reason);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Held_lease_blocks_coordinator_and_read_only_persisted_state_reports_write_failure_without_phase_change()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "nested", "attempts.json");
        try
        {
            var store = new SpecialOrderHandinAttemptFileStore(path, new FileSystemLedgerStorage()); var coord = new SpecialOrderHandinAttemptCoordinator(store);
            var reserved = coord.Reserve(1, SpecialOrderKind.Satin, Fp()); Assert.Equal(SpecialOrderHandinAttemptCoordinatorStatus.Applied, reserved.Status);
            using (var held = store.TryAcquireExclusiveLease(out var leaseError))
            {
                Assert.Null(leaseError); Assert.NotNull(held);
                foreach (var r in new[] { coord.Inspect(), coord.MarkInFlight(1), coord.Reserve(2, SpecialOrderKind.Decorate, Fp(npc: 9)) }) { Assert.Equal(SpecialOrderHandinAttemptCoordinatorStatus.Unavailable, r.Status); Assert.Equal("special-handin-attempt-file-lock-busy", r.Reason); Assert.Null(r.Ledger); }
            }
            Assert.True(PersistentLockReleasedProbe.IsReleased(path)); Assert.Equal(reserved.Ledger, coord.Inspect().Ledger);
            File.SetAttributes(path, FileAttributes.ReadOnly);
            var failed = coord.MarkInFlight(1); Assert.Equal(SpecialOrderHandinAttemptCoordinatorStatus.PersistenceFailed, failed.Status); Assert.Equal("special-handin-attempt-persist-failed", failed.Reason); Assert.Null(failed.Ledger);
            Assert.Equal(SpecialOrderHandinAttemptPhase.Pending, coord.Inspect().Ledger!.Entries.Single().Phase); Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp")); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
            File.SetAttributes(path, FileAttributes.Normal); Assert.Equal(SpecialOrderHandinAttemptCoordinatorStatus.Applied, coord.MarkInFlight(1).Status);
        }
        finally { if (File.Exists(path)) File.SetAttributes(path, FileAttributes.Normal); if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }
}