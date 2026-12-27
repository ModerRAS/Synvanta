using System.Collections.Immutable;
using System.Text.Json;
using MyGardenWorld.Rules.SpecialOrders;

namespace MyGardenWorld.Rules.Tests;

public sealed class SpecialOrderVideoFailureCooldownCodecTests
{
    private const string EmptyJson = "{\"version\":1,\"entries\":[]}";
    private static ImmutableDictionary<SpecialOrderVideoCooldownKey, long> One() => ImmutableDictionary<SpecialOrderVideoCooldownKey, long>.Empty.Add(new(19, SpecialOrderVideoCooldownScope.Kind, 7), 300000);
    private static SpecialOrderVideoCooldownKey K(long share, int scope, long id) => new(share, (SpecialOrderVideoCooldownScope)scope, id);

    [Fact]
    public void Version_one_roundtrips_empty_and_sorted_boxes_and_kinds_at_numeric_boundaries()
    {
        Assert.Equal(EmptyJson, SpecialOrderVideoFailureCooldownCodec.Serialize(ImmutableDictionary<SpecialOrderVideoCooldownKey, long>.Empty)); Assert.True(SpecialOrderVideoFailureCooldownCodec.TryDeserialize(EmptyJson, out var empty, out var error)); Assert.Null(error); Assert.Empty(empty!);
        var state = ImmutableDictionary<SpecialOrderVideoCooldownKey, long>.Empty.Add(K(long.MaxValue, 2, long.MaxValue), long.MaxValue).Add(K(34, 1, 8), 601000).Add(K(19, 2, 101), 300000).Add(K(19, 1, 8), 300001).Add(K(19, 1, 7), 1_000_000);
        var json = SpecialOrderVideoFailureCooldownCodec.Serialize(state); Assert.Equal("{\"version\":1,\"entries\":[{\"shareId\":19,\"scope\":1,\"scopeId\":7,\"untilUnixMs\":1000000},{\"shareId\":19,\"scope\":1,\"scopeId\":8,\"untilUnixMs\":300001},{\"shareId\":19,\"scope\":2,\"scopeId\":101,\"untilUnixMs\":300000},{\"shareId\":34,\"scope\":1,\"scopeId\":8,\"untilUnixMs\":601000},{\"shareId\":9223372036854775807,\"scope\":2,\"scopeId\":9223372036854775807,\"untilUnixMs\":9223372036854775807}]}", json);
        Assert.True(SpecialOrderVideoFailureCooldownCodec.TryDeserialize(json, out var read, out error)); Assert.Null(error); Assert.Equal(state.Count, read!.Count); foreach (var pair in state) Assert.Equal(pair.Value, read[pair.Key]);
        using var doc = JsonDocument.Parse(json); Assert.Equal(2, doc.RootElement.EnumerateObject().Count()); Assert.Equal(1, doc.RootElement.GetProperty("version").GetInt32()); Assert.Equal(5, doc.RootElement.GetProperty("entries").GetArrayLength());
    }

