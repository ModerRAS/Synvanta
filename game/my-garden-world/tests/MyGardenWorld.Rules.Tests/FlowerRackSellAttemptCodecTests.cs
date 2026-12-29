using System.Collections.Immutable;
using MyGardenWorld.Rules.FlowerRack;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class FlowerRackSellAttemptCodecTests
{
    private static FlowerRackSellAttemptLedger Sample() => new(ImmutableArray.Create(
        new FlowerRackSellAttemptEntry(1, "2026-12-28", "sell-batch-1", 3, 1000, FlowerRackSellAttemptPhase.Pending, -1)));

    [Fact]
    public void round_trip_preserves_entries()
    {
        var json = FlowerRackSellAttemptCodec.Serialize(Sample());
        Assert.True(FlowerRackSellAttemptCodec.TryDeserialize(json, out var ledger, out var error));
        Assert.Null(error);
        Assert.True(Sample().Equals(ledger));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("{\"version\":2,\"entries\":[]}")]
    [InlineData("{\"version\":1,\"entries\":[],\"extra\":1}")]
    [InlineData("{\"version\":1,\"entries\":[{\"attemptId\":1,\"dayKey\":\"2026-12-28\",\"sellKey\":\"sell-batch-1\",\"plannedItemCount\":3,\"sentUnixMs\":1000,\"phase\":1}]}")]
    public void strict_deserialize_rejects_bad_shapes(string json)
    {
        Assert.False(FlowerRackSellAttemptCodec.TryDeserialize(json, out var ledger, out var error));
        Assert.Null(ledger);
        Assert.NotNull(error);
    }

    [Fact]
    public void deeply_nested_json_is_rejected_by_bounded_depth()
    {
        // Legal root object, but the nested field reaches depth 9 (root=1, entries=2,
        // entry=3, six nested arrays=4..9), so parsing itself fails: json-invalid.
        var json = EntryWithNested(nestedArrays: 6);
        Assert.False(FlowerRackSellAttemptCodec.TryDeserialize(json, out var ledger, out var error));
        Assert.Null(ledger);
        Assert.Equal("flower-rack-sell-attempt-json-invalid", error);
    }

    [Fact]
    public void depth_eight_nested_field_parses_but_is_type_rejected()
    {
        // Five nested arrays reach exactly depth 8, so parsing succeeds; the unknown
        // "nested" field is then rejected by schema validation, not by depth.
        var json = EntryWithNested(nestedArrays: 5);
        Assert.False(FlowerRackSellAttemptCodec.TryDeserialize(json, out var ledger, out var error));
        Assert.Null(ledger);
        Assert.Equal("flower-rack-sell-attempt-schema-invalid", error);
    }

    [Theory]
    [InlineData(5, "flower-rack-sell-attempt-schema-invalid")]
    [InlineData(6, "flower-rack-sell-attempt-json-invalid")]
    [InlineData(8, "flower-rack-sell-attempt-json-invalid")]
    [InlineData(12, "flower-rack-sell-attempt-json-invalid")]
    public void nested_field_depth_boundary_maps_to_expected_error(int nestedArrays, string expectedError)
    {
        Assert.False(FlowerRackSellAttemptCodec.TryDeserialize(EntryWithNested(nestedArrays), out var ledger, out var error));
        Assert.Null(ledger);
        Assert.Equal(expectedError, error);
    }

    [Theory]
    [InlineData("{\"version\":1,\"entries\":[],}")]
    [InlineData("{\"version\":1,\"entries\":[{\"attemptId\":1,\"dayKey\":\"2026-12-28\",\"sellKey\":\"sell-batch-1\",\"plannedItemCount\":3,\"sentUnixMs\":1000,\"phase\":1,\"rejection\":-1,}],}")]
    [InlineData("{\"version\":1,/* comment */\"entries\":[]}")]
    [InlineData("{\"version\":1,\"entries\":[]} // trailing comment")]
    public void strict_json_rejects_trailing_commas_and_comments(string json)
    {
        Assert.False(FlowerRackSellAttemptCodec.TryDeserialize(json, out var ledger, out var error));
        Assert.Null(ledger);
        Assert.Equal("flower-rack-sell-attempt-json-invalid", error);
    }

    private static string EntryWithNested(int nestedArrays) =>
        "{\"version\":1,\"entries\":[{\"attemptId\":1,\"dayKey\":\"2026-12-28\",\"sellKey\":\"sell-batch-1\",\"plannedItemCount\":3,\"sentUnixMs\":1000,\"phase\":1,\"rejection\":-1,\"nested\":" +
        new string('[', nestedArrays) + "1" + new string(']', nestedArrays) + "}]}";

    [Fact]
    public void serialize_rejects_invalid_ledger() => Assert.Throws<ArgumentException>(() =>
        FlowerRackSellAttemptCodec.Serialize(new FlowerRackSellAttemptLedger(ImmutableArray.Create(
            new FlowerRackSellAttemptEntry(1, " ", "sell-batch-1", 3, 1000, FlowerRackSellAttemptPhase.Reserved, -1)))));

    [Theory]
    [InlineData("2026-2-3")]
    [InlineData("2026-02-30")]
    [InlineData(" 2026-12-28")]
    [InlineData("2026-12-28 ")]
    [InlineData("2026/12/28")]
    public void deserialize_rejects_non_canonical_day_key(string dayKey)
    {
        var json = "{\"version\":1,\"entries\":[{\"attemptId\":1,\"dayKey\":" + "\"" + dayKey + "\"" + ",\"sellKey\":\"sell-batch-1\",\"plannedItemCount\":3,\"sentUnixMs\":1000,\"phase\":1,\"rejection\":-1}]}";
        Assert.False(FlowerRackSellAttemptCodec.TryDeserialize(json, out var ledger, out var error));
        Assert.Null(ledger);
        Assert.NotNull(error);
    }

    [Theory]
    [InlineData("2026-2-3")]
    [InlineData("2026-02-30")]
    [InlineData("2026-12-28 ")]
    public void serialize_rejects_non_canonical_day_key(string dayKey) => Assert.Throws<ArgumentException>(() =>
        FlowerRackSellAttemptCodec.Serialize(new FlowerRackSellAttemptLedger(ImmutableArray.Create(
            new FlowerRackSellAttemptEntry(1, dayKey, "sell-batch-1", 3, 1000, FlowerRackSellAttemptPhase.Reserved, -1)))));
}
