using System.Collections.Immutable;
using MyGardenWorld.Rules.SpecialOrders;

namespace MyGardenWorld.Rules.Tests;

public sealed class SpecialOrderHandinAttemptCodecTests
{
    private const string EmptyJson = "{\"version\":1,\"entries\":[]}";
    private static SpecialOrderFingerprint Fp(long npc = 1, long dialog = 2, long finish = 3, long time = 1000, params long[]? ids) => SpecialOrderStockFreezeRules.TryCreateFingerprint(npc, dialog, finish, time, ids is null || ids.Length == 0 ? new long[] { 10, 20 } : ids)!;
    private static SpecialOrderHandinAttemptEntry E(long id, SpecialOrderKind kind, SpecialOrderFingerprint fp, SpecialOrderHandinAttemptPhase phase) => new(id, kind, fp, phase);
    private static SpecialOrderHandinAttemptLedger L(params SpecialOrderHandinAttemptEntry[] entries) => new(ImmutableArray.Create(entries));

    [Fact]
    public void Version_one_roundtrips_empty_and_mixed_ordered_attempts_with_exact_reconstructed_fingerprints()
    {
        Assert.Equal(EmptyJson, SpecialOrderHandinAttemptCodec.Serialize(SpecialOrderHandinAttemptLedger.Empty));
        Assert.True(SpecialOrderHandinAttemptCodec.TryDeserialize(EmptyJson, out var empty, out var error));
        Assert.Null(error); Assert.Equal(SpecialOrderHandinAttemptLedger.Empty, empty); Assert.Empty(empty!.Entries);
        var first = E(1, SpecialOrderKind.Satin, Fp(), SpecialOrderHandinAttemptPhase.Confirmed);
        var second = E(7, SpecialOrderKind.Decorate, Fp(npc: long.MaxValue, dialog: long.MaxValue, finish: 0, time: long.MaxValue, ids: new long[] { 5, long.MaxValue }), SpecialOrderHandinAttemptPhase.Pending);
        var ledger = L(first, second);
        const string expected = "{\"version\":1,\"entries\":[{\"attemptId\":1,\"kind\":7,\"npcId\":1,\"dialogId\":2,\"finishCount\":3,\"cTimeUtcMs\":1000,\"requiredFlowerIds\":[10,20],\"phase\":3},{\"attemptId\":7,\"kind\":8,\"npcId\":9223372036854775807,\"dialogId\":9223372036854775807,\"finishCount\":0,\"cTimeUtcMs\":9223372036854775807,\"requiredFlowerIds\":[5,9223372036854775807],\"phase\":1}]}";
        var json = SpecialOrderHandinAttemptCodec.Serialize(ledger); Assert.Equal(expected, json);
        Assert.True(SpecialOrderHandinAttemptCodec.TryDeserialize(json, out var read, out error)); Assert.Null(error);
        Assert.Equal(ledger, read); Assert.Equal(ledger.GetHashCode(), read!.GetHashCode());
        Assert.Equal(2, read.Entries.Length); Assert.Equal(SpecialOrderHandinAttemptPhase.Confirmed, read.Entries[0].Phase); Assert.Equal(SpecialOrderHandinAttemptPhase.Pending, read.Entries[1].Phase);
        Assert.Equal(new long[] { 5, long.MaxValue }, read.Entries[1].Fingerprint.RequiredFlowerIds.ToArray());
    }

    [Fact]
    public void Empty_json_syntax_root_duplicate_unknown_missing_and_wrong_typed_fields_fail_closed()
    {
        foreach (var text in new string?[] { null, "", "  \t" }) { Assert.False(SpecialOrderHandinAttemptCodec.TryDeserialize(text, out var state, out var error)); Assert.Equal("special-handin-attempt-json-empty", error); Assert.Null(state); }
        foreach (var text in new[] { "{", EmptyJson + " trailing", "{\"version\":1,\"entries\":[}" }) { Assert.False(SpecialOrderHandinAttemptCodec.TryDeserialize(text, out _, out var error)); Assert.Equal("special-handin-attempt-json-invalid", error); }
        foreach (var text in new[] { "null", "[]", "1", "\"x\"", "{}" }) { Assert.False(SpecialOrderHandinAttemptCodec.TryDeserialize(text, out _, out var error)); Assert.Equal("special-handin-attempt-schema-invalid", error); }
        var goodItem = "{\"attemptId\":1,\"kind\":7,\"npcId\":1,\"dialogId\":2,\"finishCount\":3,\"cTimeUtcMs\":1000,\"requiredFlowerIds\":[10,20],\"phase\":3}";
        var badRoots = new[] { EmptyJson.Replace("\"version\":1", "\"version\":1,\"version\":1"), EmptyJson.Replace("\"version\":1", "\"version\":1,\"extra\":null"), EmptyJson.Replace("\"version\":1", "\"version\":\"1\""), EmptyJson.Replace("\"entries\":[]", "\"entries\":{}"), EmptyJson.Replace("\"entries\":[]", "\"entries\":[],\"entries\":[]") };
        foreach (var text in badRoots) { Assert.False(SpecialOrderHandinAttemptCodec.TryDeserialize(text, out var state, out var error)); Assert.Equal("special-handin-attempt-schema-invalid", error); Assert.Null(state); }
        var badItems = new[] { "null", "[]", "{}", goodItem.Replace("\"attemptId\":1", "\"attemptId\":\"1\""), goodItem.Replace("\"attemptId\":1", "\"attemptId\":1.0"), goodItem.Replace("\"attemptId\":1", "\"attemptId\":1,\"attemptId\":1"), goodItem.Replace("\"attemptId\":1", "\"attemptId\":1,\"extra\":0"), goodItem.Replace("\"kind\":7,", ""), goodItem.Replace("\"phase\":3", "\"phase\":3.5"), goodItem.Replace("\"phase\":3", "\"phase\":null"), goodItem.Replace("\"requiredFlowerIds\":[10,20]", "\"requiredFlowerIds\":[10,null]"), goodItem.Replace("\"requiredFlowerIds\":[10,20]", "\"requiredFlowerIds\":\"10,20\""), goodItem.Replace("\"requiredFlowerIds\":[10,20]", "\"requiredFlowerIds\":[10.0,20]") };
        foreach (var item in badItems) { var text = EmptyJson.Replace("\"entries\":[]", "\"entries\":[" + item + "]"); Assert.False(SpecialOrderHandinAttemptCodec.TryDeserialize(text, out var state, out var error)); Assert.Equal("special-handin-attempt-schema-invalid", error); Assert.Null(state); }
    }

