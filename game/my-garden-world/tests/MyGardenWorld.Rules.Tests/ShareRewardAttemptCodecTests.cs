using System.Text.Json.Nodes;
using MyGardenWorld.Rules.ShareRewards;

namespace MyGardenWorld.Rules.Tests;

public sealed class ShareRewardAttemptCodecTests
{
    private const string Day = "2026-12-27";

    [Fact]
    public void Version_one_roundtrips_every_kind_and_live_phase_without_losing_lifetime_consumption()
    {
        foreach (var kind in new[] { ShareRewardKind.LevelUp, ShareRewardKind.FlowerArtFirst, ShareRewardKind.Cultivation })
        {
            var initial = ShareRewardAttemptRules.CreateEmpty(kind, Day);
            var reserved = ShareRewardAttemptRules.Reserve(initial, kind, Day, 10).State!;
            var flight = ShareRewardAttemptRules.MarkInFlight(reserved).State!;
            foreach (var state in new[] { initial, reserved, flight, ShareRewardAttemptRules.Settle(flight, ShareRewardAttemptPhase.Unknown).State! })
            {
                var json = ShareRewardAttemptCodec.Serialize(state);
                Assert.True(ShareRewardAttemptCodec.TryDeserialize(json, out var restored, out var error)); Assert.Null(error);
                Assert.Equal(state.Kind, restored!.Kind); Assert.Equal(state.DayKey, restored.DayKey); Assert.Equal(state.AttemptsToday, restored.AttemptsToday);
                Assert.Equal(state.ConsumedTargetIds, restored.ConsumedTargetIds); Assert.Equal(state.PendingTargetId, restored.PendingTargetId); Assert.Equal(state.PendingPhase, restored.PendingPhase);
                Assert.Equal(json, ShareRewardAttemptCodec.Serialize(restored));
            }
            var rejected = ShareRewardAttemptRules.Settle(flight, ShareRewardAttemptPhase.BusinessRejected).State!;
            var rolled = ShareRewardAttemptRules.RollToDay(rejected, "2026-12-28").State!;
            var second = ShareRewardAttemptRules.Reserve(rolled, kind, "2026-12-28", 20).State!;
            var json2 = ShareRewardAttemptCodec.Serialize(second);
            Assert.True(ShareRewardAttemptCodec.TryDeserialize(json2, out var restored2, out var error2)); Assert.Null(error2);
            Assert.Equal([10L, 20L], restored2!.ConsumedTargetIds); Assert.Equal(1, restored2.AttemptsToday); Assert.Equal("2026-12-28", restored2.DayKey);
            Assert.Contains("\"pendingPhase\":\"pending\"", json2);
        }
        var unknownJson = ShareRewardAttemptCodec.Serialize(ShareRewardAttemptRules.Settle(ShareRewardAttemptRules.MarkInFlight(ShareRewardAttemptRules.Reserve(ShareRewardAttemptRules.CreateEmpty(ShareRewardKind.LevelUp, Day), ShareRewardKind.LevelUp, Day, 5).State!).State!, ShareRewardAttemptPhase.Unknown).State!);
        Assert.Contains("\"pendingTargetId\":5", unknownJson); Assert.Contains("\"pendingPhase\":\"unknown\"", unknownJson);
    }

    [Fact]
    public void Invalid_states_cannot_serialize_and_malformed_json_is_rejected_without_repair()
    {
        var empty = ShareRewardAttemptRules.CreateEmpty(ShareRewardKind.LevelUp, Day);
        Assert.Throws<ArgumentException>(() => ShareRewardAttemptCodec.Serialize(empty with { AttemptsToday = -1 }));
        Assert.Throws<ArgumentException>(() => ShareRewardAttemptCodec.Serialize(empty with { PendingTargetId = 5, PendingPhase = ShareRewardAttemptPhase.Unknown }));
        Assert.Throws<ArgumentNullException>(() => ShareRewardAttemptCodec.Serialize(null!));
        foreach (var blank in new string?[] { null, "", "   " })
        {
            Assert.False(ShareRewardAttemptCodec.TryDeserialize(blank, out var state, out var error)); Assert.Null(state); Assert.Equal("share-attempt-json-empty", error);
        }
        var valid = JsonNode.Parse("""{"version":1,"kind":"levelUp","dayKey":"2026-12-27","attemptsToday":1,"consumedTargetIds":[5],"pendingTargetId":5,"pendingPhase":"pending"}""")!.AsObject();
        string Mutate(Action<JsonObject> change) { var copy = valid.DeepClone().AsObject(); change(copy); return copy.ToJsonString(); }
        Assert.Equal("share-attempt-version-invalid", Failed(Mutate(o => o["version"] = 2)));
        Assert.Equal("share-attempt-json-invalid", Failed(Mutate(o => o["kind"] = "share4")));
        Assert.Equal("share-attempt-json-invalid", Failed(Mutate(o => o["dayKey"] = "2026-02-30")));
        Assert.Equal("share-attempt-json-invalid", Failed(Mutate(o => o["attemptsToday"] = -1)));
        Assert.Equal("share-attempt-json-invalid", Failed(Mutate(o => o["attemptsToday"] = 4)));
        Assert.Equal("share-attempt-json-invalid", Failed(Mutate(o => o["attemptsToday"] = "1")));
        Assert.Equal("share-attempt-json-invalid", Failed(Mutate(o => o["consumedTargetIds"] = new JsonArray(5, 5))));
        Assert.Equal("share-attempt-json-invalid", Failed(Mutate(o => { o["pendingTargetId"] = null; o["pendingPhase"] = "unknown"; })));
        Assert.Equal("share-attempt-json-invalid", Failed(Mutate(o => o["pendingPhase"] = "bogus")));
        Assert.Equal("share-attempt-json-invalid", Failed(Mutate(o => o["pendingTargetId"] = 6)));
        Assert.Equal("share-attempt-json-invalid", Failed(Mutate(o => o["extra"] = true)));
        Assert.Equal("share-attempt-json-invalid", Failed(Mutate(o => o.Remove("pendingPhase"))));
        Assert.Equal("share-attempt-json-invalid", Failed("{\"version\":1,\"version\":1}"));
        Assert.Equal("share-attempt-json-invalid", Failed("[1]"));
        Assert.Equal("share-attempt-json-invalid", Failed("{broken"));
        var duplicate = "{\"version\":1,\"kind\":\"levelUp\",\"dayKey\":\"2026-12-27\",\"attemptsToday\":0,\"consumedTargetIds\":[],\"pendingTargetId\":null,\"pendingPhase\":\"pending\",\"extra\":1}";
        Assert.Equal("share-attempt-json-invalid", Failed(duplicate));
    }

    private static string? Failed(string json)
    {
        Assert.False(ShareRewardAttemptCodec.TryDeserialize(json, out var state, out var error)); Assert.Null(state);
        return error;
    }
}
