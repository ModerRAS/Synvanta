using System.Collections.Immutable;
using MyGardenWorld.Rules.MaterialShop;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class MaterialShopRefreshAttemptCodecTests
{
    private static MaterialShopRefreshAttemptLedger Sample() => new(ImmutableArray.Create(
        new MaterialShopRefreshAttemptEntry("2026-12-28", 1, 0, 1, MaterialShopRefreshAttemptPhase.Confirmed, null),
        new MaterialShopRefreshAttemptEntry("2026-12-28", 2, 4, 7, MaterialShopRefreshAttemptPhase.Rejected, MaterialShopRefreshRejection.CostOverLimit)));

    [Fact]
    public void RoundTripPreservesEntries()
    {
        var ledger = Sample();
        Assert.True(MaterialShopRefreshAttemptCodec.TryDeserialize(MaterialShopRefreshAttemptCodec.Serialize(ledger), out var decoded));
        Assert.Equal(ledger.Entries.ToArray(), decoded!.Entries.ToArray());
    }

    [Fact]
    public void EmptyLedgerRoundTrips()
    {
        Assert.True(MaterialShopRefreshAttemptCodec.TryDeserialize(MaterialShopRefreshAttemptCodec.Serialize(MaterialShopRefreshAttemptLedger.Empty), out var decoded));
        Assert.Empty(decoded!.Entries);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("{\"version\":2,\"entries\":[]}")]
    [InlineData("{\"version\":1,\"entries\":[],\"extra\":1}")]
    [InlineData("{\"version\":1,\"entries\":[{\"dayKey\":\"2026-12-28\",\"refreshNo\":1,\"expectedCostYuanbao\":0,\"expectedMrCountAfter\":1,\"phase\":\"Bogus\",\"rejection\":null}]}")]
    [InlineData("{\"version\":1,\"entries\":[{\"dayKey\":\"2026-12-28\",\"refreshNo\":0,\"expectedCostYuanbao\":0,\"expectedMrCountAfter\":1,\"phase\":\"Reserved\",\"rejection\":null}]}")]
    [InlineData("{\"version\":1,\"entries\":[{\"dayKey\":\"2026-12-28\",\"refreshNo\":1,\"expectedCostYuanbao\":0,\"expectedMrCountAfter\":1,\"phase\":\"Reserved\"}]}")]
    [InlineData("{\"version\":1,\"entries\":[{\"dayKey\":\"2026-12-28\",\"refreshNo\":1,\"expectedCostYuanbao\":0,\"expectedMrCountAfter\":1,\"phase\":\"Reserved\",\"rejection\":\"Bogus\"}]}")]
    public void StrictRejectsMalformed(string? json)
    {
        Assert.False(MaterialShopRefreshAttemptCodec.TryDeserialize(json, out _));
    }

    [Theory]
    [InlineData("{\"version\":1,\"entries\":[{\"dayKey\":\"2026-12-28\",\"refreshNo\":1,\"expectedCostYuanbao\":0,\"expectedMrCountAfter\":1,\"phase\":\"999\",\"rejection\":null}]}")]
    [InlineData("{\"version\":1,\"entries\":[{\"dayKey\":\"2026-12-28\",\"refreshNo\":1,\"expectedCostYuanbao\":0,\"expectedMrCountAfter\":1,\"phase\":\"1\",\"rejection\":null}]}")]
    [InlineData("{\"version\":1,\"entries\":[{\"dayKey\":\"2026-12-28\",\"refreshNo\":1,\"expectedCostYuanbao\":0,\"expectedMrCountAfter\":1,\"phase\":\"Reserved\",\"rejection\":\"ServerRejected\"}]}")]
    [InlineData("{\"version\":1,\"entries\":[{\"dayKey\":\"2026-12-28\",\"refreshNo\":1,\"expectedCostYuanbao\":0,\"expectedMrCountAfter\":1,\"phase\":\"Rejected\",\"rejection\":null}]}")]
    [InlineData("{\"version\":1,\"entries\":[{\"dayKey\":\"2026-12-28\",\"refreshNo\":1,\"expectedCostYuanbao\":0,\"expectedMrCountAfter\":1,\"phase\":\"Confirmed\",\"rejection\":null},{\"dayKey\":\"2026-12-28\",\"refreshNo\":1,\"expectedCostYuanbao\":0,\"expectedMrCountAfter\":2,\"phase\":\"Confirmed\",\"rejection\":null}]}")]
    [InlineData("{\"version\":1,\"version\":1,\"entries\":[]}")]
    [InlineData("{\"version\":1,\"entries\":[{\"dayKey\":\"2026-12-28\",\"dayKey\":\"2026-12-28\",\"refreshNo\":1,\"expectedCostYuanbao\":0,\"expectedMrCountAfter\":1,\"phase\":\"Reserved\",\"rejection\":null}]}")]
    [InlineData("{\"version\":1,\"entries\":[{\"dayKey\":\"bad\",\"refreshNo\":1,\"expectedCostYuanbao\":0,\"expectedMrCountAfter\":1,\"phase\":\"Reserved\",\"rejection\":null}]}")]
    public void StrictRejectsPairingNumericEnumDuplicateKeysAndBadDayKey(string json)
    {
        Assert.False(MaterialShopRefreshAttemptCodec.TryDeserialize(json, out _));
    }

    [Fact]
    public void OverCapacityLedgerFailsRoundTrip()
    {
        var builder = ImmutableArray.CreateBuilder<MaterialShopRefreshAttemptEntry>();
        for (var i = 1; i <= MaterialShopRefreshAttemptRules.MaxKeptAttempts + 1; i++)
            builder.Add(new MaterialShopRefreshAttemptEntry("2026-12-28", i, 0, i, MaterialShopRefreshAttemptPhase.Confirmed, null));
        var ledger = new MaterialShopRefreshAttemptLedger(builder.ToImmutable());
        Assert.False(MaterialShopRefreshAttemptRules.IsValid(ledger));
        Assert.Throws<ArgumentException>(() => MaterialShopRefreshAttemptCodec.Serialize(ledger));
    }

    [Fact]
    public void SerializeRejectsInvalidLedger()
    {
        var ledger = new MaterialShopRefreshAttemptLedger(ImmutableArray.Create(
            new MaterialShopRefreshAttemptEntry("2026-12-28", 1, 0, 1, MaterialShopRefreshAttemptPhase.Reserved, MaterialShopRefreshRejection.ServerRejected)));
        Assert.Throws<ArgumentException>(() => MaterialShopRefreshAttemptCodec.Serialize(ledger));
    }
}