    [Fact]
    public void Unsupported_versions_invalid_state_duplicates_unresolved_counts_and_invalid_serialize_inputs_are_rejected()
    {
        foreach (var version in new[] { "0", "2", "-1", "2147483648" }) { Assert.False(SpecialOrderHandinAttemptCodec.TryDeserialize(EmptyJson.Replace("\"version\":1", "\"version\":" + version), out _, out var error)); Assert.Equal(version == "2147483648" ? "special-handin-attempt-schema-invalid" : "special-handin-attempt-version-unsupported", error); }
        var firstItem = "{\"attemptId\":1,\"kind\":7,\"npcId\":1,\"dialogId\":2,\"finishCount\":3,\"cTimeUtcMs\":1000,\"requiredFlowerIds\":[10,20],\"phase\":3}";
        var pendingItem = firstItem.Replace("\"phase\":3", "\"phase\":1");
        string Json(string items) => EmptyJson.Replace("\"entries\":[]", "\"entries\":[" + items + "]");
        var badStates = new[] { Json(firstItem + "," + firstItem.Replace("\"attemptId\":1", "\"attemptId\":0")), Json(firstItem + "," + firstItem.Replace("\"attemptId\":1", "\"attemptId\":2").Replace("\"phase\":3", "\"phase\":1")), Json(firstItem.Replace("\"kind\":7", "\"kind\":9")), Json(firstItem.Replace("\"phase\":3", "\"phase\":0")), Json(firstItem.Replace("\"phase\":3", "\"phase\":6")), Json(firstItem.Replace("\"npcId\":1", "\"npcId\":0")), Json(firstItem.Replace("\"requiredFlowerIds\":[10,20]", "\"requiredFlowerIds\":[]")), Json(firstItem.Replace("\"requiredFlowerIds\":[10,20]", "\"requiredFlowerIds\":[20,10]")), Json(firstItem.Replace("\"requiredFlowerIds\":[10,20]", "\"requiredFlowerIds\":[10,10]")), Json(firstItem.Replace("\"requiredFlowerIds\":[10,20]", "\"requiredFlowerIds\":[0]")), Json(firstItem + "," + firstItem.Replace("\"attemptId\":1", "\"attemptId\":2")), Json(pendingItem + "," + pendingItem.Replace("\"attemptId\":1", "\"attemptId\":2").Replace("\"kind\":7", "\"kind\":8")) };
        foreach (var json in badStates) { Assert.False(SpecialOrderHandinAttemptCodec.TryDeserialize(json, out var state, out var error)); Assert.Equal("special-handin-attempt-state-invalid", error); Assert.Null(state); }
        Assert.False(SpecialOrderHandinAttemptCodec.TryDeserialize(Json(firstItem.Replace("\"attemptId\":1", "\"attemptId\":9223372036854775808")), out _, out var overflowAttempt)); Assert.Equal("special-handin-attempt-schema-invalid", overflowAttempt);
        Assert.False(SpecialOrderHandinAttemptCodec.TryDeserialize(Json(firstItem.Replace("\"cTimeUtcMs\":1000", "\"cTimeUtcMs\":-9223372036854775809")), out _, out var overflowTime)); Assert.Equal("special-handin-attempt-schema-invalid", overflowTime);
        var valid = L(E(1, SpecialOrderKind.Satin, Fp(), SpecialOrderHandinAttemptPhase.Confirmed));
        Assert.Throws<ArgumentException>(() => SpecialOrderHandinAttemptCodec.Serialize(null)); Assert.Throws<ArgumentException>(() => SpecialOrderHandinAttemptCodec.Serialize(new SpecialOrderHandinAttemptLedger(default)));
        Assert.Throws<ArgumentException>(() => SpecialOrderHandinAttemptCodec.Serialize(valid with { Entries = valid.Entries.Add(valid.Entries[0] with { AttemptId = 0 }) }));
        Assert.Throws<ArgumentException>(() => SpecialOrderHandinAttemptCodec.Serialize(valid with { Entries = ImmutableArray.Create(valid.Entries[0] with { Phase = (SpecialOrderHandinAttemptPhase)9 }) }));
    }
}