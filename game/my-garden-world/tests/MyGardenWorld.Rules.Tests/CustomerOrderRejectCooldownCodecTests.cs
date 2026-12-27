using System.Text.Json;
using MyGardenWorld.Rules.CustomerOrders;

namespace MyGardenWorld.Rules.Tests;

public sealed class CustomerOrderRejectCooldownCodecTests
{
    private const string EmptyJson = "{\"version\":1,\"entries\":[]}";
    private static CustomerOrderRejectCooldownSnapshot Snap(params CustomerOrderRejectCooldownEntry[] entries) => new(entries);

    [Fact]
    public void Version_one_roundtrips_empty_and_canonical_sorted_entries_at_positive_numeric_boundaries()
    {
        Assert.True(CustomerOrderRejectCooldownRules.IsValid(CustomerOrderRejectCooldownRules.Empty));
        Assert.Equal(EmptyJson, CustomerOrderRejectCooldownCodec.Serialize(CustomerOrderRejectCooldownRules.Empty));
        Assert.True(CustomerOrderRejectCooldownCodec.TryDeserialize(EmptyJson, out var empty, out var error)); Assert.Null(error); Assert.NotNull(empty); Assert.Empty(empty!.Entries);
        var input = Snap(new(9, 900), new(2, 500), new(5, long.MaxValue), new(long.MaxValue, 1));
        var json = CustomerOrderRejectCooldownCodec.Serialize(input);
        const string expected = "{\"version\":1,\"entries\":[{\"npcId\":2,\"blockedUntilUnixMs\":500},{\"npcId\":5,\"blockedUntilUnixMs\":9223372036854775807},{\"npcId\":9,\"blockedUntilUnixMs\":900},{\"npcId\":9223372036854775807,\"blockedUntilUnixMs\":1}]}";
        Assert.Equal(expected, json); Assert.True(CustomerOrderRejectCooldownCodec.TryDeserialize(json, out var decoded, out error)); Assert.Null(error);
        Assert.Equal(new long[] { 2, 5, 9, long.MaxValue }, decoded!.Entries.Select(e => e.NpcId));
        Assert.Equal(new long[] { 500, long.MaxValue, 900, 1 }, decoded.Entries.Select(e => e.BlockedUntilUnixMs));
        Assert.True(CustomerOrderRejectCooldownRules.IsValid(decoded)); Assert.True(CustomerOrderRejectCooldownRules.IsBlocked(decoded, 5, 123)); Assert.False(CustomerOrderRejectCooldownRules.IsBlocked(decoded, 9, 900));
        using var doc = JsonDocument.Parse(json); Assert.Equal(2, doc.RootElement.EnumerateObject().Count()); Assert.Equal(1, doc.RootElement.GetProperty("version").GetInt32()); Assert.Equal(4, doc.RootElement.GetProperty("entries").GetArrayLength());
    }

    [Fact]
    public void Empty_syntax_root_duplicates_unknown_missing_and_wrong_typed_fields_fail_closed_without_partial_snapshot()
    {
        foreach (var text in new string?[] { null, "", "  \t" }) { Assert.False(CustomerOrderRejectCooldownCodec.TryDeserialize(text, out var state, out var error)); Assert.Equal("customer-order-cooldown-json-empty", error); Assert.Null(state); }
        foreach (var text in new[] { "{", EmptyJson + " trailing", "{\"version\":1,\"entries\":[}" }) { Assert.False(CustomerOrderRejectCooldownCodec.TryDeserialize(text, out _, out var error)); Assert.Equal("customer-order-cooldown-json-invalid", error); }
        foreach (var text in new[] { "null", "[]", "1", "\"x\"", "{}" }) { Assert.False(CustomerOrderRejectCooldownCodec.TryDeserialize(text, out _, out var error)); Assert.Equal("customer-order-cooldown-schema-invalid", error); }
        var badRoots = new[] { EmptyJson.Replace("\"version\":1", "\"version\":1,\"version\":1"), EmptyJson.Replace("\"version\":1", "\"version\":1,\"extra\":null"), EmptyJson.Replace("\"version\":1", "\"version\":\"1\""), EmptyJson.Replace("\"entries\":[]", "\"entries\":{}"), EmptyJson.Replace("\"entries\":[]", "\"entries\":[],\"entries\":[]") };
        foreach (var text in badRoots) { Assert.False(CustomerOrderRejectCooldownCodec.TryDeserialize(text, out var state, out var error)); Assert.Equal("customer-order-cooldown-schema-invalid", error); Assert.Null(state); }
        var good = "{\"npcId\":5,\"blockedUntilUnixMs\":600000}";
        foreach (var item in new[] { "null", "[]", "{}", good.Replace("\"npcId\":5", "\"npcId\":\"5\""), good.Replace("\"npcId\":5", "\"npcId\":5.0"), good.Replace("\"npcId\":5", "\"npcId\":5,\"npcId\":5"), good.Replace("\"npcId\":5", "\"npcId\":5,\"extra\":0"), good.Replace("\"blockedUntilUnixMs\":600000", "\"blockedUntilUnixMs\":600000.5"), good.Replace("\"blockedUntilUnixMs\":600000", "\"blockedUntilUnixMs\":null"), good.Replace(",\"blockedUntilUnixMs\":600000", "") })
        { var text = EmptyJson.Replace("\"entries\":[]", "\"entries\":[" + item + "]"); Assert.False(CustomerOrderRejectCooldownCodec.TryDeserialize(text, out var state, out var error)); Assert.Equal("customer-order-cooldown-schema-invalid", error); Assert.Null(state); }
    }

