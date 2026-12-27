using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Rules.Tests;

public sealed class CyclicNoteAttemptCodecTests
{
    private const string EmptyJson = "{\"version\":1,\"entries\":[]}";
    private static CyclicNoteAttemptKey K(long task = 11, string period = "day-1", long batch = 99) => new(batch, period, task);
    private static CyclicNoteAttemptLedger Confirmed(long id = 1, CyclicNoteAttemptKey? key = null)
    {
        var pending = CyclicNoteAttemptRules.Reserve(CyclicNoteAttemptLedger.Empty, id, key ?? K()).State;
        var inFlight = CyclicNoteAttemptRules.MarkInFlight(pending, id).State;
        return CyclicNoteAttemptRules.SettleInFlight(inFlight, id, CyclicNoteAttemptOutcome.Confirmed).State;
    }
    private static string Json(string items) => EmptyJson.Replace("\"entries\":[]", "\"entries\":[" + items + "]");

    [Fact]
    public void Version_one_roundtrips_empty_and_confirmed_plus_pending_exact_json_with_long_max_boundaries()
    {
        Assert.Equal(EmptyJson, CyclicNoteAttemptCodec.Serialize(CyclicNoteAttemptLedger.Empty)); Assert.True(CyclicNoteAttemptCodec.TryDeserialize(EmptyJson, out var empty, out var error)); Assert.Null(error); Assert.Equal(CyclicNoteAttemptLedger.Empty, empty); Assert.Empty(empty!.Entries);
        var state = CyclicNoteAttemptRules.Reserve(Confirmed(), 5, K(task: 22, period: "day-2", batch: 100)).State;
        const string expected = "{\"version\":1,\"entries\":[{\"attemptId\":1,\"batchId\":99,\"periodKey\":\"day-1\",\"taskId\":11,\"phase\":3},{\"attemptId\":5,\"batchId\":100,\"periodKey\":\"day-2\",\"taskId\":22,\"phase\":1}]}";
        var json = CyclicNoteAttemptCodec.Serialize(state); Assert.Equal(expected, json); Assert.True(CyclicNoteAttemptCodec.TryDeserialize(json, out var read, out error)); Assert.Null(error); Assert.Equal(state, read); Assert.Equal(state.GetHashCode(), read!.GetHashCode());
        var boundary = CyclicNoteAttemptRules.Reserve(CyclicNoteAttemptLedger.Empty, long.MaxValue, K(task: long.MaxValue, period: " long ", batch: long.MaxValue)).State; var boundaryJson = CyclicNoteAttemptCodec.Serialize(boundary);
        Assert.Contains("\"attemptId\":9223372036854775807", boundaryJson); Assert.Contains("\"batchId\":9223372036854775807", boundaryJson); Assert.Contains("\"taskId\":9223372036854775807", boundaryJson); Assert.Contains("\"periodKey\":\" long \"", boundaryJson);
        Assert.True(CyclicNoteAttemptCodec.TryDeserialize(boundaryJson, out var boundaryRead, out error)); Assert.Null(error); Assert.Equal(boundary, boundaryRead); Assert.Equal(K(task: long.MaxValue, period: " long ", batch: long.MaxValue), boundaryRead!.Entries.Single().Key);
        using var doc = System.Text.Json.JsonDocument.Parse(boundaryJson); Assert.Equal(2, doc.RootElement.EnumerateObject().Count()); Assert.Equal(1, doc.RootElement.GetProperty("version").GetInt32()); Assert.Single(doc.RootElement.GetProperty("entries").EnumerateArray());
    }

