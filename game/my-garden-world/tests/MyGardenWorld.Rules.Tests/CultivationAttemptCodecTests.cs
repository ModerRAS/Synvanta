using System.Text.Json;
using MyGardenWorld.Rules.Cultivation;

namespace MyGardenWorld.Rules.Tests;

public sealed class CultivationAttemptCodecTests
{
    [Fact]
    public void Version_one_roundtrips_both_chains_all_phases_and_exact_field_set()
    {
        var states = new List<CultivationAttemptState>();
        foreach (var kind in new[] { CultivationChainKind.Start, CultivationChainKind.Recv })
        {
            var idle = CultivationAttemptRules.Empty(kind); states.Add(idle); var p = CultivationAttemptRules.Reserve(idle, 1001).State; states.Add(p); var f = CultivationAttemptRules.MarkInFlight(p).State; states.Add(f);
            states.Add(CultivationAttemptRules.Settle(f, CultivationAttemptOutcome.Confirmed).State); states.Add(CultivationAttemptRules.Settle(f, CultivationAttemptOutcome.BusinessRejected).State); states.Add(CultivationAttemptRules.Settle(f, CultivationAttemptOutcome.Unknown).State);
            states.Add(CultivationAttemptRules.RollRound(states[3]).State); states.Add(CultivationAttemptRules.RollRound(states[4]).State);
        }
        foreach (var state in states)
        {
            var json = CultivationAttemptCodec.Serialize(state); Assert.True(CultivationAttemptCodec.TryDeserialize(json, out var read, out var error)); Assert.Null(error); Assert.Equal(state, read);
            using var doc = JsonDocument.Parse(json); Assert.Equal(6, doc.RootElement.EnumerateObject().Count()); Assert.Equal(1, doc.RootElement.GetProperty("version").GetInt32()); Assert.Equal((int)state.Kind, doc.RootElement.GetProperty("kind").GetInt32()); Assert.Equal((int)state.Phase, doc.RootElement.GetProperty("phase").GetInt32());
        }
        Assert.Equal("{\"version\":1,\"kind\":0,\"attemptsToday\":0,\"attemptsThisRound\":0,\"pendingFlowerId\":null,\"phase\":0}", CultivationAttemptCodec.Serialize(CultivationAttemptRules.Empty(CultivationChainKind.Start)));
        Assert.Equal("{\"version\":1,\"kind\":1,\"attemptsToday\":1,\"attemptsThisRound\":1,\"pendingFlowerId\":1001,\"phase\":2}", CultivationAttemptCodec.Serialize(CultivationAttemptRules.MarkInFlight(CultivationAttemptRules.Reserve(CultivationAttemptRules.Empty(CultivationChainKind.Recv), 1001).State).State));
    }

    [Fact]
    public void Empty_syntax_and_shape_errors_are_distinct_and_never_return_a_partial_state()
    {
        foreach (var text in new string?[] { null, "", " \n" }) { Assert.False(CultivationAttemptCodec.TryDeserialize(text, out var s, out var e)); Assert.Equal("cultivation-attempt-json-empty", e); Assert.Null(s); }
        foreach (var text in new[] { "{", "{\"version\":1} trailing" }) { Assert.False(CultivationAttemptCodec.TryDeserialize(text, out _, out var e)); Assert.Equal("cultivation-attempt-json-invalid", e); }
        foreach (var text in new[] { "null", "[]", "1", "\"x\"", "{}" }) { Assert.False(CultivationAttemptCodec.TryDeserialize(text, out _, out var e)); Assert.Equal("cultivation-attempt-schema-invalid", e); }
        var v = "{\"version\":1,\"kind\":0,\"attemptsToday\":0,\"attemptsThisRound\":0,\"pendingFlowerId\":null,\"phase\":0}";
        var bads = new[] { "{\"version\":1}", v.Replace("\"version\":1,", "\"version\":1,\"version\":1,"), v.Replace("\"version\":1,", "\"version\":1,\"extra\":null,"), v.Replace("\"attemptsToday\":0", "\"attemptsToday\":\"0\""), v.Replace("\"attemptsThisRound\":0", "\"attemptsThisRound\":0.5"), v.Replace("\"pendingFlowerId\":null", "\"pendingFlowerId\":\"1\""), v.Replace("\"phase\":0", "\"phase\":6"), v.Replace("\"phase\":0", "\"phase\":-1"), v.Replace("\"kind\":0", "\"kind\":2"), v.Replace("\"kind\":0", "\"kind\":-1") };
        foreach (var text in bads) { Assert.False(CultivationAttemptCodec.TryDeserialize(text, out var s, out var e)); Assert.Equal("cultivation-attempt-schema-invalid", e); Assert.Null(s); }
    }

