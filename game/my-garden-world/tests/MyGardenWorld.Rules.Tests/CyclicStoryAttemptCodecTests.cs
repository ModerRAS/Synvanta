using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Rules.Tests;

public sealed class CyclicStoryAttemptCodecTests
{
    private const string EmptyJson = "{\"version\":1,\"entries\":[]}";
    private static CyclicStoryAttemptKey K(long order = 0, string period = "day-1", long batch = 99) => new(batch, period, order);
    private static CyclicStoryAttemptLedger Confirmed(long id = 1, CyclicStoryAttemptKey? key = null)
    {
        var pending = CyclicStoryAttemptRules.Reserve(CyclicStoryAttemptLedger.Empty, id, key ?? K()).State;
        var inFlight = CyclicStoryAttemptRules.MarkInFlight(pending, id).State;
        return CyclicStoryAttemptRules.SettleInFlight(inFlight, id, CyclicStoryAttemptOutcome.Confirmed).State;
    }

    [Fact]
    public void Version_one_roundtrips_empty_and_confirmed_plus_pending_exact_json_and_long_boundaries()
    {
        Assert.Equal(EmptyJson, CyclicStoryAttemptCodec.Serialize(CyclicStoryAttemptLedger.Empty));
        Assert.True(CyclicStoryAttemptCodec.TryDeserialize(EmptyJson, out var empty, out var error)); Assert.Null(error); Assert.Equal(CyclicStoryAttemptLedger.Empty, empty); Assert.Empty(empty!.Entries);
        var state = CyclicStoryAttemptRules.Reserve(Confirmed(), 5, K(order: 2, period: "day-2", batch: 100)).State;
        const string expected = "{\"version\":1,\"entries\":[{\"attemptId\":1,\"batchId\":99,\"periodKey\":\"day-1\",\"orderIdx\":0,\"phase\":3},{\"attemptId\":5,\"batchId\":100,\"periodKey\":\"day-2\",\"orderIdx\":2,\"phase\":1}]}";
        var json = CyclicStoryAttemptCodec.Serialize(state); Assert.Equal(expected, json);
        Assert.True(CyclicStoryAttemptCodec.TryDeserialize(json, out var read, out error)); Assert.Null(error); Assert.Equal(state, read); Assert.Equal(state.GetHashCode(), read!.GetHashCode());
        var boundaryKey = K(order: 0, period: " long ", batch: long.MaxValue); var pending = CyclicStoryAttemptRules.Reserve(EmptyLedger(), long.MaxValue, boundaryKey).State;
        var boundaryJson = CyclicStoryAttemptCodec.Serialize(pending); Assert.Contains("\"attemptId\":9223372036854775807", boundaryJson); Assert.Contains("\"batchId\":9223372036854775807", boundaryJson); Assert.Contains("\"periodKey\":\" long \"", boundaryJson);
        Assert.True(CyclicStoryAttemptCodec.TryDeserialize(boundaryJson, out var boundary, out error)); Assert.Null(error); Assert.Equal(pending, boundary); Assert.Equal(boundaryKey, boundary!.Entries.Single().Key);
        using var doc = System.Text.Json.JsonDocument.Parse(boundaryJson); Assert.Equal(2, doc.RootElement.EnumerateObject().Count()); Assert.Equal(1, doc.RootElement.GetProperty("version").GetInt32()); Assert.Single(doc.RootElement.GetProperty("entries").EnumerateArray());
    }