    [Fact]
    public void Opaque_period_strings_with_unicode_controls_case_and_spaces_roundtrip_while_blank_periods_fail_state_validation()
    {
        var period = "周期🙂\nline\t尾"; var state = CyclicNoteAttemptRules.Reserve(CyclicNoteAttemptLedger.Empty, 7, K(task: 3, period: period, batch: 9)).State;
        var json = CyclicNoteAttemptCodec.Serialize(state); Assert.True(CyclicNoteAttemptCodec.TryDeserialize(json, out var read, out var error)); Assert.Null(error); Assert.Equal(state, read); Assert.Equal(period, read!.Entries.Single().Key.PeriodKey);
        Assert.NotEqual(K(period: "day-1"), K(period: "DAY-1")); var casedJson = CyclicNoteAttemptCodec.Serialize(CyclicNoteAttemptRules.Reserve(CyclicNoteAttemptLedger.Empty, 1, K(period: "DAY-1")).State); Assert.True(CyclicNoteAttemptCodec.TryDeserialize(casedJson, out var cased, out error)); Assert.Null(error); Assert.Equal("DAY-1", cased!.Entries.Single().Key.PeriodKey);
        var spaced = CyclicNoteAttemptCodec.Serialize(CyclicNoteAttemptRules.Reserve(CyclicNoteAttemptLedger.Empty, 1, K(period: " day-1 ")).State); Assert.True(CyclicNoteAttemptCodec.TryDeserialize(spaced, out var spacedRead, out error)); Assert.Null(error); Assert.Equal(" day-1 ", spacedRead!.Entries.Single().Key.PeriodKey);
        var item = "{\"attemptId\":1,\"batchId\":99,\"periodKey\":\"day-1\",\"taskId\":11,\"phase\":1}";
        foreach (var periodJson in new[] { "\"\"", "\"   \"", "\" \\t\"", "\"\\u00a0\"" })
        {
            var text = Json(item.Replace("\"periodKey\":\"day-1\"", "\"periodKey\":" + periodJson)); Assert.False(CyclicNoteAttemptCodec.TryDeserialize(text, out var badState, out error)); Assert.Equal("cyclic-note-attempt-state-invalid", error); Assert.Null(badState);
        }
    }

    [Fact]
    public void Empty_syntax_schema_version_and_field_errors_fail_closed_without_partial_ledger()
    {
        foreach (var text in new string?[] { null, "", "  \t" }) { Assert.False(CyclicNoteAttemptCodec.TryDeserialize(text, out var state, out var error)); Assert.Equal("cyclic-note-attempt-json-empty", error); Assert.Null(state); }
        foreach (var text in new[] { "{", EmptyJson + " trailing", "{\"version\":1,\"entries\":[}" }) { Assert.False(CyclicNoteAttemptCodec.TryDeserialize(text, out _, out var error)); Assert.Equal("cyclic-note-attempt-json-invalid", error); }
        foreach (var text in new[] { "null", "[]", "1", "\"x\"", "{}" }) { Assert.False(CyclicNoteAttemptCodec.TryDeserialize(text, out _, out var error)); Assert.Equal("cyclic-note-attempt-schema-invalid", error); }
        foreach (var text in new[] { EmptyJson.Replace("\"version\":1", "\"version\":1,\"version\":1"), EmptyJson.Replace("\"version\":1", "\"version\":1,\"extra\":null"), EmptyJson.Replace("\"version\":1", "\"version\":\"1\""), EmptyJson.Replace("\"version\":1", "\"version\":1.0"), EmptyJson.Replace("\"entries\":[]", "\"entries\":{}"), EmptyJson.Replace("\"entries\":[]", "\"entries\":[],\"entries\":[]") }) { Assert.False(CyclicNoteAttemptCodec.TryDeserialize(text, out var state, out var error)); Assert.Equal("cyclic-note-attempt-schema-invalid", error); Assert.Null(state); }
        var good = "{\"attemptId\":1,\"batchId\":99,\"periodKey\":\"day-1\",\"taskId\":11,\"phase\":1}";
        foreach (var item in new[] { "null", "[]", "{}", good.Replace("\"attemptId\":1", "\"attemptId\":\"1\""), good.Replace("\"attemptId\":1", "\"attemptId\":1.0"), good.Replace("\"attemptId\":1", "\"attemptId\":1,\"attemptId\":1"), good.Replace("\"attemptId\":1", "\"attemptId\":1,\"extra\":0"), good.Replace(",\"batchId\":99", ""), good.Replace("\"periodKey\":\"day-1\"", "\"periodKey\":null"), good.Replace("\"periodKey\":\"day-1\"", "\"periodKey\":99"), good.Replace("\"taskId\":11", "\"taskId\":\"11\""), good.Replace("\"taskId\":11", "\"taskId\":11.5"), good.Replace("\"phase\":1", "\"phase\":true") }) { Assert.False(CyclicNoteAttemptCodec.TryDeserialize(Json(item), out var state, out var error)); Assert.Equal("cyclic-note-attempt-schema-invalid", error); Assert.Null(state); }
        foreach (var version in new[] { "0", "-1", "3", "2147483648" }) { Assert.False(CyclicNoteAttemptCodec.TryDeserialize(EmptyJson.Replace("\"version\":1", "\"version\":" + version), out _, out var error)); Assert.Equal(version == "2147483648" ? "cyclic-note-attempt-schema-invalid" : "cyclic-note-attempt-version-unsupported", error); }
    }

