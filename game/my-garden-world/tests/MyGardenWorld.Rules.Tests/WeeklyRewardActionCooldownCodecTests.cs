using System.Text.Json;
using MyGardenWorld.Rules.WeeklyRewards;

namespace MyGardenWorld.Rules.Tests;

public sealed class WeeklyRewardActionCooldownCodecTests
{
    private static WeeklyRewardActionCooldown Empty() => WeeklyRewardActionCooldownRules.Empty(new WeeklyRewardActionIdentity(WeeklyRewardActionKind.WeeklyActivity, "account-A", WeeklyTaskId: 1, BusinessWeekKey: "week-1"));
    private const string EmptyJson = "{\"version\":1,\"blockedUntilUnixMs\":null,\"activeAction\":{\"kind\":0,\"accountScope\":\"account-A\",\"weeklyTaskId\":1,\"businessWeekKey\":\"week-1\",\"gradeIndex\":null,\"classify\":null,\"level\":null,\"roadNodeId\":null}}";

    [Fact]
    public void Version_one_roundtrips_empty_and_positive_until_and_all_identity_families()
    {
        Assert.Equal(EmptyJson, WeeklyRewardActionCooldownCodec.Serialize(Empty()));
        var identities = new[] { Empty().Identity, new WeeklyRewardActionIdentity(WeeklyRewardActionKind.ScoreBox, "account-A", GradeIndex: 0), new WeeklyRewardActionIdentity(WeeklyRewardActionKind.SysLevel, "账号甲", Classify: 1, Level: 5), new WeeklyRewardActionIdentity(WeeklyRewardActionKind.RoadNode, "account-A", RoadNodeId: 1001) };
        foreach (var identity in identities) foreach (var until in new long?[] { null, 1, 601_000, long.MaxValue })
        {
            var state = new WeeklyRewardActionCooldown(identity, until); var json = WeeklyRewardActionCooldownCodec.Serialize(state); Assert.True(WeeklyRewardActionCooldownCodec.TryDeserialize(json, out var read, out var error)); Assert.Null(error); Assert.Equal(state, read);
            using var doc = JsonDocument.Parse(json); Assert.Equal(3, doc.RootElement.EnumerateObject().Count()); Assert.Equal(1, doc.RootElement.GetProperty("version").GetInt32()); Assert.Equal(8, doc.RootElement.GetProperty("activeAction").EnumerateObject().Count());
        }
        Assert.Contains("\\u8D26\\u53F7\\u7532", WeeklyRewardActionCooldownCodec.Serialize(new(new WeeklyRewardActionIdentity(WeeklyRewardActionKind.SysLevel, "账号甲", Classify: 1, Level: 5), null)));
    }

    [Fact]
    public void Empty_syntax_shape_duplicates_unknown_and_mistyped_fields_never_return_partial_cooldown()
    {
        foreach (var text in new string?[] { null, "", " \t" }) { Assert.False(WeeklyRewardActionCooldownCodec.TryDeserialize(text, out var s, out var e)); Assert.Equal("weekly-cooldown-json-empty", e); Assert.Null(s); }
        foreach (var text in new[] { "{", "{\"version\":1} trailing" }) { Assert.False(WeeklyRewardActionCooldownCodec.TryDeserialize(text, out _, out var e)); Assert.Equal("weekly-cooldown-json-invalid", e); }
        foreach (var text in new[] { "null", "[]", "1", "\"x\"", "{}" }) { Assert.False(WeeklyRewardActionCooldownCodec.TryDeserialize(text, out _, out var e)); Assert.Equal("weekly-cooldown-schema-invalid", e); }
        var bads = new[] { EmptyJson.Replace("\"version\":1,", "\"version\":1,\"version\":1,"), EmptyJson.Replace("\"version\":1,", "\"version\":1,\"extra\":null,"), EmptyJson.Replace("\"blockedUntilUnixMs\":null", "\"blockedUntilUnixMs\":\"1\""), EmptyJson.Replace("\"blockedUntilUnixMs\":null", "\"blockedUntilUnixMs\":1.5"), EmptyJson.Replace("\"kind\":0", "\"kind\":\"0\""), EmptyJson.Replace("\"accountScope\":\"account-A\"", "\"accountScope\":false"),
            EmptyJson.Replace("\"activeAction\":{", "\"activeAction\":{\"extra\":null,"), EmptyJson.Replace("\"activeAction\":{", "\"activeAction\":{\"kind\":0,"), EmptyJson.Replace("\"weeklyTaskId\":1", "\"weeklyTaskId\":\"1\""), EmptyJson.Replace(",\"roadNodeId\":null", ""), EmptyJson.Replace("\"activeAction\":{", "\"activeAction\":null,\"unused\":{"), EmptyJson.Replace("\"activeAction\":null", "\"activeAction\":null") };
        foreach (var text in bads.Reverse().Skip(1)) { Assert.False(WeeklyRewardActionCooldownCodec.TryDeserialize(text, out var s, out var e)); Assert.Equal("weekly-cooldown-schema-invalid", e); Assert.Null(s); }
    }

    [Fact]
    public void Unsupported_version_semantic_until_or_identity_errors_and_invalid_serialization_are_rejected()
    {
        foreach (var version in new[] { "0", "2", "-1" }) { Assert.False(WeeklyRewardActionCooldownCodec.TryDeserialize(EmptyJson.Replace("\"version\":1", "\"version\":" + version), out _, out var e)); Assert.Equal("weekly-cooldown-version-unsupported", e); }
        foreach (var bad in new[] { "0", "-1" }) { Assert.False(WeeklyRewardActionCooldownCodec.TryDeserialize(EmptyJson.Replace("\"blockedUntilUnixMs\":null", "\"blockedUntilUnixMs\":" + bad), out _, out var e)); Assert.Equal("weekly-cooldown-state-invalid", e); }
        Assert.False(WeeklyRewardActionCooldownCodec.TryDeserialize(EmptyJson.Replace("\"blockedUntilUnixMs\":null", "\"blockedUntilUnixMs\":9223372036854775808"), out _, out var overflow)); Assert.Equal("weekly-cooldown-schema-invalid", overflow);
        foreach (var text in new[] { EmptyJson.Replace("\"accountScope\":\"account-A\"", "\"accountScope\":\" \""), EmptyJson.Replace("\"weeklyTaskId\":1", "\"weeklyTaskId\":0"), EmptyJson.Replace("\"gradeIndex\":null", "\"gradeIndex\":0"), EmptyJson.Replace("\"roadNodeId\":null", "\"roadNodeId\":1001") })
        { Assert.False(WeeklyRewardActionCooldownCodec.TryDeserialize(text, out _, out var e)); Assert.Equal("weekly-cooldown-schema-invalid", e); }
        Assert.Throws<ArgumentException>(() => WeeklyRewardActionCooldownCodec.Serialize(null)); Assert.Throws<ArgumentException>(() => WeeklyRewardActionCooldownCodec.Serialize(Empty() with { BlockedUntilUnixMs = 0 })); Assert.Throws<ArgumentException>(() => WeeklyRewardActionCooldownCodec.Serialize(Empty() with { Identity = null! }));
    }
}