    [Fact]
    public void Period_strings_are_opaque_unicode_roundtrip_and_blank_still_schema_valid_but_state_invalid()
    {
        var period = "周期🙂\nline\t尾"; var state = CyclicStoryAttemptRules.Reserve(EmptyLedger(), 7, K(order: 3, period: period, batch: 9)).State;
        var json = CyclicStoryAttemptCodec.Serialize(state); Assert.True(CyclicStoryAttemptCodec.TryDeserialize(json, out var read, out var error)); Assert.Null(error); Assert.Equal(state, read); Assert.Equal(period, read!.Entries.Single().Key.PeriodKey);
        Assert.NotEqual(K(period: "day-1"), K(period: "DAY-1")); var otherCase = CyclicStoryAttemptCodec.Serialize(CyclicStoryAttemptRules.Reserve(EmptyLedger(), 1, K(period: "DAY-1")).State); Assert.True(CyclicStoryAttemptCodec.TryDeserialize(otherCase, out var cased, out error)); Assert.Null(error); Assert.Equal("DAY-1", cased!.Entries.Single().Key.PeriodKey);
        var item = "{\"attemptId\":1,\"batchId\":99,\"periodKey\":\"day-1\",\"orderIdx\":0,\"phase\":1}";
        foreach (var periodJson in new[] { "\"\"", "\"   \"", "\" \\t\"", "\"\\u00a0\"" })
        {
            var text = EmptyJson.Replace("\"entries\":[]", "\"entries\":[" + item.Replace("\"periodKey\":\"day-1\"", "\"periodKey\":" + periodJson) + "]");
            Assert.False(CyclicStoryAttemptCodec.TryDeserialize(text, out var stateBad, out error)); Assert.Equal("cyclic-story-attempt-state-invalid", error); Assert.Null(stateBad);
        }
        Assert.True(K(period: " day-1 ").PeriodKey.Length > K(period: "day-1").PeriodKey.Length);
    }

    [Fact]
    public void Empty_syntax_schema_version_and_field_errors_fail_closed_without_partial_ledger()
    {
        foreach (var text in new string?[] { null, "", "  \t" }) { Assert.False(CyclicStoryAttemptCodec.TryDeserialize(text, out var state, out var error)); Assert.Equal("cyclic-story-attempt-json-empty", error); Assert.Null(state); }
        foreach (var text in new[] { "{", EmptyJson + " trailing", "{\"version\":1,\"entries\":[}" }) { Assert.False(CyclicStoryAttemptCodec.TryDeserialize(text, out _, out var error)); Assert.Equal("cyclic-story-attempt-json-invalid", error); }
        foreach (var text in new[] { "null", "[]", "1", "\"x\"", "{}" }) { Assert.False(CyclicStoryAttemptCodec.TryDeserialize(text, out _, out var error)); Assert.Equal("cyclic-story-attempt-schema-invalid", error); }
        var badRoots = new[] { EmptyJson.Replace("\"version\":1", "\"version\":1,\"version\":1"), EmptyJson.Replace("\"version\":1", "\"version\":1,\"extra\":null"), EmptyJson.Replace("\"version\":1", "\"version\":\"1\""), EmptyJson.Replace("\"version\":1", "\"version\":1.0"), EmptyJson.Replace("\"entries\":[]", "\"entries\":{}"), EmptyJson.Replace("\"entries\":[]", "\"entries\":[],\"entries\":[]") };
        foreach (var text in badRoots) { Assert.False(CyclicStoryAttemptCodec.TryDeserialize(text, out var state, out var error)); Assert.Equal("cyclic-story-attempt-schema-invalid", error); Assert.Null(state); }
        var good = "{\"attemptId\":1,\"batchId\":99,\"periodKey\":\"day-1\",\"orderIdx\":0,\"phase\":1}";
        foreach (var item in new[] { "null", "[]", "{}", good.Replace("\"attemptId\":1", "\"attemptId\":\"1\""), good.Replace("\"attemptId\":1", "\"attemptId\":1.0"), good.Replace("\"attemptId\":1", "\"attemptId\":1,\"attemptId\":1"), good.Replace("\"attemptId\":1", "\"attemptId\":1,\"extra\":0"), good.Replace(",\"batchId\":99", ""), good.Replace("\"periodKey\":\"day-1\"", "\"periodKey\":null"), good.Replace("\"periodKey\":\"day-1\"", "\"periodKey\":99"), good.Replace("\"phase\":1", "\"phase\":\"1\""), good.Replace("\"orderIdx\":0", "\"orderIdx\":0.5") })
        { var text = EmptyJson.Replace("\"entries\":[]", "\"entries\":[" + item + "]"); Assert.False(CyclicStoryAttemptCodec.TryDeserialize(text, out var state, out var error)); Assert.Equal("cyclic-story-attempt-schema-invalid", error); Assert.Null(state); }
        foreach (var version in new[] { "0", "2", "-1", "2147483648" }) { Assert.False(CyclicStoryAttemptCodec.TryDeserialize(EmptyJson.Replace("\"version\":1", "\"version\":" + version), out _, out var error)); Assert.Equal(version == "2147483648" ? "cyclic-story-attempt-schema-invalid" : "cyclic-story-attempt-version-unsupported", error); }
    }