    [Fact]
    public void Unsupported_version_semantic_violations_and_oversized_numbers_never_serialize_or_load()
    {
        var v = "{\"version\":1,\"kind\":0,\"attemptsToday\":0,\"attemptsThisRound\":0,\"pendingFlowerId\":null,\"phase\":0}";
        foreach (var version in new[] { "0", "2", "-1" }) { Assert.False(CultivationAttemptCodec.TryDeserialize(v.Replace("\"version\":1", "\"version\":" + version), out _, out var e)); Assert.Equal("cultivation-attempt-version-unsupported", e); }
        foreach (var overflow in new[] { "2147483648", "-2147483649", "1.0" }) { Assert.False(CultivationAttemptCodec.TryDeserialize(v.Replace("\"version\":1", "\"version\":" + overflow), out _, out var e)); Assert.Equal("cultivation-attempt-schema-invalid", e); }
        var semantic = new[] { v.Replace("\"attemptsToday\":0", "\"attemptsToday\":-1"), v.Replace("\"attemptsThisRound\":0", "\"attemptsThisRound\":1"), v.Replace("\"attemptsToday\":0", "\"attemptsToday\":4"),
            v.Replace("\"pendingFlowerId\":null", "\"pendingFlowerId\":0"), v.Replace("\"pendingFlowerId\":null", "\"pendingFlowerId\":1001"), v.Replace("\"phase\":0", "\"phase\":1"),
            v.Replace("\"pendingFlowerId\":null", "\"pendingFlowerId\":1001").Replace("\"phase\":0", "\"phase\":3"), v.Replace("\"attemptsToday\":0", "\"attemptsToday\":1").Replace("\"attemptsThisRound\":0", "\"attemptsThisRound\":1").Replace("\"pendingFlowerId\":null", "\"pendingFlowerId\":0").Replace("\"phase\":0", "\"phase\":1"),
            };
        foreach (var text in semantic) { Assert.False(CultivationAttemptCodec.TryDeserialize(text, out _, out var e)); Assert.Equal("cultivation-attempt-state-invalid", e); }
        Assert.True(CultivationAttemptCodec.TryDeserialize(v.Replace("\"attemptsToday\":0", "\"attemptsToday\":3").Replace("\"attemptsThisRound\":0", "\"attemptsThisRound\":1").Replace("\"phase\":0", "\"phase\":3"), out var maxDay, out var okError)); Assert.Null(okError); Assert.Equal(3, maxDay!.AttemptsToday);
        Assert.False(CultivationAttemptCodec.TryDeserialize(v.Replace("\"pendingFlowerId\":null", "\"pendingFlowerId\":9223372036854775808"), out _, out var pendingError)); Assert.Equal("cultivation-attempt-schema-invalid", pendingError);
        Assert.Throws<ArgumentException>(() => CultivationAttemptCodec.Serialize(null)); Assert.Throws<ArgumentException>(() => CultivationAttemptCodec.Serialize(CultivationAttemptRules.Empty(CultivationChainKind.Start) with { Phase = CultivationAttemptPhase.Pending }));
    }
}
