using System.Collections.Immutable;
using System.Reflection;
using System.Text.Json;
using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Rules.Tests;

public sealed class CyclicNoteRewardClaimWireRulesTests
{
    private static readonly CyclicNoteRewardPolicy On = new(true);
    private static readonly string Period = " note day ";
    private static CyclicNoteTaskSlot S(long id, CyclicNoteFact claimed = CyclicNoteFact.No, CyclicNoteFact done = CyclicNoteFact.Yes, CyclicNoteFact ready = CyclicNoteFact.Yes) => new(id, done, ready, claimed);
    private static CyclicNoteRewardReadModel Model(params CyclicNoteTaskSlot[] slots) => new(true, 4002, 2, 99, true, true, true, true, true, slots.ToImmutableArray());
    private static CyclicNoteRewardReadModel Before() => Model(S(11), S(22, done: CyclicNoteFact.No), S(33));
    private static CyclicNoteRewardReadModel After() => Model(S(11, claimed: CyclicNoteFact.Yes), S(22, done: CyclicNoteFact.No), S(33));
    private static CyclicNoteAttemptKey K(long task = 11) => new(99, Period, task);
    private static CyclicNoteAttemptLedger InFlight(long attemptId = 7) => CyclicNoteAttemptRules.MarkInFlight(CyclicNoteAttemptRules.Reserve(CyclicNoteAttemptLedger.Empty, attemptId, K()).State, attemptId).State;
    private static CyclicNoteRewardClaimWireView Wire(CyclicNoteAttemptLedger? ledger = null, long id = 7, CyclicNoteRewardPolicy? policy = null, CyclicNoteRewardReadModel? model = null, string? period = null) => CyclicNoteRewardClaimWireRules.BuildArgument(ledger ?? InFlight(), id, policy ?? On, model ?? Before(), period ?? Period);
    private static void AssertNo(CyclicNoteRewardClaimWireView v, string reason) { Assert.False(v.Ready); Assert.Equal(reason, v.Reason); Assert.Null(v.Request); Assert.Null(v.InterfaceName); Assert.Null(v.ArgumentJson); }

    [Fact]
    public void Eligible_inflight_builds_only_documented_exact_interface_and_batch_task_argument_without_mutating_state()
    {
        var ledger = InFlight(); var entries = ledger.Entries; var view = Wire(ledger); Assert.True(view.Ready); Assert.Equal("cyclic-note-claim-wire-argument-ready", view.Reason);
        Assert.Equal("gs.actCyclicNote.recvTaskRwd", view.InterfaceName); Assert.Equal("gs.actCyclicNote.recvTaskRwd", CyclicNoteRewardClaimWireRules.InterfaceName); Assert.Equal("{\"batchId\":99,\"taskId\":11}", view.ArgumentJson);
        using var parsed = JsonDocument.Parse(view.ArgumentJson!); Assert.Equal(JsonValueKind.Object, parsed.RootElement.ValueKind); var properties = parsed.RootElement.EnumerateObject().ToArray(); Assert.Equal(2, properties.Length);
        Assert.Equal("batchId", properties[0].Name); Assert.Equal(99, properties[0].Value.GetInt64()); Assert.Equal("taskId", properties[1].Name); Assert.Equal(11, properties[1].Value.GetInt64());
        Assert.Equal(new CyclicNoteRewardClaimRequest(7, 99, 11, Period), view.Request); Assert.Equal(entries, ledger.Entries); Assert.Equal(CyclicNoteAttemptPhase.InFlight, Assert.Single(ledger.Entries).Phase);
        var reordered = Model(S(33), S(11), S(22, done: CyclicNoteFact.No)); Assert.Equal(view, Wire(ledger, model: reordered)); Assert.Equal(entries, ledger.Entries);
    }