    [Fact]
    public void Schema_valid_but_invalid_state_and_nonroundtrippable_serialize_inputs_are_rejected()
    {
        var good = "{\"attemptId\":1,\"batchId\":99,\"periodKey\":\"day-1\",\"orderIdx\":0,\"phase\":1}";
        string Json(string items) => EmptyJson.Replace("\"entries\":[]", "\"entries\":[" + items + "]");
        var pending = good; var confirmed = good.Replace("\"phase\":1", "\"phase\":3"); var secondPending = good.Replace("\"attemptId\":1", "\"attemptId\":2").Replace("\"orderIdx\":0", "\"orderIdx\":1");
        var badStates = new[] { Json(good.Replace("\"attemptId\":1", "\"attemptId\":0")), Json(good.Replace("\"batchId\":99", "\"batchId\":0")), Json(good.Replace("\"orderIdx\":0", "\"orderIdx\":-1")), Json(good.Replace("\"phase\":1", "\"phase\":0")), Json(good.Replace("\"phase\":1", "\"phase\":6")), Json(pending + "," + pending.Replace("\"phase\":1", "\"phase\":3")), Json(confirmed + "," + pending), Json(pending + "," + secondPending), Json(pending + "," + pending), Json(confirmed.Replace("\"attemptId\":1", "\"attemptId\":2") + "," + confirmed) };
        foreach (var json in badStates) { Assert.False(CyclicStoryAttemptCodec.TryDeserialize(json, out var state, out var error)); Assert.Equal("cyclic-story-attempt-state-invalid", error); Assert.Null(state); }
        Assert.False(CyclicStoryAttemptCodec.TryDeserialize(Json(good.Replace("\"attemptId\":1", "\"attemptId\":9223372036854775808")), out _, out var overflowAttempt)); Assert.Equal("cyclic-story-attempt-schema-invalid", overflowAttempt);
        Assert.False(CyclicStoryAttemptCodec.TryDeserialize(Json(good.Replace("\"batchId\":99", "\"batchId\":-9223372036854775809")), out _, out var overflowBatch)); Assert.Equal("cyclic-story-attempt-schema-invalid", overflowBatch);
        var valid = Confirmed(); Assert.Throws<ArgumentException>(() => CyclicStoryAttemptCodec.Serialize(null)); Assert.Throws<ArgumentException>(() => CyclicStoryAttemptCodec.Serialize(new CyclicStoryAttemptLedger(default)));
        Assert.Throws<ArgumentException>(() => CyclicStoryAttemptCodec.Serialize(valid with { Entries = valid.Entries.Add(valid.Entries[0] with { AttemptId = 0 }) }));
        Assert.Throws<ArgumentException>(() => CyclicStoryAttemptCodec.Serialize(valid with { Entries = valid.Entries.SetItem(0, valid.Entries[0] with { Phase = (CyclicStoryAttemptPhase)9 }) }));
        Assert.Throws<ArgumentException>(() => CyclicStoryAttemptCodec.Serialize(valid with { Entries = valid.Entries.SetItem(0, valid.Entries[0] with { Key = K(period: "") }) }));
    }

    private static CyclicStoryAttemptLedger EmptyLedger() => CyclicStoryAttemptLedger.Empty;
}