    [Fact]
    public void Version_invalid_records_duplicate_npcs_overflow_and_nonroundtrippable_serialize_inputs_are_rejected()
    {
        foreach (var version in new[] { "0", "2", "-1", "2147483648" }) { Assert.False(CustomerOrderRejectCooldownCodec.TryDeserialize(EmptyJson.Replace("\"version\":1", "\"version\":" + version), out _, out var error)); Assert.Equal(version == "2147483648" ? "customer-order-cooldown-schema-invalid" : "customer-order-cooldown-version-unsupported", error); }
        string Json(string items) => EmptyJson.Replace("\"entries\":[]", "\"entries\":[" + items + "]");
        var good = "{\"npcId\":5,\"blockedUntilUnixMs\":600000}";
        foreach (var text in new[] { Json(good.Replace("\"npcId\":5", "\"npcId\":0")), Json(good.Replace("\"blockedUntilUnixMs\":600000", "\"blockedUntilUnixMs\":0")), Json(good.Replace("\"blockedUntilUnixMs\":600000", "\"blockedUntilUnixMs\":-1")), Json(good.Replace("\"npcId\":5", "\"npcId\":-2")), Json(good + "," + good), Json(good + "," + good.Replace("600000", "700000")) })
        { Assert.False(CustomerOrderRejectCooldownCodec.TryDeserialize(text, out var state, out var error)); Assert.Equal("customer-order-cooldown-state-invalid", error); Assert.Null(state); }
        Assert.False(CustomerOrderRejectCooldownCodec.TryDeserialize(Json(good.Replace("600000", "9223372036854775808")), out _, out var overflowUntil)); Assert.Equal("customer-order-cooldown-schema-invalid", overflowUntil);
        Assert.False(CustomerOrderRejectCooldownCodec.TryDeserialize(Json(good.Replace("\"npcId\":5", "\"npcId\":-9223372036854775809")), out _, out var overflowNpc)); Assert.Equal("customer-order-cooldown-schema-invalid", overflowNpc);
        Assert.Throws<ArgumentException>(() => CustomerOrderRejectCooldownCodec.Serialize(null));
        Assert.Throws<ArgumentException>(() => CustomerOrderRejectCooldownCodec.Serialize(new CustomerOrderRejectCooldownSnapshot(null!)));
        Assert.Throws<ArgumentException>(() => CustomerOrderRejectCooldownCodec.Serialize(Snap(new CustomerOrderRejectCooldownEntry(0, 600000))));
        Assert.Throws<ArgumentException>(() => CustomerOrderRejectCooldownCodec.Serialize(Snap(new CustomerOrderRejectCooldownEntry(5, 0))));
        Assert.Throws<ArgumentException>(() => CustomerOrderRejectCooldownCodec.Serialize(Snap(new CustomerOrderRejectCooldownEntry(5, 600000), new CustomerOrderRejectCooldownEntry(5, 700000))));
    }
}