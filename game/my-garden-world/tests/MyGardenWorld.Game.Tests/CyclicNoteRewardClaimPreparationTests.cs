using System.Collections.Immutable;
using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Rules.CyclicStory;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class CyclicNoteRewardClaimPreparationTests
{
    private static readonly CyclicNoteRewardPolicy On = new(true);
    private static readonly string Period = " note day ";
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "mygarden-cyclic-note-claim-preparation-" + Guid.NewGuid().ToString("N"));
    private static CyclicNoteTaskSlot S(long id, CyclicNoteFact claimed = CyclicNoteFact.No, CyclicNoteFact done = CyclicNoteFact.Yes, CyclicNoteFact ready = CyclicNoteFact.Yes) => new(id, done, ready, claimed);
    private static CyclicNoteRewardReadModel Model(params CyclicNoteTaskSlot[] slots) => new(true, 4002, 2, 99, true, true, true, true, true, slots.ToImmutableArray());
    private static CyclicNoteRewardReadModel Before() => Model(S(11), S(22, done: CyclicNoteFact.No), S(33));
    private static CyclicNoteRewardReadModel After() => Model(S(11, claimed: CyclicNoteFact.Yes), S(22, done: CyclicNoteFact.No), S(33));
    private static CyclicNoteRewardClaimRequest ExpectedRequest() => new(7, 99, 11, Period);
    private static CyclicNoteAttemptCoordinator Seed(CyclicNoteAttemptFileStore store, bool inFlight, out CyclicNoteAttemptLedger ledger)
    {
        var coordinator = new CyclicNoteAttemptCoordinator(store);
        var admitted = coordinator.AdmitAndReserveFirst(7, On, Before(), Period); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, admitted.Status);
        ledger = Assert.IsType<CyclicNoteAttemptLedger>(admitted.Ledger);
        if (inFlight) { var started = coordinator.MarkInFlightIfStillEligible(7, On, Before(), Period); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, started.Status); ledger = Assert.IsType<CyclicNoteAttemptLedger>(started.Ledger); }
        return coordinator;
    }
    private static CyclicNoteAttemptKey K(long task = 11) => new(99, Period, task);

    [Fact]
    public void Prepared_request_exposes_exact_inert_fields_only_from_real_inflight_and_leaves_bytes_and_phase_unchanged_across_instances()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "attempts.json"); Directory.CreateDirectory(dir);
        try
        {
            var store = new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = Seed(store, inFlight: true, out var inFlight); var original = File.ReadAllText(path);
            var prepared = coordinator.PrepareRewardClaimRequest(7, On, Before(), Period); Assert.Equal(CyclicNoteRewardClaimPreparationStatus.Prepared, prepared.Status); Assert.Equal("cyclic-note-claim-request-ready", prepared.Reason); Assert.Equal(ExpectedRequest(), prepared.Request); Assert.Equal(inFlight, prepared.Ledger);
            Assert.Equal(original, File.ReadAllText(path)); var again = new CyclicNoteAttemptCoordinator(new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage())).PrepareRewardClaimRequest(7, On, Before(), Period); Assert.Equal(CyclicNoteRewardClaimPreparationStatus.Prepared, again.Status); Assert.Equal(ExpectedRequest(), again.Request); Assert.Equal(inFlight, again.Ledger);
            Assert.Equal(CyclicNoteAttemptPhase.InFlight, Assert.Single(coordinator.Inspect().Ledger!.Entries).Phase); Assert.Equal(original, File.ReadAllText(path)); Assert.Equal("attempts.json", Path.GetFileName(Assert.Single(Directory.GetFiles(dir), f => !f.EndsWith(".lock", StringComparison.Ordinal)))); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Disabled_null_unsafe_stale_wrong_key_missing_busy_and_pending_inputs_yield_no_request_and_do_not_alter_the_real_inflight_ledger()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "attempts.json"); Directory.CreateDirectory(dir);
        try
        {
            var store = new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = Seed(store, inFlight: true, out var inFlight); var original = File.ReadAllText(path);
            var checks = new (CyclicNoteRewardClaimPreparationResult Result, string Reason)[]
            {
                (coordinator.PrepareRewardClaimRequest(7, new(false), Before(), Period), "cyclic-note-reward-disabled"),
                (coordinator.PrepareRewardClaimRequest(7, null, Before(), Period), "cyclic-note-reward-policy-missing"),
                (coordinator.PrepareRewardClaimRequest(7, On, null, Period), "cyclic-note-reward-model-missing"),
                (coordinator.PrepareRewardClaimRequest(7, On, Before() with { Phase = 1 }, Period), "cyclic-note-phase-not-active"),
                (coordinator.PrepareRewardClaimRequest(7, On, Before() with { RecvMapReadable = false }, Period), "cyclic-note-recv-map-unreadable"),
                (coordinator.PrepareRewardClaimRequest(7, On, Before(), "\t"), "cyclic-note-admission-period-invalid"),
                (coordinator.PrepareRewardClaimRequest(7, On, Before() with { BatchId = 100 }, Period), "cyclic-note-dispatch-target-mismatch"),
                (coordinator.PrepareRewardClaimRequest(7, On, Before(), "other-day"), "cyclic-note-dispatch-target-mismatch"),
                (coordinator.PrepareRewardClaimRequest(7, On, After(), Period), "cyclic-note-dispatch-target-not-claimable"),
                (coordinator.PrepareRewardClaimRequest(8, On, Before(), Period), "cyclic-note-claim-request-attempt-not-found"),
            };
            foreach (var check in checks) { Assert.Equal(CyclicNoteRewardClaimPreparationStatus.Rejected, check.Result.Status); Assert.Equal(check.Reason, check.Result.Reason); Assert.Null(check.Result.Request); Assert.Equal(inFlight, check.Result.Ledger); }
            Assert.Equal(original, File.ReadAllText(path)); Assert.Equal(inFlight, coordinator.Inspect().Ledger);
            var lease = store.TryAcquireExclusiveLease(out var leaseError); Assert.NotNull(lease); Assert.Null(leaseError);
            var busy = coordinator.PrepareRewardClaimRequest(7, On, Before(), Period); Assert.Equal(CyclicNoteRewardClaimPreparationStatus.Unavailable, busy.Status); Assert.Equal("cyclic-note-attempt-file-lock-busy", busy.Reason); Assert.Null(busy.Request); Assert.Null(busy.Ledger); Assert.Equal(original, File.ReadAllText(path));
            lease!.Dispose(); Assert.Equal(inFlight, coordinator.Inspect().Ledger);
            var missingPath = Path.Combine(dir, "missing.json"); var missing = new CyclicNoteAttemptCoordinator(new CyclicNoteAttemptFileStore(missingPath, new FileSystemLedgerStorage())).PrepareRewardClaimRequest(7, On, Before(), Period); Assert.Equal(CyclicNoteRewardClaimPreparationStatus.Rejected, missing.Status); Assert.Equal("cyclic-note-claim-request-attempt-not-found", missing.Reason); Assert.Null(missing.Request); Assert.Equal(CyclicNoteAttemptLedger.Empty, missing.Ledger); Assert.False(File.Exists(missingPath));
            var pendingPath = Path.Combine(dir, "pending.json"); var pendingCoordinator = Seed(new CyclicNoteAttemptFileStore(pendingPath, new FileSystemLedgerStorage()), inFlight: false, out var pending); var pendingBytes = File.ReadAllText(pendingPath); Assert.Equal(CyclicNoteAttemptPhase.Pending, Assert.Single(pending.Entries).Phase);
            var refused = pendingCoordinator.PrepareRewardClaimRequest(7, On, Before(), Period); Assert.Equal(CyclicNoteRewardClaimPreparationStatus.Rejected, refused.Status); Assert.Equal("cyclic-note-claim-request-attempt-not-inflight", refused.Reason); Assert.Null(refused.Request); Assert.Equal(pending, refused.Ledger); Assert.Equal(pendingBytes, File.ReadAllText(pendingPath));
            var names = Directory.GetFiles(dir).Where(f => !f.EndsWith(".lock", StringComparison.Ordinal)).Select(p => Path.GetFileName(p)!).Order().ToArray(); Assert.Equal(2, names.Length); Assert.Contains("attempts.json", names); Assert.Contains("pending.json", names); Assert.True(PersistentLockReleasedProbe.IsReleased(path)); Assert.True(PersistentLockReleasedProbe.IsReleased(pendingPath));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Preparation_reads_readonly_inflight_without_writing_and_does_not_replace_real_evidence_persistence_or_corroborate_corrupt_files()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "attempts.json"); Directory.CreateDirectory(dir);
        try
        {
            var store = new CyclicNoteAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = Seed(store, inFlight: true, out var inFlight); var original = File.ReadAllText(path);
            File.SetAttributes(path, FileAttributes.ReadOnly);
            try
            {
                var prepared = coordinator.PrepareRewardClaimRequest(7, On, Before(), Period); Assert.Equal(CyclicNoteRewardClaimPreparationStatus.Prepared, prepared.Status); Assert.Equal(ExpectedRequest(), prepared.Request); Assert.Equal(inFlight, prepared.Ledger); Assert.Equal(original, File.ReadAllText(path));
                var failedConfirm = coordinator.ConfirmInFlightFromEvidence(7, Before(), After(), true, true); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.PersistenceFailed, failedConfirm.Status); Assert.Equal("cyclic-note-attempt-persist-failed", failedConfirm.Reason); Assert.Null(failedConfirm.Ledger); Assert.Equal(original, File.ReadAllText(path));
                Assert.Equal(CyclicNoteAttemptPhase.InFlight, Assert.Single(store.Read().Ledger!.Entries).Phase); Assert.Equal("attempts.json", Path.GetFileName(Assert.Single(Directory.GetFiles(dir), f => !f.EndsWith(".lock", StringComparison.Ordinal)))); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
            }
            finally { File.SetAttributes(path, FileAttributes.Normal); }
            var confirmed = coordinator.ConfirmInFlightFromEvidence(7, Before(), After(), true, true); Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, confirmed.Status); Assert.Equal(CyclicNoteAttemptPhase.Confirmed, Assert.Single(confirmed.Ledger!.Entries).Phase);
            var terminal = coordinator.PrepareRewardClaimRequest(7, On, Before(), Period); Assert.Equal(CyclicNoteRewardClaimPreparationStatus.Rejected, terminal.Status); Assert.Equal("cyclic-note-claim-request-attempt-not-inflight", terminal.Reason); Assert.Null(terminal.Request); Assert.Equal(confirmed.Ledger, terminal.Ledger);
            var brokenPath = Path.Combine(dir, "broken.json"); const string corrupt = "{\"version\":1,\"entries\":[null]}"; File.WriteAllText(brokenPath, corrupt);
            var broken = new CyclicNoteAttemptCoordinator(new CyclicNoteAttemptFileStore(brokenPath, new FileSystemLedgerStorage())).PrepareRewardClaimRequest(7, On, Before(), Period); Assert.Equal(CyclicNoteRewardClaimPreparationStatus.Unavailable, broken.Status); Assert.Equal("cyclic-note-attempt-schema-invalid", broken.Reason); Assert.Null(broken.Request); Assert.Null(broken.Ledger); Assert.Equal(corrupt, File.ReadAllText(brokenPath)); Assert.True(PersistentLockReleasedProbe.IsReleased(brokenPath)); Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
        }
        finally { if (File.Exists(path)) File.SetAttributes(path, FileAttributes.Normal); if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }
}