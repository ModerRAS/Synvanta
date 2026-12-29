using System.Collections.Immutable;
using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Rules.CyclicStory;
using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;
public sealed class CyclicStoryGuardedInFlightTests
{
    private static readonly CyclicStoryOrderPolicy On = new(true, false);
    private static readonly string Period = " day key ";
    private static CyclicStoryOrderSnapshot O(long idx, CyclicStoryFact ready = CyclicStoryFact.Yes, CyclicStoryFact cooling = CyclicStoryFact.No, long? remaining = 0, long? exp = 10, bool attempted = false) => new(idx, ready, cooling, remaining, exp, attempted);
    private static CyclicStoryOrderReadModel Model(params CyclicStoryOrderSnapshot[] orders) => new(true, 4003, 2, 99, true, true, true, 1, 5, orders.ToImmutableArray());
    private static CyclicStoryOrderReadModel Green() => Model(O(0), O(1), O(2), O(3));
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "mygarden-story-inflight-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Fresh_admission_with_own_pending_projected_away_marks_inflight_once_and_repeat_is_rejected_without_write()
    {
        var root = TempDir(); var path = Path.Combine(root, "attempts.json");
        try
        {
            var coordinator = new CyclicStoryAttemptCoordinator(new CyclicStoryAttemptFileStore(path, new FileSystemLedgerStorage())); var admitted = coordinator.AdmitAndReserveFirst(7, On, Green(), Period); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, admitted.Status); var pending = Assert.IsType<CyclicStoryAttemptLedger>(admitted.Ledger); Assert.Equal(CyclicStoryAttemptPhase.Pending, Assert.Single(pending.Entries).Phase);
            var marked = coordinator.MarkInFlightIfStillEligible(7, On, Green(), Period); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, marked.Status); var inflight = Assert.IsType<CyclicStoryAttemptLedger>(marked.Ledger); var entry = Assert.Single(inflight.Entries); Assert.Equal(CyclicStoryAttemptPhase.InFlight, entry.Phase); Assert.Equal(new CyclicStoryAttemptKey(99, Period, 0), entry.Key); Assert.Equal(inflight, coordinator.Inspect().Ledger); var raw = File.ReadAllText(path);
            var repeated = coordinator.MarkInFlightIfStillEligible(7, On, Green(), Period); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Rejected, repeated.Status); Assert.Equal("cyclic-story-attempt-not-pending", repeated.Reason); Assert.Equal(inflight, repeated.Ledger); Assert.Equal(raw, File.ReadAllText(path));
            Assert.Equal("attempts.json", Path.GetFileName(Assert.Single(Directory.GetFiles(root), f => !f.EndsWith(".lock", StringComparison.Ordinal)))); Assert.True(PersistentLockReleasedProbe.IsReleased(path)); Assert.Empty(Directory.GetFiles(root, "*.tmp"));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Disabled_changed_plan_wrong_key_or_unknown_attempt_is_rejected_with_pending_ledger_and_bytes_unchanged()
    {
        var cases = new (CyclicStoryOrderPolicy? Policy, CyclicStoryOrderReadModel? Model, string? Period, long Id, string? Reason)[]
        {
            (new(false, false), Green(), Period, 7, null),
            (On, Green() with { ActivityExists = false }, Period, 7, null),
            (On, Green(), "other period", 7, "cyclic-story-attempt-key-not-current"),
            (On, Green() with { BatchId = 100 }, Period, 7, "cyclic-story-attempt-key-not-current"),
            (On, Model(O(1), O(2)), Period, 7, "cyclic-story-attempt-target-not-current-candidate"),
            (On, null, Period, 7, null),
            (On, Green(), Period, 99, "cyclic-story-attempt-not-found"),
        };
        foreach (var c in cases)
        {
            var root = TempDir(); var path = Path.Combine(root, "attempts.json");
            try
            {
                var coordinator = new CyclicStoryAttemptCoordinator(new CyclicStoryAttemptFileStore(path, new FileSystemLedgerStorage())); var admitted = coordinator.AdmitAndReserveFirst(7, On, Green(), Period); var pending = Assert.IsType<CyclicStoryAttemptLedger>(admitted.Ledger); var raw = File.ReadAllText(path);
                var rejected = coordinator.MarkInFlightIfStillEligible(c.Id, c.Policy, c.Model, c.Period); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Rejected, rejected.Status); Assert.Equal(pending, rejected.Ledger); Assert.Equal(CyclicStoryAttemptPhase.Pending, Assert.Single(Assert.IsType<CyclicStoryAttemptLedger>(coordinator.Inspect().Ledger).Entries).Phase); Assert.Equal(raw, File.ReadAllText(path)); if (c.Reason is not null) Assert.Equal(c.Reason, rejected.Reason);
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
        }
    }

    [Fact]
    public void Read_only_review_matches_gate_without_writing_and_reports_busy_lease_or_nonpending_as_ineligible()
    {
        var root = TempDir(); var path = Path.Combine(root, "attempts.json"); CyclicStoryAttemptFileLease? held = null;
        try
        {
            var store = new CyclicStoryAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = new CyclicStoryAttemptCoordinator(store); var admitted = coordinator.AdmitAndReserveFirst(7, On, Green(), Period); var pending = Assert.IsType<CyclicStoryAttemptLedger>(admitted.Ledger); var raw = File.ReadAllText(path);
            var eligible = coordinator.ReviewInFlightEligibility(7, On, Green(), Period); Assert.True(eligible.Eligible); Assert.Equal("cyclic-story-attempt-inflight", eligible.Reason); Assert.Equal(pending, eligible.Ledger); Assert.Equal(raw, File.ReadAllText(path));
            var disabled = coordinator.ReviewInFlightEligibility(7, new CyclicStoryOrderPolicy(false, false), Green(), Period); Assert.False(disabled.Eligible); Assert.Equal(pending, disabled.Ledger); Assert.Equal(raw, File.ReadAllText(path));
            held = store.TryAcquireExclusiveLease(out var error); Assert.NotNull(held); Assert.Null(error); var busy = coordinator.ReviewInFlightEligibility(7, On, Green(), Period); Assert.False(busy.Eligible); Assert.Equal("cyclic-story-attempt-file-lock-busy", busy.Reason); Assert.Null(busy.Ledger); held.Dispose(); held = null;
            var marked = coordinator.MarkInFlightIfStillEligible(7, On, Green(), Period); var inflight = Assert.IsType<CyclicStoryAttemptLedger>(marked.Ledger); var after = coordinator.ReviewInFlightEligibility(7, On, Green(), Period); Assert.False(after.Eligible); Assert.Equal("cyclic-story-attempt-not-pending", after.Reason); Assert.Equal(inflight, after.Ledger);
        }
        finally { held?.Dispose(); if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void PrepareRewardClaimArgument_returns_only_documented_fields_for_actual_inflight_and_never_writes()
    {
        var root = TempDir(); var path = Path.Combine(root, "attempts.json");
        try
        {
            var coordinator = new CyclicStoryAttemptCoordinator(new CyclicStoryAttemptFileStore(path, new FileSystemLedgerStorage())); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, coordinator.AdmitAndReserveFirst(7, On, Green(), Period).Status); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, coordinator.MarkInFlightIfStillEligible(7, On, Green(), Period).Status); var raw = File.ReadAllText(path); var inflight = coordinator.Inspect().Ledger;
            var prepared = coordinator.PrepareRewardClaimArgument(7); Assert.Equal(CyclicStoryRewardClaimArgumentStatus.Ready, prepared.Status); Assert.Equal("cyclic-story-reward-claim-argument-ready", prepared.Reason); var argument = Assert.IsType<CyclicStoryRewardClaimArgument>(prepared.Argument); Assert.Equal(99, argument.BatchId); Assert.Equal(0, argument.OrderIdx); Assert.Equal("{\"batchId\":99,\"orderIdx\":0}", argument.ToDocumentedArgumentJson()); Assert.Equal(inflight, prepared.Ledger); Assert.Equal(raw, File.ReadAllText(path));
            Assert.Equal("attempts.json", Path.GetFileName(Assert.Single(Directory.GetFiles(root), f => !f.EndsWith(".lock", StringComparison.Ordinal)))); Assert.True(PersistentLockReleasedProbe.IsReleased(path)); Assert.Empty(Directory.GetFiles(root, "*.tmp"));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void PrepareRewardClaimArgument_rejects_pending_missing_invalid_or_terminal_attempt_and_reports_busy_lease()
    {
        var root = TempDir(); var path = Path.Combine(root, "attempts.json"); CyclicStoryAttemptFileLease? held = null;
        try
        {
            var store = new CyclicStoryAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = new CyclicStoryAttemptCoordinator(store); var admitted = coordinator.AdmitAndReserveFirst(7, On, Green(), Period); var pending = Assert.IsType<CyclicStoryAttemptLedger>(admitted.Ledger); var raw = File.ReadAllText(path);
            var notInflight = coordinator.PrepareRewardClaimArgument(7); Assert.Equal(CyclicStoryRewardClaimArgumentStatus.Rejected, notInflight.Status); Assert.Equal("cyclic-story-attempt-not-inflight", notInflight.Reason); Assert.Null(notInflight.Argument); Assert.Equal(pending, notInflight.Ledger);
            var missing = coordinator.PrepareRewardClaimArgument(99); Assert.Equal(CyclicStoryRewardClaimArgumentStatus.Rejected, missing.Status); Assert.Equal("cyclic-story-attempt-not-found", missing.Reason); Assert.Null(missing.Argument); Assert.Equal(pending, missing.Ledger);
            var invalid = coordinator.PrepareRewardClaimArgument(0); Assert.Equal(CyclicStoryRewardClaimArgumentStatus.Rejected, invalid.Status); Assert.Equal("cyclic-story-attempt-id-invalid", invalid.Reason); Assert.Null(invalid.Argument); Assert.Equal(pending, invalid.Ledger); Assert.Equal(raw, File.ReadAllText(path));
            held = store.TryAcquireExclusiveLease(out var error); Assert.NotNull(held); Assert.Null(error); var busy = coordinator.PrepareRewardClaimArgument(7); Assert.Equal(CyclicStoryRewardClaimArgumentStatus.Unavailable, busy.Status); Assert.Equal("cyclic-story-attempt-file-lock-busy", busy.Reason); Assert.Null(busy.Argument); Assert.Null(busy.Ledger); held.Dispose(); held = null;
            Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, coordinator.MarkInFlightIfStillEligible(7, On, Green(), Period).Status); Assert.Equal(CyclicStoryRewardClaimArgumentStatus.Ready, coordinator.PrepareRewardClaimArgument(7).Status); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, coordinator.SettleInFlight(7, CyclicStoryAttemptOutcome.Confirmed).Status); var terminalRaw = File.ReadAllText(path); var terminal = coordinator.Inspect().Ledger;
            var ended = coordinator.PrepareRewardClaimArgument(7); Assert.Equal(CyclicStoryRewardClaimArgumentStatus.Rejected, ended.Status); Assert.Equal("cyclic-story-attempt-not-inflight", ended.Reason); Assert.Null(ended.Argument); Assert.Equal(terminal, ended.Ledger); Assert.Equal(terminalRaw, File.ReadAllText(path));
        }
        finally { held?.Dispose(); if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Fresh_gated_reward_argument_overload_requires_current_candidate_and_exact_key_without_writing_or_changing_default_view()
    {
        var root = TempDir(); var path = Path.Combine(root, "attempts.json"); CyclicStoryAttemptFileLease? held = null;
        try
        {
            var store = new CyclicStoryAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = new CyclicStoryAttemptCoordinator(store); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, coordinator.AdmitAndReserveFirst(7, On, Green(), Period).Status); var pendingRaw = File.ReadAllText(path);
            var pending = coordinator.PrepareRewardClaimArgument(7, On, Green(), Period); Assert.Equal(CyclicStoryRewardClaimArgumentStatus.Rejected, pending.Status); Assert.Equal("cyclic-story-attempt-not-inflight", pending.Reason); Assert.Null(pending.Argument); Assert.Equal(pendingRaw, File.ReadAllText(path));
            Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, coordinator.MarkInFlightIfStillEligible(7, On, Green(), Period).Status); var inflight = coordinator.Inspect().Ledger; var raw = File.ReadAllText(path);
            var fresh = coordinator.PrepareRewardClaimArgument(7, On, Green(), Period); Assert.Equal(CyclicStoryRewardClaimArgumentStatus.Ready, fresh.Status); Assert.Equal("cyclic-story-reward-claim-argument-ready", fresh.Reason); Assert.Equal(new CyclicStoryRewardClaimArgument(99, 0), fresh.Argument); Assert.Equal("{\"batchId\":99,\"orderIdx\":0}", fresh.Argument!.ToDocumentedArgumentJson()); Assert.Equal(inflight, fresh.Ledger); Assert.Equal(raw, File.ReadAllText(path));
            Assert.Equal(CyclicStoryRewardClaimArgumentStatus.Ready, coordinator.PrepareRewardClaimArgument(7).Status);
            var disabled = coordinator.PrepareRewardClaimArgument(7, new CyclicStoryOrderPolicy(false, false), Green(), Period); Assert.Equal(CyclicStoryRewardClaimArgumentStatus.Rejected, disabled.Status); Assert.Null(disabled.Argument); Assert.Equal(inflight, disabled.Ledger);
            var missingTarget = coordinator.PrepareRewardClaimArgument(7, On, Model(O(1), O(2)), Period); Assert.Equal(CyclicStoryRewardClaimArgumentStatus.Rejected, missingTarget.Status); Assert.Equal("cyclic-story-attempt-target-not-current-candidate", missingTarget.Reason); Assert.Null(missingTarget.Argument); Assert.Equal(inflight, missingTarget.Ledger);
            var wrongPeriod = coordinator.PrepareRewardClaimArgument(7, On, Green(), "other period"); Assert.Equal(CyclicStoryRewardClaimArgumentStatus.Rejected, wrongPeriod.Status); Assert.Equal("cyclic-story-attempt-key-not-current", wrongPeriod.Reason); Assert.Null(wrongPeriod.Argument);
            var wrongBatch = coordinator.PrepareRewardClaimArgument(7, On, Green() with { BatchId = 100 }, Period); Assert.Equal(CyclicStoryRewardClaimArgumentStatus.Rejected, wrongBatch.Status); Assert.Equal("cyclic-story-attempt-key-not-current", wrongBatch.Reason); Assert.Null(wrongBatch.Argument);
            var missing = coordinator.PrepareRewardClaimArgument(99, On, Green(), Period); Assert.Equal("cyclic-story-attempt-not-found", missing.Reason); var invalid = coordinator.PrepareRewardClaimArgument(0, On, Green(), Period); Assert.Equal("cyclic-story-attempt-id-invalid", invalid.Reason); Assert.Equal(raw, File.ReadAllText(path));
            held = store.TryAcquireExclusiveLease(out _); Assert.NotNull(held); var busy = coordinator.PrepareRewardClaimArgument(7, On, Green(), Period); Assert.Equal(CyclicStoryRewardClaimArgumentStatus.Unavailable, busy.Status); Assert.Equal("cyclic-story-attempt-file-lock-busy", busy.Reason); Assert.Null(busy.Argument); Assert.Null(busy.Ledger); held.Dispose(); held = null;
            Assert.Equal(raw, File.ReadAllText(path)); Assert.Equal("attempts.json", Path.GetFileName(Assert.Single(Directory.GetFiles(root), f => !f.EndsWith(".lock", StringComparison.Ordinal))));
        }
        finally { held?.Dispose(); if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Continuation_review_reports_fresh_inflight_eligibility_read_only_and_matches_pending_busy_and_stale_cases()
    {
        var root = TempDir(); var path = Path.Combine(root, "attempts.json"); CyclicStoryAttemptFileLease? held = null;
        try
        {
            var store = new CyclicStoryAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = new CyclicStoryAttemptCoordinator(store); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, coordinator.AdmitAndReserveFirst(7, On, Green(), Period).Status); var raw = File.ReadAllText(path);
            var pending = coordinator.ReviewInFlightContinuation(7, On, Green(), Period); Assert.False(pending.Eligible); Assert.Equal("cyclic-story-attempt-not-inflight", pending.Reason); Assert.Equal(coordinator.Inspect().Ledger, pending.Ledger); Assert.Equal(raw, File.ReadAllText(path));
            Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, coordinator.MarkInFlightIfStillEligible(7, On, Green(), Period).Status); var inflight = coordinator.Inspect().Ledger; raw = File.ReadAllText(path);
            var fresh = coordinator.ReviewInFlightContinuation(7, On, Green(), Period); Assert.True(fresh.Eligible); Assert.Equal("cyclic-story-attempt-inflight-fresh", fresh.Reason); Assert.Equal(inflight, fresh.Ledger); Assert.Equal(raw, File.ReadAllText(path));
            var disabled = coordinator.ReviewInFlightContinuation(7, new CyclicStoryOrderPolicy(false, false), Green(), Period); Assert.False(disabled.Eligible); Assert.Equal(inflight, disabled.Ledger);
            var stale = coordinator.ReviewInFlightContinuation(7, On, Green(), "other period"); Assert.False(stale.Eligible); Assert.Equal("cyclic-story-attempt-key-not-current", stale.Reason); Assert.Equal(inflight, stale.Ledger);
            var missing = coordinator.ReviewInFlightContinuation(99, On, Green(), Period); Assert.False(missing.Eligible); Assert.Equal("cyclic-story-attempt-not-found", missing.Reason); Assert.Equal(inflight, missing.Ledger);
            held = store.TryAcquireExclusiveLease(out _); Assert.NotNull(held); var busy = coordinator.ReviewInFlightContinuation(7, On, Green(), Period); Assert.False(busy.Eligible); Assert.Equal("cyclic-story-attempt-file-lock-busy", busy.Reason); Assert.Null(busy.Ledger); held.Dispose(); held = null;
            Assert.Equal(raw, File.ReadAllText(path)); Assert.Equal("attempts.json", Path.GetFileName(Assert.Single(Directory.GetFiles(root), f => !f.EndsWith(".lock", StringComparison.Ordinal))));
        }
        finally { held?.Dispose(); if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Continuation_review_rejects_wrong_batch_or_unselected_target_terminal_attempt_and_corrupt_ledger_without_writing()
    {
        var root = TempDir(); var path = Path.Combine(root, "attempts.json");
        try
        {
            var store = new CyclicStoryAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = new CyclicStoryAttemptCoordinator(store); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, coordinator.AdmitAndReserveFirst(7, On, Green(), Period).Status); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, coordinator.MarkInFlightIfStillEligible(7, On, Green(), Period).Status); var inflight = coordinator.Inspect().Ledger; var raw = File.ReadAllText(path);
            var wrongBatch = coordinator.ReviewInFlightContinuation(7, On, Green() with { BatchId = 100 }, Period); Assert.False(wrongBatch.Eligible); Assert.Equal("cyclic-story-attempt-key-not-current", wrongBatch.Reason); Assert.Equal(inflight, wrongBatch.Ledger);
            var unselected = coordinator.ReviewInFlightContinuation(7, On, Model(O(1), O(2)), Period); Assert.False(unselected.Eligible); Assert.Equal("cyclic-story-attempt-target-not-current-candidate", unselected.Reason); Assert.Equal(inflight, unselected.Ledger);
            var nullModel = coordinator.ReviewInFlightContinuation(7, On, null, Period); Assert.False(nullModel.Eligible); Assert.Equal(inflight, nullModel.Ledger);
            Assert.Equal(raw, File.ReadAllText(path)); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, coordinator.SettleInFlight(7, CyclicStoryAttemptOutcome.Confirmed).Status); var terminal = coordinator.Inspect().Ledger; var terminalRaw = File.ReadAllText(path);
            var ended = coordinator.ReviewInFlightContinuation(7, On, Green(), Period); Assert.False(ended.Eligible); Assert.Equal("cyclic-story-attempt-not-inflight", ended.Reason); Assert.Equal(terminal, ended.Ledger); Assert.Equal(terminalRaw, File.ReadAllText(path));
            File.WriteAllText(path, "{broken"); var corruptRaw = File.ReadAllText(path); var corrupt = coordinator.ReviewInFlightContinuation(7, On, Green(), Period); Assert.False(corrupt.Eligible); Assert.Null(corrupt.Ledger); Assert.False(string.IsNullOrWhiteSpace(corrupt.Reason)); Assert.Equal(corruptRaw, File.ReadAllText(path)); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Documented_argument_json_uses_actual_nonzero_order_index_from_the_ledger_key_not_a_hardcoded_sample()
    {
        var root = TempDir(); var path = Path.Combine(root, "attempts.json");
        try
        {
            var alternate = Model(O(1), O(2), O(3)); var coordinator = new CyclicStoryAttemptCoordinator(new CyclicStoryAttemptFileStore(path, new FileSystemLedgerStorage())); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, coordinator.AdmitAndReserveFirst(7, On, alternate, Period).Status); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, coordinator.MarkInFlightIfStillEligible(7, On, alternate, Period).Status); var raw = File.ReadAllText(path);
            var prepared = coordinator.PrepareRewardClaimArgument(7, On, alternate, Period); Assert.Equal(CyclicStoryRewardClaimArgumentStatus.Ready, prepared.Status); var argument = Assert.IsType<CyclicStoryRewardClaimArgument>(prepared.Argument); Assert.Equal(99, argument.BatchId); Assert.Equal(1, argument.OrderIdx); Assert.Equal("{\"batchId\":99,\"orderIdx\":1}", argument.ToDocumentedArgumentJson()); Assert.Equal(argument.ToDocumentedArgumentJson(), CyclicStoryRewardClaimArgumentCodec.SerializeDocumentedArgumentJson(argument)); Assert.Throws<ArgumentNullException>(() => CyclicStoryRewardClaimArgumentCodec.SerializeDocumentedArgumentJson(null!)); Assert.Equal(raw, File.ReadAllText(path)); Assert.Equal(argument, coordinator.PrepareRewardClaimArgument(7).Argument);
            Assert.Equal("attempts.json", Path.GetFileName(Assert.Single(Directory.GetFiles(root), f => !f.EndsWith(".lock", StringComparison.Ordinal)))); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Documented_argument_json_roundtrips_with_reordered_properties_but_rejects_unexpected_or_wrong_shapes()
    {
        Assert.True(CyclicStoryRewardClaimArgumentCodec.TryParseDocumentedArgumentJson("{\"orderIdx\":1,\"batchId\":99}", out var parsed, out var error)); Assert.Equal(new CyclicStoryRewardClaimArgument(99, 1), parsed); Assert.Null(error); Assert.Equal("{\"batchId\":99,\"orderIdx\":1}", parsed!.ToDocumentedArgumentJson());
        var invalid = new (string? Json, string Reason)[]
        {
            (null, "cyclic-story-argument-json-empty"), ("  ", "cyclic-story-argument-json-empty"), ("{broken", "cyclic-story-argument-json-invalid"), ("[]", "cyclic-story-argument-json-object-required"),
            ("{\"batchId\":99}", "cyclic-story-argument-json-field-missing"), ("{\"batchId\":99,\"orderIdx\":0,\"extra\":1}", "cyclic-story-argument-json-unexpected-field"),
            ("{\"batchId\":99,\"batchId\":99,\"orderIdx\":0}", "cyclic-story-argument-json-batch-invalid"), ("{\"batchId\":99,\"orderIdx\":\"0\"}", "cyclic-story-argument-json-order-invalid"),
            ("{\"batchId\":99,\"orderIdx\":0,\"orderIdx\":1}", "cyclic-story-argument-json-order-invalid"), ("{\"batchId\":true,\"orderIdx\":0}", "cyclic-story-argument-json-batch-invalid"), ("{\"batchId\":99,\"orderIdx\":null}", "cyclic-story-argument-json-order-invalid"),
            ("\u00A0{\"batchId\":99,\"orderIdx\":0}", "cyclic-story-argument-json-invalid"), ("{\"batchId\":1e2,\"orderIdx\":0}", "cyclic-story-argument-json-batch-invalid"), ("{\"batchId\":99,\"orderIdx\":0.0}", "cyclic-story-argument-json-order-invalid"),
            ("{\"batchId\":[[[[1]]]],\"orderIdx\":0}", "cyclic-story-argument-json-invalid"),
            ("{\"batchId\":[[1]],\"orderIdx\":0}", "cyclic-story-argument-json-batch-invalid"), ("{\"batchId\":[[[1]]],\"orderIdx\":0}", "cyclic-story-argument-json-batch-invalid"), ("{\"batchId\":99,\"orderIdx\":0,\"extra\":{\"a\":[1,2]}}", "cyclic-story-argument-json-unexpected-field"),
            ("{\"batchId\":99,\"orderIdx\":0,\"extra\":[[[[1]]]]}", "cyclic-story-argument-json-invalid"),
            ("{\"batchId\":0,\"orderIdx\":0}", "cyclic-story-argument-json-batch-invalid"), ("{\"batchId\":99,\"orderIdx\":-1}", "cyclic-story-argument-json-order-invalid"),
        };
        foreach (var c in invalid) { Assert.False(CyclicStoryRewardClaimArgumentCodec.TryParseDocumentedArgumentJson(c.Json, out var rejected, out var reason)); Assert.Null(rejected); Assert.Equal(c.Reason, reason); }
    }

    [Fact]
    public void Documented_argument_json_parser_accepts_integer_boundaries_and_rejects_negative_overflow_fraction_or_trailing_content()
    {
        Assert.True(CyclicStoryRewardClaimArgumentCodec.TryParseDocumentedArgumentJson("  { \"batchId\" : 1 , \"orderIdx\" : 0 }  ", out var low, out var lowError)); Assert.Equal(new CyclicStoryRewardClaimArgument(1, 0), low); Assert.Null(lowError);
        Assert.True(CyclicStoryRewardClaimArgumentCodec.TryParseDocumentedArgumentJson("{\"batchId\":9223372036854775807,\"orderIdx\":9223372036854775807}", out var high, out var highError)); Assert.Equal(new CyclicStoryRewardClaimArgument(long.MaxValue, long.MaxValue), high); Assert.Null(highError);
        var invalid = new (string Json, string Reason)[]
        {
            ("{\"batchId\":-1,\"orderIdx\":0}", "cyclic-story-argument-json-batch-invalid"), ("{\"batchId\":1,\"orderIdx\":9223372036854775808}", "cyclic-story-argument-json-order-invalid"),
            ("{\"batchId\":1.0,\"orderIdx\":0}", "cyclic-story-argument-json-batch-invalid"), ("{\"batchId\":1,\"orderIdx\":0.5}", "cyclic-story-argument-json-order-invalid"),
            ("{\"batchId\":1,\"orderIdx\":0} trailing", "cyclic-story-argument-json-invalid"), ("{\"batchId\":1,\"orderIdx\":0,}", "cyclic-story-argument-json-invalid"),
        };
        foreach (var c in invalid) { Assert.False(CyclicStoryRewardClaimArgumentCodec.TryParseDocumentedArgumentJson(c.Json, out var rejected, out var reason)); Assert.Null(rejected); Assert.Equal(c.Reason, reason); }
    }

    [Fact]
    public void Documented_argument_record_rejects_invalid_batch_or_order_at_construction_so_only_valid_local_views_serialize()
    {
        Assert.Equal(new CyclicStoryRewardClaimArgument(1, 0), new CyclicStoryRewardClaimArgument(1, 0)); Assert.Equal(long.MaxValue, new CyclicStoryRewardClaimArgument(long.MaxValue, long.MaxValue).BatchId);
        Assert.Throws<ArgumentOutOfRangeException>(() => new CyclicStoryRewardClaimArgument(0, 0)); Assert.Throws<ArgumentOutOfRangeException>(() => new CyclicStoryRewardClaimArgument(-1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CyclicStoryRewardClaimArgument(1, -1));
        var valid = new CyclicStoryRewardClaimArgument(1, 0); Assert.Throws<ArgumentOutOfRangeException>(() => valid with { BatchId = 0 }); Assert.Throws<ArgumentOutOfRangeException>(() => valid with { OrderIdx = -1 }); Assert.Equal(new CyclicStoryRewardClaimArgument(1, 0), valid);
        var fromParser = Assert.IsType<CyclicStoryRewardClaimArgument>(CyclicStoryRewardClaimArgumentCodec.TryParseDocumentedArgumentJson("{\"batchId\":7,\"orderIdx\":2}", out var parsed, out var error) ? parsed : null); Assert.Null(error); Assert.Equal(7, fromParser.BatchId); Assert.Equal(2, fromParser.OrderIdx);
    }

    [Fact]
    public void Review_documented_argument_json_matches_actual_inflight_key_only_and_rejects_parse_mismatch_phase_or_busy_without_writing()
    {
        var root = TempDir(); var path = Path.Combine(root, "attempts.json"); CyclicStoryAttemptFileLease? held = null;
        try
        {
            var store = new CyclicStoryAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = new CyclicStoryAttemptCoordinator(store); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, coordinator.AdmitAndReserveFirst(7, On, Green(), Period).Status); var pendingRaw = File.ReadAllText(path);
            var early = coordinator.ReviewDocumentedArgumentJson(7, "{\"batchId\":99,\"orderIdx\":0}"); Assert.Equal(CyclicStoryRewardClaimArgumentStatus.Rejected, early.Status); Assert.Equal("cyclic-story-attempt-not-inflight", early.Reason); Assert.Null(early.Argument); Assert.Equal(pendingRaw, File.ReadAllText(path));
            Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, coordinator.MarkInFlightIfStillEligible(7, On, Green(), Period).Status); var inflight = coordinator.Inspect().Ledger; var raw = File.ReadAllText(path);
            var matched = coordinator.ReviewDocumentedArgumentJson(7, "{\"orderIdx\":0,\"batchId\":99}"); Assert.Equal(CyclicStoryRewardClaimArgumentStatus.Ready, matched.Status); Assert.Equal("cyclic-story-reward-claim-argument-matched", matched.Reason); Assert.Equal(new CyclicStoryRewardClaimArgument(99, 0), matched.Argument); Assert.Equal(inflight, matched.Ledger); Assert.Equal(raw, File.ReadAllText(path));
            var wrongOrder = coordinator.ReviewDocumentedArgumentJson(7, "{\"batchId\":99,\"orderIdx\":1}"); Assert.Equal("cyclic-story-reward-claim-argument-mismatch", wrongOrder.Reason); Assert.Null(wrongOrder.Argument); Assert.Equal(inflight, wrongOrder.Ledger);
            var wrongBatch = coordinator.ReviewDocumentedArgumentJson(7, "{\"batchId\":100,\"orderIdx\":0}"); Assert.Equal("cyclic-story-reward-claim-argument-mismatch", wrongBatch.Reason); Assert.Null(wrongBatch.Argument);
            var malformed = coordinator.ReviewDocumentedArgumentJson(7, "{broken"); Assert.Equal("cyclic-story-argument-json-invalid", malformed.Reason); Assert.Null(malformed.Argument); var extra = coordinator.ReviewDocumentedArgumentJson(7, "{\"batchId\":99,\"orderIdx\":0,\"extra\":1}"); Assert.Equal("cyclic-story-argument-json-unexpected-field", extra.Reason); Assert.Null(extra.Argument);
            var missing = coordinator.ReviewDocumentedArgumentJson(99, "{\"batchId\":99,\"orderIdx\":0}"); Assert.Equal("cyclic-story-attempt-not-found", missing.Reason); var invalidId = coordinator.ReviewDocumentedArgumentJson(0, "{}"); Assert.Equal("cyclic-story-attempt-id-invalid", invalidId.Reason);
            held = store.TryAcquireExclusiveLease(out _); Assert.NotNull(held); var busy = coordinator.ReviewDocumentedArgumentJson(7, "{\"batchId\":99,\"orderIdx\":0}"); Assert.Equal(CyclicStoryRewardClaimArgumentStatus.Unavailable, busy.Status); Assert.Equal("cyclic-story-attempt-file-lock-busy", busy.Reason); Assert.Null(busy.Argument); Assert.Null(busy.Ledger); held.Dispose(); held = null;
            Assert.Equal(raw, File.ReadAllText(path)); Assert.Equal("attempts.json", Path.GetFileName(Assert.Single(Directory.GetFiles(root), f => !f.EndsWith(".lock", StringComparison.Ordinal))));
        }
        finally { held?.Dispose(); if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Fresh_gated_documented_argument_json_cross_check_requires_match_inflight_and_current_candidate_without_writing()
    {
        var root = TempDir(); var path = Path.Combine(root, "attempts.json"); CyclicStoryAttemptFileLease? held = null;
        try
        {
            var store = new CyclicStoryAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = new CyclicStoryAttemptCoordinator(store); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, coordinator.AdmitAndReserveFirst(7, On, Green(), Period).Status); const string valid = "{\"batchId\":99,\"orderIdx\":0}"; Assert.Equal("cyclic-story-attempt-not-inflight", coordinator.ReviewDocumentedArgumentJson(7, valid, On, Green(), Period).Reason);
            Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, coordinator.MarkInFlightIfStillEligible(7, On, Green(), Period).Status); var inflight = coordinator.Inspect().Ledger; var raw = File.ReadAllText(path);
            var ready = coordinator.ReviewDocumentedArgumentJson(7, valid, On, Green(), Period); Assert.Equal(CyclicStoryRewardClaimArgumentStatus.Ready, ready.Status); Assert.Equal("cyclic-story-reward-claim-argument-matched", ready.Reason); Assert.Equal(new CyclicStoryRewardClaimArgument(99, 0), ready.Argument); Assert.Equal(inflight, ready.Ledger); Assert.Equal(raw, File.ReadAllText(path));
            var wrongPeriod = coordinator.ReviewDocumentedArgumentJson(7, valid, On, Green(), "other period"); Assert.Equal(CyclicStoryRewardClaimArgumentStatus.Rejected, wrongPeriod.Status); Assert.Equal("cyclic-story-attempt-key-not-current", wrongPeriod.Reason); Assert.Null(wrongPeriod.Argument); Assert.Equal(inflight, wrongPeriod.Ledger);
            var disabled = coordinator.ReviewDocumentedArgumentJson(7, valid, new CyclicStoryOrderPolicy(false, false), Green(), Period); Assert.Equal(CyclicStoryRewardClaimArgumentStatus.Rejected, disabled.Status); Assert.Null(disabled.Argument); Assert.Equal(inflight, disabled.Ledger);
            var unselected = coordinator.ReviewDocumentedArgumentJson(7, valid, On, Model(O(1), O(2)), Period); Assert.Equal("cyclic-story-attempt-target-not-current-candidate", unselected.Reason); Assert.Null(unselected.Argument); Assert.Equal(inflight, unselected.Ledger);
            var mismatch = coordinator.ReviewDocumentedArgumentJson(7, "{\"batchId\":99,\"orderIdx\":1}", On, Green(), Period); Assert.Equal("cyclic-story-reward-claim-argument-mismatch", mismatch.Reason); Assert.Null(mismatch.Argument);
            var malformed = coordinator.ReviewDocumentedArgumentJson(7, "{broken", On, Green(), Period); Assert.Equal("cyclic-story-argument-json-invalid", malformed.Reason); Assert.Null(malformed.Argument); Assert.Equal(inflight, malformed.Ledger);
            held = store.TryAcquireExclusiveLease(out _); Assert.NotNull(held); var busy = coordinator.ReviewDocumentedArgumentJson(7, valid, On, Green(), Period); Assert.Equal(CyclicStoryRewardClaimArgumentStatus.Unavailable, busy.Status); Assert.Equal("cyclic-story-attempt-file-lock-busy", busy.Reason); Assert.Null(busy.Argument); Assert.Null(busy.Ledger); held.Dispose(); held = null;
            Assert.Equal(raw, File.ReadAllText(path)); Assert.Equal("attempts.json", Path.GetFileName(Assert.Single(Directory.GetFiles(root), f => !f.EndsWith(".lock", StringComparison.Ordinal))));
        }
        finally { held?.Dispose(); if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Fresh_documented_argument_cross_check_keeps_validation_precedence_for_terminal_missing_invalid_ids_and_disabled_policy()
    {
        var root = TempDir(); var path = Path.Combine(root, "attempts.json"); const string valid = "{\"batchId\":99,\"orderIdx\":0}";
        try
        {
            var coordinator = new CyclicStoryAttemptCoordinator(new CyclicStoryAttemptFileStore(path, new FileSystemLedgerStorage())); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, coordinator.AdmitAndReserveFirst(7, On, Green(), Period).Status); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, coordinator.MarkInFlightIfStillEligible(7, On, Green(), Period).Status); var inflight = coordinator.Inspect().Ledger; var raw = File.ReadAllText(path); var disabled = new CyclicStoryOrderPolicy(false, false);
            var badJsonWithDisabled = coordinator.ReviewDocumentedArgumentJson(7, "{broken", disabled, Green(), Period); Assert.Equal(CyclicStoryRewardClaimArgumentStatus.Rejected, badJsonWithDisabled.Status); Assert.Equal("cyclic-story-argument-json-invalid", badJsonWithDisabled.Reason); Assert.Null(badJsonWithDisabled.Argument); Assert.Equal(inflight, badJsonWithDisabled.Ledger);
            var mismatchWithDisabled = coordinator.ReviewDocumentedArgumentJson(7, "{\"batchId\":99,\"orderIdx\":1}", disabled, Green(), Period); Assert.Equal("cyclic-story-reward-claim-argument-mismatch", mismatchWithDisabled.Reason); Assert.Null(mismatchWithDisabled.Argument); Assert.Equal(inflight, mismatchWithDisabled.Ledger);
            var notFound = coordinator.ReviewDocumentedArgumentJson(99, valid, disabled, null, "other period"); Assert.Equal("cyclic-story-attempt-not-found", notFound.Reason); Assert.Null(notFound.Argument); Assert.Equal(inflight, notFound.Ledger); var invalidId = coordinator.ReviewDocumentedArgumentJson(0, "{broken", disabled, null, "other period"); Assert.Equal("cyclic-story-attempt-id-invalid", invalidId.Reason); Assert.Null(invalidId.Argument); Assert.Equal(inflight, invalidId.Ledger);
            Assert.Equal(raw, File.ReadAllText(path)); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, coordinator.SettleInFlight(7, CyclicStoryAttemptOutcome.Confirmed).Status); var terminal = coordinator.Inspect().Ledger; var terminalRaw = File.ReadAllText(path);
            var ended = coordinator.ReviewDocumentedArgumentJson(7, valid, On, Green(), Period); Assert.Equal(CyclicStoryRewardClaimArgumentStatus.Rejected, ended.Status); Assert.Equal("cyclic-story-attempt-not-inflight", ended.Reason); Assert.Null(ended.Argument); Assert.Equal(terminal, ended.Ledger); Assert.Equal(terminalRaw, File.ReadAllText(path));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Documented_argument_json_parser_has_a_4096_character_local_input_limit_before_parsing()
    {
        const string core = "{\"batchId\":1,\"orderIdx\":0}"; var atLimit = core.PadRight(CyclicStoryRewardClaimArgumentCodec.MaxDocumentedArgumentJsonLength); Assert.Equal(4096, atLimit.Length); Assert.True(CyclicStoryRewardClaimArgumentCodec.TryParseDocumentedArgumentJson(atLimit, out var accepted, out var error)); Assert.Equal(new CyclicStoryRewardClaimArgument(1, 0), accepted); Assert.Null(error);
        var overLimit = core + new string(' ', CyclicStoryRewardClaimArgumentCodec.MaxDocumentedArgumentJsonLength + 1 - core.Length); Assert.Equal(4097, overLimit.Length); Assert.False(CyclicStoryRewardClaimArgumentCodec.TryParseDocumentedArgumentJson(overLimit, out var rejected, out var reason)); Assert.Null(rejected); Assert.Equal("cyclic-story-argument-json-too-long", reason);
        Assert.Equal(4, CyclicStoryRewardClaimArgumentCodec.MaxDocumentedArgumentJsonDepth); Assert.False(CyclicStoryRewardClaimArgumentCodec.TryParseDocumentedArgumentJson("{\"batchId\":[[[1]]],\"orderIdx\":0}", out _, out var depthError)); Assert.Equal("cyclic-story-argument-json-batch-invalid", depthError); Assert.False(CyclicStoryRewardClaimArgumentCodec.TryParseDocumentedArgumentJson("{\"batchId\":[[[[1]]]],\"orderIdx\":0}", out _, out var overDepthError)); Assert.Equal("cyclic-story-argument-json-invalid", overDepthError);
        Assert.Equal(4096, CyclicStoryRewardClaimArgumentCodec.MaxDocumentedArgumentJsonLength);
    }

    [Fact]
    public void Both_documented_argument_review_overloads_propagate_too_long_without_writing_even_when_policy_is_fresh_and_enabled()
    {
        var root = TempDir(); var path = Path.Combine(root, "attempts.json"); var overlong = "{\"batchId\":99,\"orderIdx\":0}" + new string(' ', CyclicStoryRewardClaimArgumentCodec.MaxDocumentedArgumentJsonLength);
        try
        {
            var coordinator = new CyclicStoryAttemptCoordinator(new CyclicStoryAttemptFileStore(path, new FileSystemLedgerStorage())); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, coordinator.AdmitAndReserveFirst(7, On, Green(), Period).Status); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, coordinator.MarkInFlightIfStillEligible(7, On, Green(), Period).Status); var inflight = coordinator.Inspect().Ledger; var raw = File.ReadAllText(path);
            var basic = coordinator.ReviewDocumentedArgumentJson(7, overlong); Assert.Equal(CyclicStoryRewardClaimArgumentStatus.Rejected, basic.Status); Assert.Equal("cyclic-story-argument-json-too-long", basic.Reason); Assert.Null(basic.Argument); Assert.Equal(inflight, basic.Ledger);
            var fresh = coordinator.ReviewDocumentedArgumentJson(7, overlong, On, Green(), Period); Assert.Equal(CyclicStoryRewardClaimArgumentStatus.Rejected, fresh.Status); Assert.Equal("cyclic-story-argument-json-too-long", fresh.Reason); Assert.Null(fresh.Argument); Assert.Equal(inflight, fresh.Ledger);
            var nestedWithin = coordinator.ReviewDocumentedArgumentJson(7, "{\"batchId\":[[[1]]],\"orderIdx\":0}", On, Green(), Period); Assert.Equal(CyclicStoryRewardClaimArgumentStatus.Rejected, nestedWithin.Status); Assert.Equal("cyclic-story-argument-json-batch-invalid", nestedWithin.Reason); Assert.Null(nestedWithin.Argument); Assert.Equal(inflight, nestedWithin.Ledger);
            var nestedOver = coordinator.ReviewDocumentedArgumentJson(7, "{\"batchId\":[[[[1]]]],\"orderIdx\":0}", On, Green(), Period); Assert.Equal(CyclicStoryRewardClaimArgumentStatus.Rejected, nestedOver.Status); Assert.Equal("cyclic-story-argument-json-invalid", nestedOver.Reason); Assert.Null(nestedOver.Argument); Assert.Equal(inflight, nestedOver.Ledger);
            var basicNestedWithin = coordinator.ReviewDocumentedArgumentJson(7, "{\"batchId\":[[[1]]],\"orderIdx\":0}"); Assert.Equal(CyclicStoryRewardClaimArgumentStatus.Rejected, basicNestedWithin.Status); Assert.Equal("cyclic-story-argument-json-batch-invalid", basicNestedWithin.Reason); Assert.Null(basicNestedWithin.Argument); Assert.Equal(inflight, basicNestedWithin.Ledger);
            var basicNestedOver = coordinator.ReviewDocumentedArgumentJson(7, "{\"batchId\":[[[[1]]]],\"orderIdx\":0}"); Assert.Equal(CyclicStoryRewardClaimArgumentStatus.Rejected, basicNestedOver.Status); Assert.Equal("cyclic-story-argument-json-invalid", basicNestedOver.Reason); Assert.Null(basicNestedOver.Argument); Assert.Equal(inflight, basicNestedOver.Ledger);
            Assert.Equal(raw, File.ReadAllText(path));
            Assert.Equal(raw, File.ReadAllText(path));
            Assert.Equal(raw, File.ReadAllText(path)); var clipped = overlong[..CyclicStoryRewardClaimArgumentCodec.MaxDocumentedArgumentJsonLength]; Assert.Equal(CyclicStoryRewardClaimArgumentStatus.Ready, coordinator.ReviewDocumentedArgumentJson(7, clipped, On, Green(), Period).Status); Assert.Equal(raw, File.ReadAllText(path));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Documented_argument_json_parse_serialize_roundtrip_is_idempotent_and_valid_with_updates_preserve_record_equality()
    {
        var input = "{ \"orderIdx\" : 12 , \"batchId\" : 345 }"; Assert.True(CyclicStoryRewardClaimArgumentCodec.TryParseDocumentedArgumentJson(input, out var parsed, out var error)); Assert.Null(error);
        var canonical = CyclicStoryRewardClaimArgumentCodec.SerializeDocumentedArgumentJson(parsed!); Assert.Equal("{\"batchId\":345,\"orderIdx\":12}", canonical);
        Assert.True(CyclicStoryRewardClaimArgumentCodec.TryParseDocumentedArgumentJson(canonical, out var again, out var errorAgain)); Assert.Null(errorAgain); Assert.Equal(parsed, again); Assert.Equal(canonical, again!.ToDocumentedArgumentJson());
        var updated = parsed! with { OrderIdx = 13 }; Assert.Equal(new CyclicStoryRewardClaimArgument(345, 13), updated); Assert.Equal(new CyclicStoryRewardClaimArgument(345, 12), parsed); Assert.Equal("{\"batchId\":345,\"orderIdx\":13}", updated.ToDocumentedArgumentJson());
        var reparsed = new CyclicStoryRewardClaimArgument(345, 13); Assert.Equal(updated, reparsed); Assert.Equal(updated.GetHashCode(), reparsed.GetHashCode());
    }

    [Fact]
    public void Documented_argument_normalizer_emits_canonical_json_or_propagates_parser_error_without_side_effects()
    {
        Assert.True(CyclicStoryRewardClaimArgumentCodec.TryNormalizeDocumentedArgumentJson(" { \"orderIdx\" : 12 , \"batchId\" : 345 } ", out var normalized, out var error)); Assert.Null(error); Assert.Equal("{\"batchId\":345,\"orderIdx\":12}", normalized);
        Assert.True(CyclicStoryRewardClaimArgumentCodec.TryNormalizeDocumentedArgumentJson(normalized, out var again, out var secondError)); Assert.Null(secondError); Assert.Equal(normalized, again);
        foreach (var bad in new (string? Json, string Reason)[] { (null, "cyclic-story-argument-json-empty"), ("{broken", "cyclic-story-argument-json-invalid"), ("[1,2]", "cyclic-story-argument-json-object-required"), ("{\"batchId\":1,\"orderIdx\":0,\"extra\":1}", "cyclic-story-argument-json-unexpected-field"), ("{\"batchId\":1,\"orderIdx\":-1}", "cyclic-story-argument-json-order-invalid") }) { Assert.False(CyclicStoryRewardClaimArgumentCodec.TryNormalizeDocumentedArgumentJson(bad.Json, out var rejected, out var reason)); Assert.Null(rejected); Assert.Equal(bad.Reason, reason); }
        var tooLong = "{\"batchId\":1,\"orderIdx\":0}" + new string(' ', CyclicStoryRewardClaimArgumentCodec.MaxDocumentedArgumentJsonLength); Assert.False(CyclicStoryRewardClaimArgumentCodec.TryNormalizeDocumentedArgumentJson(tooLong, out var longRejected, out var longReason)); Assert.Null(longRejected); Assert.Equal("cyclic-story-argument-json-too-long", longReason);
        Assert.True(CyclicStoryRewardClaimArgumentCodec.TryNormalizeDocumentedArgumentJson("{\"orderIdx\":9223372036854775807,\"batchId\":9223372036854775807}", out var maxNormalized, out var maxError)); Assert.Null(maxError); Assert.Equal("{\"batchId\":9223372036854775807,\"orderIdx\":9223372036854775807}", maxNormalized);
        var core = "{\"batchId\":1,\"orderIdx\":0}"; var padded4096 = core.PadLeft(CyclicStoryRewardClaimArgumentCodec.MaxDocumentedArgumentJsonLength); Assert.Equal(4096, padded4096.Length); Assert.True(CyclicStoryRewardClaimArgumentCodec.TryNormalizeDocumentedArgumentJson(padded4096, out var cappedNormalized, out var cappedError)); Assert.Null(cappedError); Assert.Equal("{\"batchId\":1,\"orderIdx\":0}", cappedNormalized);
        var padded4097 = core.PadLeft(CyclicStoryRewardClaimArgumentCodec.MaxDocumentedArgumentJsonLength + 1); Assert.False(CyclicStoryRewardClaimArgumentCodec.TryNormalizeDocumentedArgumentJson(padded4097, out var cappedRejected, out var cappedReason)); Assert.Null(cappedRejected); Assert.Equal("cyclic-story-argument-json-too-long", cappedReason);
    }

    [Fact]
    public void Validated_story_argument_record_keeps_deconstruction_and_named_property_mapping_for_exact_documented_fields()
    {
        var argument = new CyclicStoryRewardClaimArgument(99, 7);
        var (batchId, orderIdx) = argument; Assert.Equal(99, batchId); Assert.Equal(7, orderIdx); Assert.Equal(argument.BatchId, batchId); Assert.Equal(argument.OrderIdx, orderIdx);
        argument.Deconstruct(out var explicitBatch, out var explicitOrder); Assert.Equal(99, explicitBatch); Assert.Equal(7, explicitOrder);
        var changed = argument with { OrderIdx = 8 }; Assert.Equal(99, changed.BatchId); Assert.Equal(8, changed.OrderIdx); var (changedBatch, changedOrder) = changed; Assert.Equal(99, changedBatch); Assert.Equal(8, changedOrder); Assert.Equal(7, argument.OrderIdx);
    }

    [Fact]
    public void End_to_end_local_flow_prepare_json_review_normalize_and_explicit_settlement_preserve_read_only_checks_before_the_outcome()
    {
        var root = TempDir(); var path = Path.Combine(root, "attempts.json");
        try
        {
            var store = new CyclicStoryAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = new CyclicStoryAttemptCoordinator(store); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, coordinator.AdmitAndReserveFirst(7, On, Green(), Period).Status); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, coordinator.MarkInFlightIfStillEligible(7, On, Green(), Period).Status); var inflight = coordinator.Inspect().Ledger; var raw = File.ReadAllText(path);
            var prepared = coordinator.PrepareRewardClaimArgument(7, On, Green(), Period); Assert.Equal(CyclicStoryRewardClaimArgumentStatus.Ready, prepared.Status); var argument = Assert.IsType<CyclicStoryRewardClaimArgument>(prepared.Argument); var json = argument.ToDocumentedArgumentJson(); Assert.Equal("{\"batchId\":99,\"orderIdx\":0}", json);
            var matched = coordinator.ReviewDocumentedArgumentJson(7, json, On, Green(), Period); Assert.Equal(CyclicStoryRewardClaimArgumentStatus.Ready, matched.Status); Assert.Equal(argument, matched.Argument); Assert.Equal(inflight, matched.Ledger);
            Assert.True(CyclicStoryRewardClaimArgumentCodec.TryNormalizeDocumentedArgumentJson(" " + json + " ", out var normalized, out var normalizeError)); Assert.Null(normalizeError); Assert.Equal(json, normalized); Assert.Equal(CyclicStoryRewardClaimArgumentStatus.Ready, coordinator.ReviewDocumentedArgumentJson(7, normalized, On, Green(), Period).Status);
            Assert.Equal(raw, File.ReadAllText(path)); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Rejected, coordinator.SettleInFlight(99, CyclicStoryAttemptOutcome.Confirmed).Status); Assert.Equal(raw, File.ReadAllText(path));
            var settled = coordinator.SettleInFlight(7, CyclicStoryAttemptOutcome.Confirmed); Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, settled.Status); var terminal = Assert.IsType<CyclicStoryAttemptLedger>(settled.Ledger); Assert.Equal(CyclicStoryAttemptPhase.Confirmed, Assert.Single(terminal.Entries).Phase); Assert.Equal(terminal, coordinator.Inspect().Ledger); var terminalRaw = File.ReadAllText(path); Assert.NotEqual(raw, terminalRaw);
            var after = coordinator.ReviewInFlightContinuation(7, On, Green(), Period); Assert.False(after.Eligible); Assert.Equal("cyclic-story-attempt-not-inflight", after.Reason); Assert.Equal(terminal, after.Ledger); Assert.Equal("cyclic-story-attempt-not-inflight", coordinator.PrepareRewardClaimArgument(7, On, Green(), Period).Reason); Assert.Equal(terminalRaw, File.ReadAllText(path));
            Assert.Equal("attempts.json", Path.GetFileName(Assert.Single(Directory.GetFiles(root), f => !f.EndsWith(".lock", StringComparison.Ordinal)))); Assert.True(PersistentLockReleasedProbe.IsReleased(path)); Assert.Empty(Directory.GetFiles(root, "*.tmp"));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Normalizer_propagates_max_depth_type_failure_and_parse_depth_failure_without_output_or_side_effects()
    {
        Assert.False(CyclicStoryRewardClaimArgumentCodec.TryNormalizeDocumentedArgumentJson("{\"batchId\":[[[1]]],\"orderIdx\":0}", out var typeRejected, out var typeReason)); Assert.Null(typeRejected); Assert.Equal("cyclic-story-argument-json-batch-invalid", typeReason);
        Assert.False(CyclicStoryRewardClaimArgumentCodec.TryNormalizeDocumentedArgumentJson("{\"batchId\":[[[[1]]]],\"orderIdx\":0}", out var depthRejected, out var depthReason)); Assert.Null(depthRejected); Assert.Equal("cyclic-story-argument-json-invalid", depthReason);
        Assert.False(CyclicStoryRewardClaimArgumentCodec.TryNormalizeDocumentedArgumentJson("{\"batchId\":99,\"orderIdx\":0,\"extra\":{\"a\":[1,2]}}", out var extraRejected, out var extraReason)); Assert.Null(extraRejected); Assert.Equal("cyclic-story-argument-json-unexpected-field", extraReason);
        Assert.False(CyclicStoryRewardClaimArgumentCodec.TryNormalizeDocumentedArgumentJson("{\"batchId\":99,\"orderIdx\":0,\"extra\":[[[[1]]]]}", out var deepExtraRejected, out var deepExtraReason)); Assert.Null(deepExtraRejected); Assert.Equal("cyclic-story-argument-json-invalid", deepExtraReason);
        Assert.True(CyclicStoryRewardClaimArgumentCodec.TryNormalizeDocumentedArgumentJson(" { \"orderIdx\" : 4 , \"batchId\" : 99 } ", out var normalized, out var error)); Assert.Null(error); Assert.Equal("{\"batchId\":99,\"orderIdx\":4}", normalized);
    }
}