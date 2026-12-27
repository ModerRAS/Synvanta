using System.Text.Json;
using MyGardenWorld.Rules.WeeklyRewards;

namespace MyGardenWorld.Rules.Tests;

public sealed class WeeklyRewardRoundBudgetCodecTests
{
    private static WeeklyRewardActionIdentity A() => new(WeeklyRewardActionKind.WeeklyActivity, "account-A", WeeklyTaskId: 1, BusinessWeekKey: "week-1");
    private static WeeklyRewardRoundState Pending() => WeeklyRewardRoundBudgetRules.Reserve(WeeklyRewardRoundBudgetRules.Empty, A()).State;

    [Fact]
    public void Version_one_roundtrips_empty_settled_and_pending_identity_with_exact_keys()
    {
        var pending = Pending(); var flight = WeeklyRewardRoundBudgetRules.MarkInFlight(pending).State; var unknown = WeeklyRewardRoundBudgetRules.Settle(flight, WeeklyRewardRoundOutcome.Unknown).State;
        var states = new[] { WeeklyRewardRoundBudgetRules.Empty, pending, flight, unknown, WeeklyRewardRoundBudgetRules.Settle(flight, WeeklyRewardRoundOutcome.Confirmed).State, new WeeklyRewardRoundState(5, null, WeeklyRewardRoundPhase.Ready), WeeklyRewardRoundBudgetRules.Reserve(new WeeklyRewardRoundState(1, null, WeeklyRewardRoundPhase.Ready), new WeeklyRewardActionIdentity(WeeklyRewardActionKind.ScoreBox, "account-A", GradeIndex: 0)).State };
        foreach (var state in states)
        {
            var json = WeeklyRewardRoundBudgetCodec.Serialize(state); Assert.True(WeeklyRewardRoundBudgetCodec.TryDeserialize(json, out var read, out var error)); Assert.Null(error); Assert.Equal(state, read);
            using var doc = JsonDocument.Parse(json); Assert.Equal(4, doc.RootElement.EnumerateObject().Count()); Assert.Equal(1, doc.RootElement.GetProperty("version").GetInt32()); if (state.ActiveAction is { } a) Assert.Equal(8, doc.RootElement.GetProperty("activeAction").EnumerateObject().Count()); else Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("activeAction").ValueKind);
        }
        Assert.Equal("{\"version\":1,\"attemptsStarted\":0,\"phase\":0,\"activeAction\":null}", WeeklyRewardRoundBudgetCodec.Serialize(WeeklyRewardRoundBudgetRules.Empty));
        Assert.Equal("{\"version\":1,\"attemptsStarted\":1,\"phase\":1,\"activeAction\":{\"kind\":0,\"accountScope\":\"account-A\",\"weeklyTaskId\":1,\"businessWeekKey\":\"week-1\",\"gradeIndex\":null,\"classify\":null,\"level\":null,\"roadNodeId\":null}}", WeeklyRewardRoundBudgetCodec.Serialize(pending));
    }

    [Fact]
    public void Empty_syntax_root_unknown_duplicate_missing_and_mistyped_fields_are_rejected_without_partial_result()
    {
        foreach (var text in new string?[] { null, "", " \t" }) { Assert.False(WeeklyRewardRoundBudgetCodec.TryDeserialize(text, out var s, out var e)); Assert.Equal("weekly-round-json-empty", e); Assert.Null(s); }
        foreach (var text in new[] { "{", "{\"version\":1} trailing" }) { Assert.False(WeeklyRewardRoundBudgetCodec.TryDeserialize(text, out _, out var e)); Assert.Equal("weekly-round-json-invalid", e); }
        foreach (var text in new[] { "null", "[]", "1", "\"x\"", "{}" }) { Assert.False(WeeklyRewardRoundBudgetCodec.TryDeserialize(text, out _, out var e)); Assert.Equal("weekly-round-schema-invalid", e); }
        var v = "{\"version\":1,\"attemptsStarted\":0,\"phase\":0,\"activeAction\":null}";
        var identity = "\"activeAction\":{\"kind\":0,\"accountScope\":\"account-A\",\"weeklyTaskId\":1,\"businessWeekKey\":\"w\",\"gradeIndex\":null,\"classify\":null,\"level\":null,\"roadNodeId\":null}";
        var pending = v.Replace("\"attemptsStarted\":0", "\"attemptsStarted\":1").Replace("\"phase\":0", "\"phase\":1").Replace("\"activeAction\":null", identity);
        var bads = new[] { v.Replace("\"version\":1,", "\"version\":1,\"version\":1,"), v.Replace("\"version\":1,", "\"version\":1,\"extra\":null,"), v.Replace("\"attemptsStarted\":0", "\"attemptsStarted\":\"0\""), v.Replace("\"phase\":0", "\"phase\":1.0"),
            pending.Replace("\"phase\":1", "\"phase\":9"), pending.Replace("\"accountScope\":\"account-A\"", "\"accountScope\":1"), pending.Replace("\"accountScope\":\"account-A\"", "\"accountScope\":null"), pending.Replace("\"weeklyTaskId\":1", "\"weeklyTaskId\":1.0"), pending.Replace("\"weeklyTaskId\":1", "\"weeklyTaskId\":\"1\""), pending.Replace("\"gradeIndex\":null", "\"gradeIndex\":false"),
            pending.Replace("\"activeAction\":{", "\"activeAction\":{\"extra\":null,"), pending.Replace("\"accountScope\":\"account-A\"", "\"accountScope\":\"account-B\",\"accountScope\":\"account-A\""), pending.Replace(",\"roadNodeId\":null", "") };
        foreach (var text in bads) { Assert.False(WeeklyRewardRoundBudgetCodec.TryDeserialize(text, out var s, out var e)); Assert.Equal("weekly-round-schema-invalid", e); Assert.Null(s); }
    }

    [Fact]
    public void Unsupported_version_semantic_invariants_and_invalid_serialization_are_rejected()
    {
        var v = "{\"version\":1,\"attemptsStarted\":0,\"phase\":0,\"activeAction\":null}";
        foreach (var version in new[] { "0", "2", "-1" }) { Assert.False(WeeklyRewardRoundBudgetCodec.TryDeserialize(v.Replace("\"version\":1", "\"version\":" + version), out _, out var e)); Assert.Equal("weekly-round-version-unsupported", e); }
        foreach (var overflow in new[] { "2147483648", "1.0" }) { Assert.False(WeeklyRewardRoundBudgetCodec.TryDeserialize(v.Replace("\"version\":1", "\"version\":" + overflow), out _, out var e)); Assert.Equal("weekly-round-schema-invalid", e); }
        var pendingJson = WeeklyRewardRoundBudgetCodec.Serialize(Pending());
        var semantic = new[] { v.Replace("\"attemptsStarted\":0", "\"attemptsStarted\":-1"), v.Replace("\"attemptsStarted\":0", "\"attemptsStarted\":6"), v.Replace("\"phase\":0", "\"phase\":1"), v.Replace("\"phase\":0", "\"phase\":2"), v.Replace("\"phase\":0", "\"phase\":3"), pendingJson.Replace("\"attemptsStarted\":1", "\"attemptsStarted\":0"), pendingJson.Replace("\"phase\":1", "\"phase\":0"), pendingJson.Replace("\"weeklyTaskId\":1", "\"weeklyTaskId\":0"), pendingJson.Replace("\"accountScope\":\"account-A\"", "\"accountScope\":\" \""), pendingJson.Replace("\"roadNodeId\":null", "\"roadNodeId\":1001") };
        foreach (var text in semantic.Take(7)) { Assert.False(WeeklyRewardRoundBudgetCodec.TryDeserialize(text, out var s, out var e)); Assert.Equal("weekly-round-state-invalid", e); Assert.Null(s); }
        foreach (var text in semantic.Skip(7)) { Assert.False(WeeklyRewardRoundBudgetCodec.TryDeserialize(text, out var s, out var e)); Assert.Equal("weekly-round-schema-invalid", e); Assert.Null(s); }
        Assert.Throws<ArgumentException>(() => WeeklyRewardRoundBudgetCodec.Serialize(null)); Assert.Throws<ArgumentException>(() => WeeklyRewardRoundBudgetCodec.Serialize(new(-1, null, WeeklyRewardRoundPhase.Ready))); Assert.Throws<ArgumentException>(() => WeeklyRewardRoundBudgetCodec.Serialize(Pending() with { Phase = WeeklyRewardRoundPhase.Ready }));
    }
}
