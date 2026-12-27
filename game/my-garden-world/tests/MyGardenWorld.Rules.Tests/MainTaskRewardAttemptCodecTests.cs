using System.Text.Json;
using MyGardenWorld.Rules.PalaceOrders;

namespace MyGardenWorld.Rules.Tests;

public sealed class MainTaskRewardAttemptCodecTests
{
    private static MainTaskRewardAttemptLedgerState Ledger(params (long Task, MainTaskRewardRoundOutcome Outcome)[] items)
    {
        var state = MainTaskRewardAttemptLedgerState.Empty; foreach (var (task, outcome) in items) state = MainTaskRewardAttemptRules.Settle(MainTaskRewardAttemptRules.MarkInFlight(MainTaskRewardAttemptRules.Reserve(state, task).State).State, outcome).State; return state;
    }

    [Fact]
    public void Version_one_roundtrips_empty_sorted_confirmed_rejected_and_active_entries_exactly()
    {
        var empty = MainTaskRewardAttemptLedgerState.Empty; Assert.Equal("{\"version\":1,\"entries\":[]}", MainTaskRewardAttemptCodec.Serialize(empty)); Assert.True(MainTaskRewardAttemptCodec.TryDeserialize("{\"version\":1,\"entries\":[]}", out var readEmpty, out var er)); Assert.Null(er); Assert.Equal(empty.Entries, readEmpty!.Entries);
        var confirmed = Ledger((30, MainTaskRewardRoundOutcome.Confirmed), (5, MainTaskRewardRoundOutcome.BusinessRejected)); Assert.Equal(new long[] { 5, 30 }, confirmed.Entries.Select(x => x.TaskId)); var pending = MainTaskRewardAttemptRules.Reserve(confirmed, 7).State!;
        var states = new[] { Ledger((30, MainTaskRewardRoundOutcome.Confirmed)), Ledger((30, MainTaskRewardRoundOutcome.BusinessRejected)), pending, MainTaskRewardAttemptRules.MarkInFlight(pending).State, MainTaskRewardAttemptRules.Settle(MainTaskRewardAttemptRules.MarkInFlight(pending).State, MainTaskRewardRoundOutcome.Unknown).State };
        foreach (var state in states)
        {
            var json = MainTaskRewardAttemptCodec.Serialize(state); Assert.True(MainTaskRewardAttemptCodec.TryDeserialize(json, out var read, out var error)); Assert.Null(error); Assert.Equal(state.Entries, read!.Entries);
            using var doc = JsonDocument.Parse(json); Assert.Equal(2, doc.RootElement.EnumerateObject().Count()); Assert.Equal(1, doc.RootElement.GetProperty("version").GetInt32()); Assert.Equal(state.Entries.Length, doc.RootElement.GetProperty("entries").GetArrayLength()); foreach (var item in doc.RootElement.GetProperty("entries").EnumerateArray()) Assert.Equal(2, item.EnumerateObject().Count());
        }
        Assert.Equal("{\"version\":1,\"entries\":[{\"taskId\":5,\"phase\":3},{\"taskId\":30,\"phase\":2}]}", MainTaskRewardAttemptCodec.Serialize(confirmed));
    }

