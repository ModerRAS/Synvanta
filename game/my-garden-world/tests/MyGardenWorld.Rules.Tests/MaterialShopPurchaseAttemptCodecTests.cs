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
    public void non_increasing_reserve_rejected_and_valid_ledger_round_trips()
    {
        var first = MaterialShopPurchaseAttemptRules.Reserve(MaterialShopPurchaseAttemptLedger.Empty, 5, "2026-12-28", 7, 100, 100);
        Assert.True(first.Accepted);
        Assert.False(MaterialShopPurchaseAttemptRules.Reserve(first.State, 2, "2026-12-28", 8, 50, 200).Accepted);
        var next = MaterialShopPurchaseAttemptRules.Reserve(first.State, 6, "2026-12-28", 8, 50, 200);
        Assert.True(next.Accepted);
        Assert.True(MaterialShopPurchaseAttemptRules.IsValid(next.State));
        var json = MaterialShopPurchaseAttemptCodec.Serialize(next.State);
        Assert.True(MaterialShopPurchaseAttemptCodec.TryDeserialize(json, out var ledger, out var error));
        Assert.Null(error);
        Assert.NotNull(ledger);
        Assert.True(ledger!.Equals(next.State));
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

    [Fact]
    public void deserialize_rejects_non_canonical_day_key()
    {
        var json = MaterialShopPurchaseAttemptCodec.Serialize(Sample());
        Assert.False(MaterialShopPurchaseAttemptCodec.TryDeserialize(json.Replace("2026-12-28", "2026-2-3"), out _, out _));
    }
}