    [Fact]
    public void Schema_valid_but_invalid_state_and_nonroundtrippable_serialize_inputs_are_rejected()
    {
        var good = "{\"attemptId\":1,\"batchId\":99,\"periodKey\":\"day-1\",\"taskId\":11,\"phase\":1}";
        var pending = good; var confirmed = good.Replace("\"phase\":1", "\"phase\":3"); var secondPending = good.Replace("\"attemptId\":1", "\"attemptId\":2").Replace("\"taskId\":11", "\"taskId\":12");
        var badStates = new[] { Json(good.Replace("\"attemptId\":1", "\"attemptId\":0")), Json(good.Replace("\"batchId\":99", "\"batchId\":0")), Json(good.Replace("\"taskId\":11", "\"taskId\":0")), Json(good.Replace("\"phase\":1", "\"phase\":0")), Json(good.Replace("\"phase\":1", "\"phase\":6")), Json(pending + "," + pending.Replace("\"phase\":1", "\"phase\":3")), Json(confirmed + "," + pending), Json(pending + "," + secondPending), Json(pending + "," + pending), Json(confirmed.Replace("\"attemptId\":1", "\"attemptId\":2") + "," + confirmed) };
        foreach (var json in badStates) { Assert.False(CyclicNoteAttemptCodec.TryDeserialize(json, out var state, out var error)); Assert.Equal("cyclic-note-attempt-state-invalid", error); Assert.Null(state); }
        Assert.False(CyclicNoteAttemptCodec.TryDeserialize(Json(good.Replace("\"attemptId\":1", "\"attemptId\":9223372036854775808")), out _, out var overflowAttempt)); Assert.Equal("cyclic-note-attempt-schema-invalid", overflowAttempt);
        Assert.False(CyclicNoteAttemptCodec.TryDeserialize(Json(good.Replace("\"taskId\":11", "\"taskId\":-9223372036854775809")), out _, out var overflowTask)); Assert.Equal("cyclic-note-attempt-schema-invalid", overflowTask);
        var valid = Confirmed(); Assert.Throws<ArgumentException>(() => CyclicNoteAttemptCodec.Serialize(null)); Assert.Throws<ArgumentException>(() => CyclicNoteAttemptCodec.Serialize(new CyclicNoteAttemptLedger(default)));
        Assert.Throws<ArgumentException>(() => CyclicNoteAttemptCodec.Serialize(valid with { Entries = valid.Entries.Add(valid.Entries[0] with { AttemptId = 0 }) }));
        Assert.Throws<ArgumentException>(() => CyclicNoteAttemptCodec.Serialize(valid with { Entries = valid.Entries.SetItem(0, valid.Entries[0] with { Phase = (CyclicNoteAttemptPhase)9 }) }));
        Assert.Throws<ArgumentException>(() => CyclicNoteAttemptCodec.Serialize(valid with { Entries = valid.Entries.SetItem(0, valid.Entries[0] with { Key = K(period: "") }) }));
    }
}