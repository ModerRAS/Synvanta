using Xunit;

namespace MyGardenWorld.Rules.Tests;

/// <summary>Depth-boundary coverage for the strict v1 codecs: MaxDepth 8 counts the
/// root value as depth 1. Depth 8 parses (then schema/type validation decides),
/// depth 9 fails parsing and maps to the codec's json-invalid error.</summary>
public sealed class FlowerRackSellAttemptCodecDepthTests
{
    private static string ArrayNested(int depth) => new string('[', depth) + "1" + new string(']', depth);

    private static string EntryWithNested(int nestedArrays) =>
        "{\"version\":1,\"entries\":[{\"attemptId\":1,\"dayKey\":\"2026-12-28\",\"sellKey\":\"sell-batch-1\",\"plannedItemCount\":3,\"sentUnixMs\":1000,\"phase\":1,\"rejection\":-1,\"nested\":" +
        new string('[', nestedArrays) + "1" + new string(']', nestedArrays) + "}]}";

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(7)]
    [InlineData(8)]
    public void array_nesting_up_to_depth_eight_parses_then_rejects_root_kind(int depth)
    {
        // Arrays parse within the limit; the root is not an object, so the codec
        // reports schema-invalid rather than json-invalid.
        Assert.False(MyGardenWorld.Rules.FlowerRack.FlowerRackSellAttemptCodec.TryDeserialize(ArrayNested(depth), out var ledger, out var error));
        Assert.Null(ledger);
        Assert.Equal("flower-rack-sell-attempt-schema-invalid", error);
    }

    [Theory]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(64)]
    public void array_nesting_beyond_depth_eight_is_json_invalid(int depth)
    {
        Assert.False(MyGardenWorld.Rules.FlowerRack.FlowerRackSellAttemptCodec.TryDeserialize(ArrayNested(depth), out var ledger, out var error));
        Assert.Null(ledger);
        Assert.Equal("flower-rack-sell-attempt-json-invalid", error);
    }

    [Theory]
    [InlineData(1, "flower-rack-sell-attempt-schema-invalid")]
    [InlineData(4, "flower-rack-sell-attempt-schema-invalid")]
    [InlineData(5, "flower-rack-sell-attempt-schema-invalid")]
    [InlineData(6, "flower-rack-sell-attempt-json-invalid")]
    [InlineData(7, "flower-rack-sell-attempt-json-invalid")]
    public void entry_nested_field_depth_boundary(int nestedArrays, string expectedError)
    {
        Assert.False(MyGardenWorld.Rules.FlowerRack.FlowerRackSellAttemptCodec.TryDeserialize(EntryWithNested(nestedArrays), out var ledger, out var error));
        Assert.Null(ledger);
        Assert.Equal(expectedError, error);
    }

    [Fact]
    public void valid_ledger_is_not_depth_rejected()
    {
        Assert.True(MyGardenWorld.Rules.FlowerRack.FlowerRackSellAttemptCodec.TryDeserialize(
            "{\"version\":1,\"entries\":[{\"attemptId\":1,\"dayKey\":\"2026-12-28\",\"sellKey\":\"sell-batch-1\",\"plannedItemCount\":3,\"sentUnixMs\":1000,\"phase\":1,\"rejection\":-1}]}", out var ledger, out var error));
        Assert.NotNull(ledger);
        Assert.Null(error);
    }
}