    [Fact]
    public void Empty_syntax_root_duplicate_unknown_and_mistyped_fields_never_return_partial_state()
    {
        foreach (var text in new string?[] { null, "", " \t" }) { Assert.False(SpecialOrderVideoFailureCooldownCodec.TryDeserialize(text, out var state, out var error)); Assert.Equal("special-video-cooldown-json-empty", error); Assert.Null(state); }
        foreach (var text in new[] { "{", EmptyJson + " trailing", "{\"version\":1,\"entries\":[}" }) { Assert.False(SpecialOrderVideoFailureCooldownCodec.TryDeserialize(text, out _, out var error)); Assert.Equal("special-video-cooldown-json-invalid", error); }
        foreach (var text in new[] { "null", "[]", "1", "\"x\"", "{}" }) { Assert.False(SpecialOrderVideoFailureCooldownCodec.TryDeserialize(text, out _, out var error)); Assert.Equal("special-video-cooldown-schema-invalid", error); }
        var entry = "{\"shareId\":19,\"scope\":1,\"scopeId\":7,\"untilUnixMs\":300000}";
        var bads = new[] { EmptyJson.Replace("\"version\":1", "\"version\":1,\"version\":1"), EmptyJson.Replace("\"version\":1", "\"version\":1,\"extra\":null"), EmptyJson.Replace("\"version\":1", "\"version\":\"1\""), EmptyJson.Replace("\"entries\":[]", "\"entries\":{}"), EmptyJson.Replace("\"entries\":[]", "\"entries\":[],\"entries\":[]"), EmptyJson.Replace("\"entries\":[]", "\"entries\":[null]"), EmptyJson.Replace("\"entries\":[]", "\"entries\":[{\"shareId\":19,\"scope\":1,\"scopeId\":7}]"), EmptyJson.Replace("\"entries\":[]", "\"entries\":[" + entry.Replace("\"scope\":1", "\"scope\":\"1\"") + "]"), EmptyJson.Replace("\"entries\":[]", "\"entries\":[" + entry.Replace("\"untilUnixMs\":300000", "\"untilUnixMs\":300000.0") + "]"), EmptyJson.Replace("\"entries\":[]", "\"entries\":[" + entry.Replace("\"shareId\":19", "\"shareId\":19,\"extra\":0") + "]"), EmptyJson.Replace("\"entries\":[]", "\"entries\":[" + entry.Replace("\"shareId\":19", "\"shareId\":19,\"shareId\":19") + "]") };
        foreach (var text in bads) { Assert.False(SpecialOrderVideoFailureCooldownCodec.TryDeserialize(text, out var state, out var error)); Assert.Equal("special-video-cooldown-schema-invalid", error); Assert.Null(state); }
    }

    [Fact]
    public void Unsupported_version_invalid_entries_duplicates_overflow_and_invalid_serialization_are_rejected()
    {
        foreach (var version in new[] { "0", "2", "-1", "2147483648" }) { Assert.False(SpecialOrderVideoFailureCooldownCodec.TryDeserialize(EmptyJson.Replace("\"version\":1", "\"version\":" + version), out _, out var error)); Assert.Equal(version == "2147483648" ? "special-video-cooldown-schema-invalid" : "special-video-cooldown-version-unsupported", error); }
        string Entry(long share, int scope, long id, long until) => EmptyJson.Replace("\"entries\":[]", "\"entries\":[{\"shareId\":" + share + ",\"scope\":" + scope + ",\"scopeId\":" + id + ",\"untilUnixMs\":" + until + "}]");
        foreach (var json in new[] { Entry(19, 1, 7, 0), Entry(19, 1, 7, 299999), Entry(19, 1, 7, -1), Entry(0, 1, 7, 300000), Entry(19, 0, 7, 300000), Entry(19, 99, 7, 300000), Entry(19, 1, 9, 300000), Entry(19, 1, 0, 300000), Entry(19, 2, 0, 300000), EmptyJson.Replace("\"entries\":[]", "\"entries\":[{\"shareId\":19,\"scope\":2,\"scopeId\":101,\"untilUnixMs\":300000},{\"shareId\":19,\"scope\":2,\"scopeId\":101,\"untilUnixMs\":600000}]") })
        { Assert.False(SpecialOrderVideoFailureCooldownCodec.TryDeserialize(json, out var state, out var error)); Assert.Equal("special-video-cooldown-state-invalid", error); Assert.Null(state); }
        Assert.False(SpecialOrderVideoFailureCooldownCodec.TryDeserialize(Entry(19, 1, 7, long.MaxValue).Replace("9223372036854775807", "9223372036854775808"), out _, out var overflow)); Assert.Equal("special-video-cooldown-schema-invalid", overflow);
        Assert.Throws<ArgumentException>(() => SpecialOrderVideoFailureCooldownCodec.Serialize(null)); Assert.Throws<ArgumentException>(() => SpecialOrderVideoFailureCooldownCodec.Serialize(ImmutableDictionary<SpecialOrderVideoCooldownKey, long>.Empty.Add(K(19, 1, 7), 299999))); Assert.Throws<ArgumentException>(() => SpecialOrderVideoFailureCooldownCodec.Serialize(ImmutableDictionary<SpecialOrderVideoCooldownKey, long>.Empty.Add(K(0, 1, 7), 300000))); Assert.Throws<ArgumentException>(() => SpecialOrderVideoFailureCooldownCodec.Serialize(ImmutableDictionary<SpecialOrderVideoCooldownKey, long>.Empty.Add(K(19, 2, 0), 300000)));
    }
}
