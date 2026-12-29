using System.Collections.Immutable;
using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Rules.CyclicStory;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class CyclicNoteRewardClaimArgumentTests
{
    private static readonly CyclicNoteRewardPolicy On = new(true);
    private static readonly string Period = " note day ";
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "mygarden-cyclic-note-claim-argument-" + Guid.NewGuid().ToString("N"));
    private static CyclicNoteTaskSlot S(long id, CyclicNoteFact claimed = CyclicNoteFact.No, CyclicNoteFact done = CyclicNoteFact.Yes, CyclicNoteFact ready = CyclicNoteFact.Yes) => new(id, done, ready, claimed);
    private static CyclicNoteRewardReadModel Model(params CyclicNoteTaskSlot[] slots) => new(true, 4002, 2, 99, true, true, true, true, true, slots.ToImmutableArray());
    private static CyclicNoteRewardReadModel Before() => Model(S(11), S(22, done: CyclicNoteFact.No), S(33));
    private static CyclicNoteRewardReadModel After() => Model(S(11, claimed: CyclicNoteFact.Yes), S(22, done: CyclicNoteFact.No), S(33));
    private static CyclicNoteRewardClaimRequest ExpectedRequest() => new(7, 99, 11, Period);
    private static CyclicNoteAttemptCoordinator Seed(CyclicNoteAttemptFileStore store, bool inFlight, out CyclicNoteAttemptLedger ledger)
    {
        var coordinator = new CyclicNoteAttemptCoordinator(store); var admitted = coordinator.AdmitAndReserveFirst(7, On, Before(), Period); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, admitted.Status); ledger = Assert.IsType<CyclicNoteAttemptLedger>(admitted.Ledger);
        if (inFlight) { var started = coordinator.MarkInFlightIfStillEligible(7, On, Before(), Period); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, started.Status); ledger = Assert.IsType<CyclicNoteAttemptLedger>(started.Ledger); }
        return coordinator;
    }
    private static void AssertNoFields(CyclicNoteRewardClaimArgumentResult result) { Assert.Null(result.InterfaceName); Assert.Null(result.ArgumentJson); Assert.Null(result.Request); }

    [Fact]
    public void Eligible_real_inflight_produces_exact_documented_interface_and_argument_repeatably_without_writing_or_signing()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "attempts.json"); Directory.CreateDirectory(dir);
        try
        {
            var store = new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = Seed(store, inFlight: true, out var inFlight); var original = File.ReadAllText(path);
            var ready = coordinator.PrepareRewardClaimArgument(7, On, Before(), Period); Assert.Equal(CyclicNoteRewardClaimWireStatus.Ready, ready.Status); Assert.Equal("cyclic-note-claim-wire-argument-ready", ready.Reason); Assert.Equal("gs.actCyclicNote.recvTaskRwd", ready.InterfaceName); Assert.Equal("{\"batchId\":99,\"taskId\":11}", ready.ArgumentJson); Assert.Equal(ExpectedRequest(), ready.Request); Assert.Equal(inFlight, ready.Ledger);
            Assert.Equal(original, File.ReadAllText(path)); var again = new CyclicNoteAttemptCoordinator(new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage())).PrepareRewardClaimArgument(7, On, Before(), Period); Assert.Equal(ready, again); Assert.Equal(CyclicNoteAttemptPhase.InFlight, Assert.Single(coordinator.Inspect().Ledger!.Entries).Phase); Assert.Equal(original, File.ReadAllText(path));
            Assert.Equal("attempts.json", Path.GetFileName(Assert.Single(Directory.GetFiles(dir), f => !f.EndsWith(".lock", StringComparison.Ordinal)))); Assert.True(PersistentLockReleasedProbe.IsReleased(path)); Assert.DoesNotContain("sign", ready.ArgumentJson, StringComparison.OrdinalIgnoreCase); Assert.DoesNotContain("token", ready.ArgumentJson, StringComparison.OrdinalIgnoreCase); Assert.DoesNotContain("attemptId", ready.ArgumentJson, StringComparison.OrdinalIgnoreCase); Assert.DoesNotContain("periodKey", ready.ArgumentJson, StringComparison.OrdinalIgnoreCase);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Disabled_null_stale_missing_pending_busy_or_corrupt_reads_never_expose_an_interface_or_argument_and_keep_real_inflight()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "attempts.json"); Directory.CreateDirectory(dir);
        try
        {
            var store = new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = Seed(store, inFlight: true, out var inFlight); var original = File.ReadAllText(path);
            var checks = new (CyclicNoteRewardClaimArgumentResult Result, string Reason)[]
            {
                (coordinator.PrepareRewardClaimArgument(7, new(false), Before(), Period), "cyclic-note-reward-disabled"),
                (coordinator.PrepareRewardClaimArgument(7, null, Before(), Period), "cyclic-note-reward-policy-missing"),
                (coordinator.PrepareRewardClaimArgument(7, On, null, Period), "cyclic-note-reward-model-missing"),
                (coordinator.PrepareRewardClaimArgument(7, On, Before() with { Phase = 1 }, Period), "cyclic-note-phase-not-active"),
                (coordinator.PrepareRewardClaimArgument(7, On, Before() with { RecvMapReadable = false }, Period), "cyclic-note-recv-map-unreadable"),
                (coordinator.PrepareRewardClaimArgument(7, On, Before(), "\t"), "cyclic-note-admission-period-invalid"),
                (coordinator.PrepareRewardClaimArgument(7, On, Before() with { BatchId = 100 }, Period), "cyclic-note-dispatch-target-mismatch"),
                (coordinator.PrepareRewardClaimArgument(7, On, Before(), "other-day"), "cyclic-note-dispatch-target-mismatch"),
                (coordinator.PrepareRewardClaimArgument(7, On, After(), Period), "cyclic-note-dispatch-target-not-claimable"),
                (coordinator.PrepareRewardClaimArgument(8, On, Before(), Period), "cyclic-note-claim-request-attempt-not-found"),
            };
            foreach (var check in checks) { Assert.Equal(CyclicNoteRewardClaimWireStatus.Rejected, check.Result.Status); Assert.Equal(check.Reason, check.Result.Reason); AssertNoFields(check.Result); Assert.Equal(inFlight, check.Result.Ledger); }
            Assert.Equal(original, File.ReadAllText(path)); Assert.Equal(inFlight, coordinator.Inspect().Ledger);
            var lease = store.TryAcquireExclusiveLease(out var leaseError); Assert.NotNull(lease); Assert.Null(leaseError);
            var busy = coordinator.PrepareRewardClaimArgument(7, On, Before(), Period); Assert.Equal(CyclicNoteRewardClaimWireStatus.Unavailable, busy.Status); Assert.Equal("cyclic-note-attempt-file-lock-busy", busy.Reason); AssertNoFields(busy); Assert.Null(busy.Ledger); Assert.Equal(original, File.ReadAllText(path));
            lease!.Dispose(); Assert.Equal(inFlight, coordinator.Inspect().Ledger);
            var missingPath = Path.Combine(dir, "missing.json"); var missing = new CyclicNoteAttemptCoordinator(new CyclicNoteAttemptFileStore(missingPath, new FileSystemLedgerStorage())).PrepareRewardClaimArgument(7, On, Before(), Period); Assert.Equal(CyclicNoteRewardClaimWireStatus.Rejected, missing.Status); Assert.Equal("cyclic-note-claim-request-attempt-not-found", missing.Reason); AssertNoFields(missing); Assert.Equal(CyclicNoteAttemptLedger.Empty, missing.Ledger); Assert.False(File.Exists(missingPath));
            var pendingPath = Path.Combine(dir, "pending.json"); var pendingCoordinator = Seed(new CyclicNoteAttemptFileStore(pendingPath, new FileSystemLedgerStorage()), inFlight: false, out var pending); var pendingBytes = File.ReadAllText(pendingPath);
            var refused = pendingCoordinator.PrepareRewardClaimArgument(7, On, Before(), Period); Assert.Equal(CyclicNoteRewardClaimWireStatus.Rejected, refused.Status); Assert.Equal("cyclic-note-claim-request-attempt-not-inflight", refused.Reason); AssertNoFields(refused); Assert.Equal(pending, refused.Ledger); Assert.Equal(pendingBytes, File.ReadAllText(pendingPath));
            var brokenPath = Path.Combine(dir, "broken.json"); const string corrupt = "{\"version\":1,\"entries\":[null]}"; File.WriteAllText(brokenPath, corrupt);
            var broken = new CyclicNoteAttemptCoordinator(new CyclicNoteAttemptFileStore(brokenPath, new FileSystemLedgerStorage())).PrepareRewardClaimArgument(7, On, Before(), Period); Assert.Equal(CyclicNoteRewardClaimWireStatus.Unavailable, broken.Status); Assert.Equal("cyclic-note-attempt-schema-invalid", broken.Reason); AssertNoFields(broken); Assert.Null(broken.Ledger); Assert.Equal(corrupt, File.ReadAllText(brokenPath)); Assert.True(PersistentLockReleasedProbe.IsReleased(brokenPath)); Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Readonly_file_can_be_read_for_wire_view_but_view_alone_cannot_confirm_or_replace_evidence_write_and_terminal_yields_no_argument()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "attempts.json"); Directory.CreateDirectory(dir);
        try
        {
            var store = new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = Seed(store, inFlight: true, out var inFlight); var original = File.ReadAllText(path);
            File.SetAttributes(path, FileAttributes.ReadOnly);
            try
            {
                var ready = coordinator.PrepareRewardClaimArgument(7, On, Before(), Period); Assert.Equal(CyclicNoteRewardClaimWireStatus.Ready, ready.Status); Assert.Equal("{\"batchId\":99,\"taskId\":11}", ready.ArgumentJson); Assert.Equal(inFlight, ready.Ledger); Assert.Equal(original, File.ReadAllText(path));
                var failed = coordinator.ConfirmInFlightFromEvidence(7, Before(), After(), true, true); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.PersistenceFailed, failed.Status); Assert.Equal("cyclic-note-attempt-persist-failed", failed.Reason); Assert.Null(failed.Ledger); Assert.Equal(original, File.ReadAllText(path));
            }
            finally { File.SetAttributes(path, FileAttributes.Normal); }
            Assert.Equal(CyclicNoteAttemptPhase.InFlight, Assert.Single(store.Read().Ledger!.Entries).Phase);
            var confirmed = coordinator.ConfirmInFlightFromEvidence(7, Before(), After(), true, true); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, confirmed.Status); Assert.Equal(CyclicNoteAttemptPhase.Confirmed, Assert.Single(confirmed.Ledger!.Entries).Phase);
            var terminal = coordinator.PrepareRewardClaimArgument(7, On, Before(), Period); Assert.Equal(CyclicNoteRewardClaimWireStatus.Rejected, terminal.Status); Assert.Equal("cyclic-note-claim-request-attempt-not-inflight", terminal.Reason); AssertNoFields(terminal); Assert.Equal(confirmed.Ledger, terminal.Ledger); Assert.Equal("attempts.json", Path.GetFileName(Assert.Single(Directory.GetFiles(dir), f => !f.EndsWith(".lock", StringComparison.Ordinal)))); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (File.Exists(path)) File.SetAttributes(path, FileAttributes.Normal); if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }
}