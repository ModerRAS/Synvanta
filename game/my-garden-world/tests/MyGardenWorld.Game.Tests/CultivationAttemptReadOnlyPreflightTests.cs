using MyGardenWorld.Game.Cultivation;
using MyGardenWorld.Rules.Cultivation;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class CultivationAttemptReadOnlyPreflightTests
{
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "mygarden-cultivation-attempt-preflight-" + Guid.NewGuid().ToString("N"));
    private static CultivationStartEvidence ReadyStart() => new(701, CultivationFact.Yes, CultivationFact.Yes, CultivationFact.Yes, CultivationFact.Yes, 1_000_000, 0, 0, false, null);
    private static CultivationRecvEvidence ReadyRecv() => new(701, CultivationFact.Yes, CultivationFact.Yes, CultivationFact.Yes, 1_000_000, 0, false, null);

    [Fact]
    public void Missing_attempt_file_is_empty_and_caller_claims_are_ignored_without_creating_files()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "nested", "attempt.json");
        try
        {
            var store = new CultivationAttemptFileStore(path, new FileSystemLedgerStorage());
            var disabled = CultivationAttemptReadOnlyPreflight.EvaluateStart(new(), ReadyStart() with { AttemptsThisRound = 1, AttemptsToday = 3, PendingOrUnknownAttemptBlocks = true }, store);
            Assert.True(disabled.Evaluated); Assert.Null(disabled.Error); Assert.Equal(CultivationChainKind.Start, disabled.Chain); Assert.Equal(CultivationAttemptRules.Empty(CultivationChainKind.Start), disabled.State); Assert.False(disabled.Decision!.Eligible); Assert.Equal("cultivation-start-disabled", disabled.Decision.Reason);
            var enabled = CultivationAttemptReadOnlyPreflight.EvaluateStart(new(true), ReadyStart() with { AttemptsThisRound = 1, AttemptsToday = 3, PendingOrUnknownAttemptBlocks = true }, store); Assert.True(enabled.Decision!.Eligible); Assert.Equal("cultivation-start-further-checks-candidate", enabled.Decision.Reason);
            var recvDisabled = CultivationAttemptReadOnlyPreflight.EvaluateRecv(new(), ReadyRecv() with { AttemptsThisRound = 1, PendingOrUnknownAttemptBlocks = true }, store); Assert.True(recvDisabled.Evaluated); Assert.Equal("cultivation-recv-disabled", recvDisabled.Decision!.Reason);
            var recv = CultivationAttemptReadOnlyPreflight.EvaluateRecv(new(true), ReadyRecv() with { AttemptsThisRound = 1, PendingOrUnknownAttemptBlocks = true }, store); Assert.True(recv.Decision!.Eligible); Assert.Equal(CultivationChainKind.Recv, recv.State!.Kind); Assert.False(Directory.Exists(dir)); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Persisted_pending_counts_and_settlement_override_caller_claims_for_start_and_recv()
    {
        var dir = TempDir(); var startPath = Path.Combine(dir, "start.json"); var recvPath = Path.Combine(dir, "recv.json");
        try
        {
            var startStore = new CultivationAttemptFileStore(startPath, new FileSystemLedgerStorage()); var startCoord = new CultivationAttemptCoordinator(startStore);
            startCoord.Reserve(CultivationChainKind.Start, 701);
            var pending = CultivationAttemptReadOnlyPreflight.EvaluateStart(new(true), ReadyStart() with { AttemptsThisRound = 0, AttemptsToday = 0, PendingOrUnknownAttemptBlocks = false }, startStore); Assert.Equal("cultivation-start-pending-blocks", pending.Decision!.Reason); Assert.Equal(701, pending.State!.PendingFlowerId);
            startCoord.MarkInFlight(CultivationChainKind.Start); Assert.Equal("cultivation-start-pending-blocks", CultivationAttemptReadOnlyPreflight.EvaluateStart(new(true), ReadyStart(), startStore).Decision!.Reason);
            startCoord.Settle(CultivationChainKind.Start, CultivationAttemptOutcome.Confirmed);
            var confirmed = CultivationAttemptReadOnlyPreflight.EvaluateStart(new(true), ReadyStart() with { AttemptsThisRound = 0, AttemptsToday = 0, PendingOrUnknownAttemptBlocks = false }, startStore); Assert.Equal("cultivation-start-round-limit", confirmed.Decision!.Reason); Assert.Equal(CultivationAttemptPhase.Confirmed, confirmed.State!.Phase);
            startCoord.RollRound(CultivationChainKind.Start); var rolled = CultivationAttemptReadOnlyPreflight.EvaluateStart(new(true), ReadyStart() with { AttemptsToday = 0 }, startStore); Assert.True(rolled.Decision!.Eligible); Assert.Equal(1, rolled.State!.AttemptsToday); Assert.Equal(0, rolled.State.AttemptsThisRound);
            var recvStore = new CultivationAttemptFileStore(recvPath, new FileSystemLedgerStorage()); var recvCoord = new CultivationAttemptCoordinator(recvStore); recvCoord.Reserve(CultivationChainKind.Recv, 701); recvCoord.MarkInFlight(CultivationChainKind.Recv); recvCoord.Settle(CultivationChainKind.Recv, CultivationAttemptOutcome.Unknown);
            var recv = CultivationAttemptReadOnlyPreflight.EvaluateRecv(new(true), ReadyRecv() with { AttemptsThisRound = 0, PendingOrUnknownAttemptBlocks = false }, recvStore); Assert.Equal("cultivation-recv-pending-blocks", recv.Decision!.Reason); Assert.Equal(CultivationAttemptPhase.Unknown, recv.State!.Phase); Assert.Equal("cultivation-attempt-unresolved-prevents-roll", recvCoord.RollRound(CultivationChainKind.Recv).Reason);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Leased_variants_fail_closed_under_held_lease_then_evaluate_after_release()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "attempt.json");
        try
        {
            var store = new CultivationAttemptFileStore(path, new FileSystemLedgerStorage());
            using var lease = store.TryAcquireExclusiveLease(out var leaseError);
            Assert.NotNull(lease); Assert.Null(leaseError);
            var busyStart = CultivationAttemptReadOnlyPreflight.EvaluateStartUnderLease(new(true), ReadyStart(), store);
            Assert.False(busyStart.Evaluated); Assert.Equal("cultivation-attempt-lock-busy", busyStart.Error); Assert.Null(busyStart.Decision);
            var busyRecv = CultivationAttemptReadOnlyPreflight.EvaluateRecvUnderLease(new(true), ReadyRecv(), store);
            Assert.False(busyRecv.Evaluated); Assert.Equal("cultivation-attempt-lock-busy", busyRecv.Error);
            lease.Dispose();
            var released = CultivationAttemptReadOnlyPreflight.EvaluateStartUnderLease(new(true), ReadyStart(), store);
            Assert.True(released.Evaluated); Assert.Null(released.Error); Assert.True(released.Decision!.Eligible);
            Assert.True(CultivationAttemptReadOnlyPreflight.EvaluateRecvUnderLease(new(true), ReadyRecv(), store).Evaluated);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Invalid_store_kind_mismatch_or_missing_evidence_is_not_a_candidate_and_never_overwrites()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "attempt.json");
        try
        {
            Directory.CreateDirectory(dir); var corrupt = "{\"version\":1,\"kind\":0}"; File.WriteAllText(path, corrupt); var store = new CultivationAttemptFileStore(path, new FileSystemLedgerStorage());
            var bad = CultivationAttemptReadOnlyPreflight.EvaluateStart(new(true), ReadyStart(), store); Assert.False(bad.Evaluated); Assert.Equal("cultivation-attempt-schema-invalid", bad.Error); Assert.Null(bad.State); Assert.Null(bad.Decision); Assert.Equal(corrupt, File.ReadAllText(path));
            Assert.False(CultivationAttemptReadOnlyPreflight.EvaluateRecv(new(true), ReadyRecv(), store).Evaluated); Assert.Equal(corrupt, File.ReadAllText(path));
            File.Delete(path); var recvCoord = new CultivationAttemptCoordinator(store); recvCoord.Reserve(CultivationChainKind.Recv, 701);
            var mismatch = CultivationAttemptReadOnlyPreflight.EvaluateStart(new(true), ReadyStart(), store); Assert.False(mismatch.Evaluated); Assert.Equal("cultivation-attempt-kind-mismatch", mismatch.Error); Assert.Null(mismatch.State); Assert.Null(mismatch.Decision);
            var nullStore = CultivationAttemptReadOnlyPreflight.EvaluateRecv(new(true), ReadyRecv(), null); Assert.False(nullStore.Evaluated); Assert.Equal("cultivation-attempt-store-missing", nullStore.Error);
            var missingEvidence = CultivationAttemptReadOnlyPreflight.EvaluateRecv(new(true), null, store); Assert.True(missingEvidence.Evaluated); Assert.Equal("cultivation-recv-evidence-missing", missingEvidence.Decision!.Reason); Assert.Equal(701, missingEvidence.State!.PendingFlowerId); Assert.Equal(CultivationAttemptPhase.Pending, missingEvidence.State.Phase);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }
}