    [Fact]
    public void Invalid_missing_noninflight_and_ineligible_fresh_inputs_never_emit_interface_or_argument()
    {
        AssertNo(CyclicNoteRewardClaimWireRules.BuildArgument(null, 7, On, Before(), Period), "cyclic-note-claim-request-attempt-state-invalid"); AssertNo(CyclicNoteRewardClaimWireRules.BuildArgument(new(default), 7, On, Before(), Period), "cyclic-note-claim-request-attempt-state-invalid");
        AssertNo(Wire(CyclicNoteAttemptLedger.Empty), "cyclic-note-claim-request-attempt-not-found"); AssertNo(Wire(id: 99), "cyclic-note-claim-request-attempt-not-found");
        var pending = CyclicNoteAttemptRules.Reserve(CyclicNoteAttemptLedger.Empty, 7, K()).State; AssertNo(Wire(pending), "cyclic-note-claim-request-attempt-not-inflight"); var inflight = InFlight();
        foreach (var outcome in new[] { CyclicNoteAttemptOutcome.Confirmed, CyclicNoteAttemptOutcome.BusinessRejected, CyclicNoteAttemptOutcome.Unknown }) AssertNo(Wire(CyclicNoteAttemptRules.SettleInFlight(inflight, 7, outcome).State), "cyclic-note-claim-request-attempt-not-inflight");
        AssertNo(Wire(policy: new(false)), "cyclic-note-reward-disabled"); AssertNo(CyclicNoteRewardClaimWireRules.BuildArgument(inflight, 7, null, Before(), Period), "cyclic-note-reward-policy-missing"); AssertNo(CyclicNoteRewardClaimWireRules.BuildArgument(inflight, 7, On, null, Period), "cyclic-note-reward-model-missing");
        AssertNo(Wire(model: Before() with { Phase = 1 }), "cyclic-note-phase-not-active"); AssertNo(Wire(model: Before() with { RecvMapReadable = false }), "cyclic-note-recv-map-unreadable"); AssertNo(Wire(period: "\t"), "cyclic-note-admission-period-invalid");
        AssertNo(Wire(model: Before() with { BatchId = 100 }), "cyclic-note-dispatch-target-mismatch"); AssertNo(Wire(period: "other-day"), "cyclic-note-dispatch-target-mismatch"); AssertNo(Wire(model: After()), "cyclic-note-dispatch-target-not-claimable");
        Assert.Equal(CyclicNoteAttemptPhase.InFlight, Assert.Single(inflight.Entries).Phase); Assert.Equal(CyclicNoteAttemptPhase.Pending, Assert.Single(pending.Entries).Phase);
    }

    [Fact]
    public void Wire_view_is_an_immutable_argument_projection_not_a_signed_frame_and_contains_no_local_correlation_fields_or_send_methods()
    {
        var ledger = InFlight(); var view = Wire(ledger); var raw = ledger.Entries;
        Assert.DoesNotContain("attemptId", view.ArgumentJson, StringComparison.OrdinalIgnoreCase); Assert.DoesNotContain("periodKey", view.ArgumentJson, StringComparison.OrdinalIgnoreCase); Assert.DoesNotContain("sign", view.ArgumentJson, StringComparison.OrdinalIgnoreCase); Assert.DoesNotContain("token", view.ArgumentJson, StringComparison.OrdinalIgnoreCase); Assert.DoesNotContain("note day", view.ArgumentJson);
        Assert.Equal(view, Wire(ledger)); Assert.Equal(raw, ledger.Entries); var failed = Wire(model: After()); AssertNo(failed, "cyclic-note-dispatch-target-not-claimable"); Assert.Equal("{\"batchId\":99,\"taskId\":11}", view.ArgumentJson);
        var methods = typeof(CyclicNoteRewardClaimWireRules).GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly); Assert.Equal("BuildArgument", Assert.Single(methods).Name); var declared = methods.Select(m => m.Name).ToArray(); Assert.DoesNotContain("Send", string.Concat(declared), StringComparison.OrdinalIgnoreCase); Assert.DoesNotContain("Sign", string.Concat(declared), StringComparison.OrdinalIgnoreCase); Assert.DoesNotContain("Enter", string.Concat(declared), StringComparison.OrdinalIgnoreCase);
        var fields = typeof(CyclicNoteRewardClaimWireView).GetProperties(); Assert.Equal(5, fields.Length); Assert.Equal("Ready", fields[0].Name); Assert.Equal("Reason", fields[1].Name); Assert.Equal("Request", fields[2].Name); Assert.Equal("InterfaceName", fields[3].Name); Assert.Equal("ArgumentJson", fields[4].Name);
    }
}