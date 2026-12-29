using MyGardenWorld.Game.Cultivation;
using MyGardenWorld.Rules.Cultivation;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class CultivationComposedReadOnlyPreflightTests
{
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "mygarden-cultivation-composed-preflight-" + Guid.NewGuid().ToString("N"));
    private static CultivationStartEvidence ReadyStart() => new(801, CultivationFact.Yes, CultivationFact.Yes, CultivationFact.Yes, CultivationFact.Yes, 1_000_000, 0, 0, false, null);
    private static CultivationRecvEvidence ReadyRecv() => new(801, CultivationFact.Yes, CultivationFact.Yes, CultivationFact.Yes, 1_000_000, 0, false, null);

    [Fact]
    public void Both_missing_files_are_empty_and_caller_claims_cannot_enable_default_or_alter_persisted_facts()
    {
        var dir = TempDir(); var attemptPath = Path.Combine(dir, "attempt.json"); var cooldownPath = Path.Combine(dir, "cooldowns.json");
        try
        {
            var attemptStore = new CultivationAttemptFileStore(attemptPath, new FileSystemLedgerStorage()); var cooldownStore = new CultivationCooldownFileStore(cooldownPath, new FileSystemLedgerStorage());
            var disabled = CultivationComposedReadOnlyPreflight.EvaluateStart(new(), ReadyStart() with { AttemptsThisRound = 1, AttemptsToday = 3, PendingOrUnknownAttemptBlocks = true, FailureBlockedUntilUnixMs = 9_999_999 }, attemptStore, cooldownStore);
            Assert.True(disabled.Evaluated); Assert.Null(disabled.Error); Assert.Equal(CultivationChainKind.Start, disabled.Chain); Assert.Equal(CultivationAttemptRules.Empty(CultivationChainKind.Start), disabled.AttemptState); Assert.Null(disabled.EffectiveCooldown!.BlockedUntilUnixMs); Assert.False(disabled.Decision!.Eligible); Assert.Equal("cultivation-start-disabled", disabled.Decision.Reason);
            var enabled = CultivationComposedReadOnlyPreflight.EvaluateStart(new(true), ReadyStart() with { AttemptsThisRound = 1, AttemptsToday = 3, PendingOrUnknownAttemptBlocks = true, FailureBlockedUntilUnixMs = 0 }, attemptStore, cooldownStore); Assert.Equal("cultivation-start-further-checks-candidate", enabled.Decision!.Reason); Assert.True(enabled.Decision.Eligible);
            var recv = CultivationComposedReadOnlyPreflight.EvaluateRecv(new(true), ReadyRecv() with { AttemptsThisRound = 1, PendingOrUnknownAttemptBlocks = true, FailureBlockedUntilUnixMs = -1 }, attemptStore, cooldownStore); Assert.True(recv.Evaluated); Assert.True(recv.Decision!.Eligible); Assert.Equal(CultivationAttemptRules.Empty(CultivationChainKind.Recv), recv.AttemptState); Assert.False(Directory.Exists(dir));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Persisted_cooldown_and_attempt_counts_compose_per_chain_without_writing_or_cross_chain_blocking()
    {
        var dir = TempDir(); var attemptPath = Path.Combine(dir, "attempt.json"); var cooldownPath = Path.Combine(dir, "cooldowns.json");
        try
        {
            var attemptStore = new CultivationAttemptFileStore(attemptPath, new FileSystemLedgerStorage()); var cooldownStore = new CultivationCooldownFileStore(cooldownPath, new FileSystemLedgerStorage());
            new CultivationCooldownCoordinator(cooldownStore).RecordBusinessRejection(CultivationChainKind.Start, 999_000);
            var blocked = CultivationComposedReadOnlyPreflight.EvaluateStart(new(true), ReadyStart() with { FailureBlockedUntilUnixMs = null }, attemptStore, cooldownStore); Assert.Equal(2_799_000, blocked.EffectiveCooldown!.BlockedUntilUnixMs); Assert.Equal("cultivation-start-failure-cooldown", blocked.Decision!.Reason); Assert.False(blocked.Decision.Eligible);
            var recv = CultivationComposedReadOnlyPreflight.EvaluateRecv(new(true), ReadyRecv() with { FailureBlockedUntilUnixMs = 9_999_999 }, attemptStore, cooldownStore); Assert.True(recv.Decision!.Eligible); Assert.Null(recv.EffectiveCooldown!.BlockedUntilUnixMs); Assert.False(File.Exists(attemptPath));
            var attemptCoord = new CultivationAttemptCoordinator(attemptStore); attemptCoord.Reserve(CultivationChainKind.Start, 801); attemptCoord.MarkInFlight(CultivationChainKind.Start); attemptCoord.Settle(CultivationChainKind.Start, CultivationAttemptOutcome.Confirmed);
            var blockedByRound = CultivationComposedReadOnlyPreflight.EvaluateStart(new(true), ReadyStart() with { NowUnixMs = 2_800_000, FailureBlockedUntilUnixMs = null, AttemptsThisRound = 0, AttemptsToday = 0 }, attemptStore, cooldownStore); Assert.Equal("cultivation-start-round-limit", blockedByRound.Decision!.Reason); Assert.Equal(2_799_000, blockedByRound.EffectiveCooldown!.BlockedUntilUnixMs); Assert.Equal(CultivationAttemptPhase.Confirmed, blockedByRound.AttemptState!.Phase);
            attemptCoord.RollRound(CultivationChainKind.Start); var afterRoll = CultivationComposedReadOnlyPreflight.EvaluateStart(new(true), ReadyStart() with { NowUnixMs = 2_800_000, AttemptsToday = 0 }, attemptStore, cooldownStore); Assert.True(afterRoll.Decision!.Eligible); Assert.Equal(1, afterRoll.AttemptState!.AttemptsToday); Assert.Equal(0, afterRoll.AttemptState.AttemptsThisRound); Assert.True(PersistentLockReleasedProbe.IsReleased(cooldownPath)); Assert.True(PersistentLockReleasedProbe.IsReleased(attemptPath));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Invalid_cooldown_stops_before_attempt_read_and_invalid_or_mismatched_attempt_fails_closed_without_overwrite()
    {
        var dir = TempDir(); var attemptPath = Path.Combine(dir, "attempt.json"); var cooldownPath = Path.Combine(dir, "cooldowns.json");
        try
        {
            var attemptStore = new CultivationAttemptFileStore(attemptPath, new FileSystemLedgerStorage()); var cooldownStore = new CultivationCooldownFileStore(cooldownPath, new FileSystemLedgerStorage());
            Directory.CreateDirectory(dir); File.WriteAllText(cooldownPath, "{\"version\":1,\"startBlockedUntilUnixMs\":0,\"recvBlockedUntilUnixMs\":null}");
            var badCooldown = CultivationComposedReadOnlyPreflight.EvaluateStart(new(true), ReadyStart(), attemptStore, cooldownStore); Assert.False(badCooldown.Evaluated); Assert.Equal("cultivation-cooldown-state-invalid", badCooldown.Error); Assert.Null(badCooldown.Decision); Assert.Null(badCooldown.AttemptState); Assert.Null(badCooldown.EffectiveCooldown); Assert.False(File.Exists(attemptPath));
            File.Delete(cooldownPath); File.WriteAllText(attemptPath, "{\"version\":1,\"kind\":0}");
            var badAttempt = CultivationComposedReadOnlyPreflight.EvaluateStart(new(true), ReadyStart(), attemptStore, cooldownStore); Assert.False(badAttempt.Evaluated); Assert.Equal("cultivation-attempt-schema-invalid", badAttempt.Error); Assert.Null(badAttempt.Decision); Assert.NotNull(badAttempt.EffectiveCooldown); Assert.Equal("{\"version\":1,\"kind\":0}", File.ReadAllText(attemptPath));
            File.Delete(attemptPath); new CultivationAttemptCoordinator(attemptStore).Reserve(CultivationChainKind.Recv, 801);
            var mismatch = CultivationComposedReadOnlyPreflight.EvaluateStart(new(true), ReadyStart(), attemptStore, cooldownStore); Assert.False(mismatch.Evaluated); Assert.Equal("cultivation-attempt-kind-mismatch", mismatch.Error); Assert.Null(mismatch.AttemptState); Assert.Null(mismatch.Decision);
            var noTry = CultivationComposedReadOnlyPreflight.EvaluateRecv(new(true), ReadyRecv(), null, cooldownStore); Assert.False(noTry.Evaluated); Assert.Equal("cultivation-attempt-store-missing", noTry.Error);
            var noCooldown = CultivationComposedReadOnlyPreflight.EvaluateRecv(new(true), ReadyRecv(), attemptStore, null); Assert.False(noCooldown.Evaluated); Assert.Equal("cultivation-cooldown-store-missing", noCooldown.Error); Assert.Null(noCooldown.AttemptState);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void UnderLease_missing_files_evaluate_and_busy_leases_fail_closed()
    {
        var dir = TempDir(); var attemptPath = Path.Combine(dir, "attempt.json"); var cooldownPath = Path.Combine(dir, "cooldowns.json");
        try
        {
            var attemptStore = new CultivationAttemptFileStore(attemptPath, new FileSystemLedgerStorage()); var cooldownStore = new CultivationCooldownFileStore(cooldownPath, new FileSystemLedgerStorage());
            var enabled = CultivationComposedReadOnlyPreflight.EvaluateStartUnderLease(new(true), ReadyStart(), attemptStore, cooldownStore);
            Assert.True(enabled.Evaluated); Assert.Null(enabled.Error); Assert.True(enabled.Decision!.Eligible); Assert.Equal(CultivationAttemptRules.Empty(CultivationChainKind.Start), enabled.AttemptState);
            using var cooldownLease = cooldownStore.TryAcquireExclusiveLease(out var _); Assert.NotNull(cooldownLease);
            var busyCooldown = CultivationComposedReadOnlyPreflight.EvaluateStartUnderLease(new(true), ReadyStart(), attemptStore, cooldownStore);
            Assert.False(busyCooldown.Evaluated); Assert.Equal("cultivation-cooldown-lock-busy", busyCooldown.Error); Assert.Null(busyCooldown.Decision);
            cooldownLease.Dispose();
            using var attemptLease = attemptStore.TryAcquireExclusiveLease(out var _); Assert.NotNull(attemptLease);
            var busyAttempt = CultivationComposedReadOnlyPreflight.EvaluateStartUnderLease(new(true), ReadyStart(), attemptStore, cooldownStore);
            Assert.False(busyAttempt.Evaluated); Assert.Equal("cultivation-attempt-lock-busy", busyAttempt.Error);
            attemptLease.Dispose();
            var ok = CultivationComposedReadOnlyPreflight.EvaluateStartUnderLease(new(true), ReadyStart(), attemptStore, cooldownStore); Assert.True(ok.Evaluated); Assert.True(ok.Decision!.Eligible);
            var recv = CultivationComposedReadOnlyPreflight.EvaluateRecvUnderLease(new(true), ReadyRecv(), attemptStore, cooldownStore); Assert.True(recv.Evaluated); Assert.True(recv.Decision!.Eligible);
            Assert.True(PersistentLockReleasedProbe.IsReleased(cooldownPath)); Assert.True(PersistentLockReleasedProbe.IsReleased(attemptPath));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void UnderLease_persisted_cooldown_and_attempt_counts_compose()
    {
        var dir = TempDir(); var attemptPath = Path.Combine(dir, "attempt.json"); var cooldownPath = Path.Combine(dir, "cooldowns.json");
        try
        {
            var attemptStore = new CultivationAttemptFileStore(attemptPath, new FileSystemLedgerStorage()); var cooldownStore = new CultivationCooldownFileStore(cooldownPath, new FileSystemLedgerStorage());
            new CultivationCooldownCoordinator(cooldownStore).RecordBusinessRejection(CultivationChainKind.Start, 999_000);
            var blocked = CultivationComposedReadOnlyPreflight.EvaluateStartUnderLease(new(true), ReadyStart() with { FailureBlockedUntilUnixMs = null }, attemptStore, cooldownStore);
            Assert.Equal(2_799_000, blocked.EffectiveCooldown!.BlockedUntilUnixMs); Assert.Equal("cultivation-start-failure-cooldown", blocked.Decision!.Reason); Assert.False(blocked.Decision.Eligible);
            var attemptCoord = new CultivationAttemptCoordinator(attemptStore); attemptCoord.Reserve(CultivationChainKind.Start, 801); attemptCoord.MarkInFlight(CultivationChainKind.Start); attemptCoord.Settle(CultivationChainKind.Start, CultivationAttemptOutcome.Confirmed);
            var blockedByRound = CultivationComposedReadOnlyPreflight.EvaluateStartUnderLease(new(true), ReadyStart() with { NowUnixMs = 2_800_000, FailureBlockedUntilUnixMs = null, AttemptsThisRound = 0, AttemptsToday = 0 }, attemptStore, cooldownStore);
            Assert.Equal("cultivation-start-round-limit", blockedByRound.Decision!.Reason); Assert.Equal(2_799_000, blockedByRound.EffectiveCooldown!.BlockedUntilUnixMs); Assert.Equal(CultivationAttemptPhase.Confirmed, blockedByRound.AttemptState!.Phase);
            attemptCoord.RollRound(CultivationChainKind.Start);
            var afterRoll = CultivationComposedReadOnlyPreflight.EvaluateStartUnderLease(new(true), ReadyStart() with { NowUnixMs = 2_800_000, AttemptsToday = 0 }, attemptStore, cooldownStore);
            Assert.True(afterRoll.Decision!.Eligible); Assert.Equal(1, afterRoll.AttemptState!.AttemptsToday); Assert.Equal(0, afterRoll.AttemptState.AttemptsThisRound);
            Assert.True(PersistentLockReleasedProbe.IsReleased(cooldownPath)); Assert.True(PersistentLockReleasedProbe.IsReleased(attemptPath));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }
}
