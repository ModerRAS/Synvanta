using MyGardenWorld.Rules.MaterialShop;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class MaterialShopPurchaseAttemptCodecTests
{
    private static MaterialShopPurchaseAttemptLedger Sample() =>
        MaterialShopPurchaseAttemptRules.Reserve(MaterialShopPurchaseAttemptLedger.Empty, 1, "2026-12-28", 7, 100, 100).State;

    [Fact]
    public void round_trips()
    {
        var json = MaterialShopPurchaseAttemptCodec.Serialize(Sample());
        Assert.True(MaterialShopPurchaseAttemptCodec.TryDeserialize(json, out var ledger, out var error));
        Assert.Null(error);
        Assert.NotNull(ledger);
        Assert.True(ledger!.Equals(Sample()));
    }

    [Fact]
    public void strict_rejects_extra_field_bad_version_and_empty()
    {
        var json = MaterialShopPurchaseAttemptCodec.Serialize(Sample());
        Assert.False(MaterialShopPurchaseAttemptCodec.TryDeserialize(json.Replace("\"version\":1", "\"version\":2"), out _, out var vErr));
        Assert.Equal("material-shop-purchase-attempt-version-unsupported", vErr);
        Assert.False(MaterialShopPurchaseAttemptCodec.TryDeserialize(json.Replace("\"rejection\":-1", "\"rejection\":-1,\"extra\":1"), out _, out _));
        Assert.False(MaterialShopPurchaseAttemptCodec.TryDeserialize(" ", out _, out var eErr));
        Assert.Equal("material-shop-purchase-attempt-json-empty", eErr);
        Assert.False(MaterialShopPurchaseAttemptCodec.TryDeserialize("not json", out _, out var jErr));
        Assert.Equal("material-shop-purchase-attempt-json-invalid", jErr);
    }

    [Fact]
    public void serialize_invalid_throws() => Assert.Throws<ArgumentException>(() => MaterialShopPurchaseAttemptCodec.Serialize(null));
}