    [Fact]
    public void Empty_syntax_root_shape_duplicate_unknown_or_mistyped_entries_are_rejected()
    {
        foreach (var text in new string?[] { null, "", " \t" }) { Assert.False(MainTaskRewardAttemptCodec.TryDeserialize(text, out var s, out var e)); Assert.Equal("main-task-attempt-json-empty", e); Assert.Null(s); }
        foreach (var text in new[] { "{", "{\"version\":1} trailing" }) { Assert.False(MainTaskRewardAttemptCodec.TryDeserialize(text, out _, out var e)); Assert.Equal("main-task-attempt-json-invalid", e); }
        foreach (var text in new[] { "null", "[]", "1", "\"x\"", "{}" }) { Assert.False(MainTaskRewardAttemptCodec.TryDeserialize(text, out _, out var e)); Assert.Equal("main-task-attempt-schema-invalid", e); }
        var v = "{\"version\":1,\"entries\":[{\"taskId\":5,\"phase\":2}]}";
        var bads = new[] { v.Replace("\"version\":1,", "\"version\":1,\"version\":1,"), v.Replace("\"version\":1,", "\"version\":1,\"extra\":null,"), v.Replace("\"entries\":[", "\"entries\":null,\"was\":["), v.Replace("\"taskId\":5", "\"taskId\":\"5\""), v.Replace("\"taskId\":5", "\"taskId\":5.0"), v.Replace("\"phase\":2", "\"phase\":\"2\""), v.Replace("\"phase\":2", "\"phase\":2.5"),
            v.Replace("\"entries\":[{\"taskId\":5,\"phase\":2}]", "\"entries\":[null]"), v.Replace("\"entries\":[{\"taskId\":5,\"phase\":2}]", "\"entries\":[{\"taskId\":5}]"), v.Replace("\"entries\":[{\"taskId\":5,\"phase\":2}]", "\"entries\":[{\"taskId\":5,\"phase\":2,\"taskId\":5}]"), v.Replace("\"entries\":[{\"taskId\":5,\"phase\":2}]", "\"entries\":[{\"taskId\":5,\"phase\":2,\"extra\":null}]") };
        foreach (var text in bads) { Assert.False(MainTaskRewardAttemptCodec.TryDeserialize(text, out var s, out var e)); Assert.Equal("main-task-attempt-schema-invalid", e); Assert.Null(s); }
    }

    [Fact]
    public void Version_order_duplicates_phase_domain_budget_or_unresolved_shape_errors_and_invalid_serialization_are_rejected()
    {
        foreach (var version in new[] { "0", "2", "-1" }) { Assert.False(MainTaskRewardAttemptCodec.TryDeserialize("{\"version\":" + version + ",\"entries\":[]}", out _, out var versionError)); Assert.Equal("main-task-attempt-version-unsupported", versionError); }
        Assert.False(MainTaskRewardAttemptCodec.TryDeserialize("{\"version\":2147483648,\"entries\":[]}", out _, out var versionOverflow)); Assert.Equal("main-task-attempt-schema-invalid", versionOverflow);
        var semantic = new[] { "{\"version\":1,\"entries\":[{\"taskId\":5,\"phase\":99}]}", "{\"version\":1,\"entries\":[{\"taskId\":5,\"phase\":-1}]}", "{\"version\":1,\"entries\":[{\"taskId\":0,\"phase\":0}]}", "{\"version\":1,\"entries\":[{\"taskId\":-1,\"phase\":2}]}",
            "{\"version\":1,\"entries\":[{\"taskId\":5,\"phase\":2},{\"taskId\":5,\"phase\":2}]}", "{\"version\":1,\"entries\":[{\"taskId\":30,\"phase\":2},{\"taskId\":5,\"phase\":2}]}", "{\"version\":1,\"entries\":[{\"taskId\":5,\"phase\":0},{\"taskId\":6,\"phase\":1}]}", "{\"version\":1,\"entries\":[{\"taskId\":5,\"phase\":0},{\"taskId\":6,\"phase\":4}]}",
            "{\"version\":1,\"entries\":[" + string.Join(",", Enumerable.Range(1, 11).Select(i => $"{{\"taskId\":{i},\"phase\":2}}")) + "]}", "{\"version\":1,\"entries\":[{\"taskId\":9223372036854775808,\"phase\":2}]}" };
        foreach (var text in semantic.Take(9)) { Assert.False(MainTaskRewardAttemptCodec.TryDeserialize(text, out var s, out var semanticError)); Assert.Equal("main-task-attempt-state-invalid", semanticError); Assert.Null(s); }
        Assert.False(MainTaskRewardAttemptCodec.TryDeserialize(semantic[9], out _, out var overflow)); Assert.Equal("main-task-attempt-schema-invalid", overflow);
        Assert.Throws<ArgumentException>(() => MainTaskRewardAttemptCodec.Serialize(null)); Assert.Throws<ArgumentException>(() => MainTaskRewardAttemptCodec.Serialize(new(default))); Assert.Throws<ArgumentException>(() => MainTaskRewardAttemptCodec.Serialize(new([new(5, MainTaskAttemptPhase.Pending), new(6, MainTaskAttemptPhase.InFlight)])));
    }
}
