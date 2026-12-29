using MyGardenWorld.Game.Cultivation;
using MyGardenWorld.Rules.Cultivation;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class CultivationCooldownReadOnlyPreflightTests
{
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "mygarden-cultivation-preflight-" + Guid.NewGuid().ToString("N"));
    private static CultivationStartEvidence ReadyStart() => new(601, CultivationFact.Yes, CultivationFact.Yes, CultivationFact.Yes, CultivationFact.Yes, 1_000_000, 0, 0, false, null);
    private static CultivationRecvEvidence ReadyRecv() => new(601, CultivationFact.Yes, CultivationFact.Yes, CultivationFact.Yes, 1_000_000, 0, false, null);

    [Fact]
    public void Missing_cooldown_file_is_empty_and_read_only_ignores_caller_claims_while_policy_remains_default_off()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "nested", "cooldowns.json");
        try
        {
            var store = new CultivationCooldownFileStore(path, new FileSystemLedgerStorage());
            var disabled = CultivationCooldownReadOnlyPreflight.EvaluateStart(new(), ReadyStart() with { FailureBlockedUntilUnixMs = 0 }, store);
            Assert.True(disabled.Evaluated); Assert.Null(disabled.Error); Assert.Equal(CultivationChainKind.Start, disabled.Chain); Assert.Null(disabled.EffectiveCooldown!.BlockedUntilUnixMs); Assert.False(disabled.Decision!.Eligible); Assert.Equal("cultivation-start-disabled", disabled.Decision.Reason);
            Assert.False(Directory.Exists(dir)); Assert.Equal(CultivationCooldownFileStatus.Missing, store.Read().Status);
            var enabled = CultivationCooldownReadOnlyPreflight.EvaluateStart(new(true), ReadyStart() with { FailureBlockedUntilUnixMs = 9_999_999 }, store); Assert.Equal("cultivation-start-further-checks-candidate", enabled.Decision!.Reason); Assert.True(enabled.Decision.Eligible); Assert.Null(enabled.EffectiveCooldown!.BlockedUntilUnixMs);
            var recvDisabled = CultivationCooldownReadOnlyPreflight.EvaluateRecv(new(), ReadyRecv() with { FailureBlockedUntilUnixMs = 9_999_999 }, store); Assert.True(recvDisabled.Evaluated); Assert.Equal("cultivation-recv-disabled", recvDisabled.Decision!.Reason);
            Assert.True(CultivationCooldownReadOnlyPreflight.EvaluateRecv(new(true), ReadyRecv() with { FailureBlockedUntilUnixMs = 100 }, store).Decision!.Eligible); Assert.False(Directory.Exists(dir)); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Persisted_future_cooldown_blocks_only_its_chain_and_expired_value_does_not_auto_clear()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "cooldowns.json");
        try
        {
            var store = new CultivationCooldownFileStore(path, new FileSystemLedgerStorage()); var coordinator = new CultivationCooldownCoordinator(store);
            Assert.Equal(CultivationCooldownCoordinatorStatus.Applied, coordinator.RecordBusinessRejection(CultivationChainKind.Start, 999_000).Status);
            var blocked = CultivationCooldownReadOnlyPreflight.EvaluateStart(new(true), ReadyStart() with { FailureBlockedUntilUnixMs = null }, store); Assert.True(blocked.Evaluated); Assert.Equal(2_799_000, blocked.EffectiveCooldown!.BlockedUntilUnixMs); Assert.Equal("cultivation-start-failure-cooldown", blocked.Decision!.Reason);
            var recv = CultivationCooldownReadOnlyPreflight.EvaluateRecv(new(true), ReadyRecv() with { FailureBlockedUntilUnixMs = 0 }, store); Assert.Null(recv.EffectiveCooldown!.BlockedUntilUnixMs); Assert.True(recv.Decision!.Eligible);
            var expired = CultivationCooldownReadOnlyPreflight.EvaluateStart(new(true), ReadyStart() with { NowUnixMs = 2_799_000 }, store); Assert.Equal(2_799_000, expired.EffectiveCooldown!.BlockedUntilUnixMs); Assert.True(expired.Decision!.Eligible); Assert.Equal(2_799_000, store.Read().Ledger!.Start.BlockedUntilUnixMs);
            Assert.Equal(CultivationCooldownCoordinatorStatus.Applied, coordinator.RecordAuthoritativeSuccess(CultivationChainKind.Start).Status); Assert.True(CultivationCooldownReadOnlyPreflight.EvaluateStart(new(true), ReadyStart(), store).Decision!.Eligible); Assert.Null(store.Read().Ledger!.Start.BlockedUntilUnixMs); Assert.Null(store.Read().Ledger!.Recv.BlockedUntilUnixMs);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Leased_variants_fail_closed_under_held_lease_then_evaluate_after_release()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "cooldowns.json");
        try
        {
            var store = new CultivationCooldownFileStore(path, new FileSystemLedgerStorage());
            using var lease = store.TryAcquireExclusiveLease(out var leaseError);
            Assert.NotNull(lease); Assert.Null(leaseError);
            var busyStart = CultivationCooldownReadOnlyPreflight.EvaluateStartUnderLease(new(true), ReadyStart(), store);
            Assert.False(busyStart.Evaluated); Assert.Equal("cultivation-cooldown-lock-busy", busyStart.Error); Assert.Null(busyStart.Decision);
            var busyRecv = CultivationCooldownReadOnlyPreflight.EvaluateRecvUnderLease(new(true), ReadyRecv(), store);
            Assert.False(busyRecv.Evaluated); Assert.Equal("cultivation-cooldown-lock-busy", busyRecv.Error);
            lease.Dispose();
            var released = CultivationCooldownReadOnlyPreflight.EvaluateStartUnderLease(new(true), ReadyStart(), store);
            Assert.True(released.Evaluated); Assert.Null(released.Error); Assert.True(released.Decision!.Eligible);
            Assert.True(CultivationCooldownReadOnlyPreflight.EvaluateRecvUnderLease(new(true), ReadyRecv(), store).Evaluated);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Invalid_file_or_missing_store_or_evidence_fails_closed_without_overwriting()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "cooldowns.json");
        try
        {
            Directory.CreateDirectory(dir); var corrupt = "{\"version\":1,\"startBlockedUntilUnixMs\":0,\"recvBlockedUntilUnixMs\":null}"; File.WriteAllText(path, corrupt);
            var store = new CultivationCooldownFileStore(path, new FileSystemLedgerStorage()); var broken = CultivationCooldownReadOnlyPreflight.EvaluateStart(new(true), ReadyStart(), store);
            Assert.False(broken.Evaluated); Assert.Equal("cultivation-cooldown-state-invalid", broken.Error); Assert.Equal(CultivationChainKind.Start, broken.Chain); Assert.Null(broken.EffectiveCooldown); Assert.Null(broken.Decision); Assert.Equal(corrupt, File.ReadAllText(path));
            var recvBroken = CultivationCooldownReadOnlyPreflight.EvaluateRecv(new(true), ReadyRecv(), store); Assert.False(recvBroken.Evaluated); Assert.Equal("cultivation-cooldown-state-invalid", recvBroken.Error); Assert.Equal(CultivationChainKind.Recv, recvBroken.Chain); Assert.Equal(corrupt, File.ReadAllText(path));
            var noStore = CultivationCooldownReadOnlyPreflight.EvaluateStart(new(true), ReadyStart(), null); Assert.False(noStore.Evaluated); Assert.Equal("cultivation-cooldown-store-missing", noStore.Error); Assert.Null(noStore.Decision);
            File.Delete(path); var missingEvidence = CultivationCooldownReadOnlyPreflight.EvaluateRecv(new(true), null, store); Assert.True(missingEvidence.Evaluated); Assert.Null(missingEvidence.EffectiveCooldown!.BlockedUntilUnixMs); Assert.Equal("cultivation-recv-evidence-missing", missingEvidence.Decision!.Reason); Assert.False(missingEvidence.Decision.Eligible); Assert.False(File.Exists(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }
}
