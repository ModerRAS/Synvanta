using System.Text.Json;
using MyGardenWorld.Rules.Cultivation;

namespace MyGardenWorld.Rules.Tests;

public sealed class CultivationCooldownCodecTests
{
    [Fact]
    public void Version_one_exact_shape_roundtrips_independent_chain_values_and_empty()
    {
        var empty = new CultivationCooldownLedger(CultivationFailureCooldownRules.Empty, CultivationFailureCooldownRules.Empty);
        var expected = "{\"version\":1,\"startBlockedUntilUnixMs\":null,\"recvBlockedUntilUnixMs\":null}";
        Assert.Equal(expected, CultivationCooldownCodec.Serialize(empty)); Assert.True(CultivationCooldownCodec.IsValid(empty));
        Assert.True(CultivationCooldownCodec.TryDeserialize(expected, out var readEmpty, out var errorEmpty)); Assert.Null(errorEmpty); Assert.Equal(empty, readEmpty);
        var busy = new CultivationCooldownLedger(new(123456789), new(42));
        var json = CultivationCooldownCodec.Serialize(busy);
        Assert.Equal("{\"version\":1,\"startBlockedUntilUnixMs\":123456789,\"recvBlockedUntilUnixMs\":42}", json);
        using (var doc = JsonDocument.Parse(json)) { Assert.Equal(3, doc.RootElement.EnumerateObject().Count()); Assert.Equal(1, doc.RootElement.GetProperty("version").GetInt32()); Assert.Equal(42, doc.RootElement.GetProperty("recvBlockedUntilUnixMs").GetInt64()); }
        Assert.True(CultivationCooldownCodec.TryDeserialize(json, out var read, out var error)); Assert.Null(error); Assert.Equal(busy, read); Assert.Equal(new CultivationFailureCooldown(123456789), read!.Start); Assert.Equal(new CultivationFailureCooldown(42), read.Recv);
    }

    [Fact]
    public void Malformed_wrong_shape_duplicate_unknown_or_mistyped_fields_fail_without_partial_ledger()
    {
        foreach (var text in new string?[] { null, "", " \n" }) { Assert.False(CultivationCooldownCodec.TryDeserialize(text, out var l, out var e)); Assert.Equal("cultivation-cooldown-json-empty", e); Assert.Null(l); }
        foreach (var text in new[] { "{", "{\"version\":1", "{\"version\":1,\"startBlockedUntilUnixMs\":null,\"recvBlockedUntilUnixMs\":null}x" }) { Assert.False(CultivationCooldownCodec.TryDeserialize(text, out _, out var e)); Assert.Equal("cultivation-cooldown-json-invalid", e); }
        var valid = "{\"version\":1,\"startBlockedUntilUnixMs\":null,\"recvBlockedUntilUnixMs\":null}";
        var bads = new[] { "null", "[]", "1", "\"x\"", "{}", "{\"version\":1}", valid.Replace("\"version\":1", "\"version\":1.0"), valid.Replace("\"version\":1", "\"version\":\"1\""),
            valid.Replace("\"startBlockedUntilUnixMs\":null", "\"startBlockedUntilUnixMs\":\"1\""), valid.Replace("\"recvBlockedUntilUnixMs\":null", "\"recvBlockedUntilUnixMs\":1.5"), valid.Replace("\"recvBlockedUntilUnixMs\":null", "\"recvBlockedUntilUnixMs\":true"),
            valid.Replace("\"version\":1,", "\"version\":1,\"version\":1,"), valid.Replace("\"version\":1,", "\"version\":1,\"extra\":null,"), valid.Replace("\"recvBlockedUntilUnixMs\":null", "\"recvUntilUnixMs\":null") };
        foreach (var text in bads) { Assert.False(CultivationCooldownCodec.TryDeserialize(text, out var l, out var e)); Assert.Equal("cultivation-cooldown-schema-invalid", e); Assert.Null(l); }
    }

    [Fact]
    public void Unsupported_version_and_zero_negative_or_out_of_range_targets_are_rejected_and_invalid_cannot_serialize()
    {
        var valid = "{\"version\":1,\"startBlockedUntilUnixMs\":null,\"recvBlockedUntilUnixMs\":null}";
        foreach (var v in new[] { "0", "2", "-1" }) { Assert.False(CultivationCooldownCodec.TryDeserialize(valid.Replace("\"version\":1", "\"version\":" + v), out var l, out var e)); Assert.Equal("cultivation-cooldown-version-unsupported", e); Assert.Null(l); }
        Assert.False(CultivationCooldownCodec.TryDeserialize(valid.Replace("\"version\":1", "\"version\":2147483648"), out _, out var overflow)); Assert.Equal("cultivation-cooldown-schema-invalid", overflow);
        foreach (var bad in new[] { "0", "-1", "9223372036854775808" })
        {
            var text = valid.Replace("\"startBlockedUntilUnixMs\":null", "\"startBlockedUntilUnixMs\":" + bad); Assert.False(CultivationCooldownCodec.TryDeserialize(text, out _, out var e)); Assert.Equal(bad == "9223372036854775808" ? "cultivation-cooldown-schema-invalid" : "cultivation-cooldown-state-invalid", e);
            var other = valid.Replace("\"recvBlockedUntilUnixMs\":null", "\"recvBlockedUntilUnixMs\":" + bad); Assert.False(CultivationCooldownCodec.TryDeserialize(other, out _, out e)); Assert.Equal(bad == "9223372036854775808" ? "cultivation-cooldown-schema-invalid" : "cultivation-cooldown-state-invalid", e);
        }
        Assert.True(CultivationCooldownCodec.TryDeserialize(valid.Replace("\"recvBlockedUntilUnixMs\":null", "\"recvBlockedUntilUnixMs\":9223372036854775807"), out var max, out _)); Assert.Equal(long.MaxValue, max!.Recv.BlockedUntilUnixMs);
        Assert.Throws<ArgumentException>(() => CultivationCooldownCodec.Serialize(null)); Assert.False(CultivationCooldownCodec.IsValid(null));
        Assert.Throws<ArgumentException>(() => CultivationCooldownCodec.Serialize(new(new(0), CultivationFailureCooldownRules.Empty)));
        Assert.Throws<ArgumentException>(() => CultivationCooldownCodec.Serialize(new(CultivationFailureCooldownRules.Empty, new(-1))));
    }
}
