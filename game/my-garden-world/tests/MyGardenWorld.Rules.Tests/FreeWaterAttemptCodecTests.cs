using System.Collections.Immutable;
using MyGardenWorld.Rules.GardenWater;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class FreeWaterAttemptCodecTests
{
    [Fact]
    public void roundtrip_preserves_entries()
    {
        var ledger = new FreeWaterAttemptLedger(ImmutableArray.Create(
            new FreeWaterAttemptEntry(1, "2026-12-28", 0, 1000, FreeWaterAttemptPhase.Pending, -1),
            new FreeWaterAttemptEntry(2, "2026-12-28", 1, 1001, FreeWaterAttemptPhase.Rejected, (int)FreeWaterRejectionCategory.AlreadyReceived)));
        Assert.True(FreeWaterAttemptCodec.TryDeserialize(FreeWaterAttemptCodec.Serialize(ledger), out var decoded, out var error));
        Assert.Null(error);
        Assert.Equal(ledger.Entries.ToArray(), decoded!.Entries.ToArray());
    }

    [Fact]
    public void strict_rejects_extra_fields_wrong_version_and_bad_phase()
    {
        Assert.False(FreeWaterAttemptCodec.TryDeserialize("{\"version\":1,\"entries\":[],\"extra\":1}", out _, out _));
        Assert.False(FreeWaterAttemptCodec.TryDeserialize("{\"version\":2,\"entries\":[]}", out _, out _));
        Assert.False(FreeWaterAttemptCodec.TryDeserialize("{\"version\":1,\"entries\":[{\"attemptId\":1,\"dayKey\":\"2026-12-28\",\"slotIndex\":0,\"sentUnixMs\":1,\"phase\":9,\"rejection\":-1}]}", out _, out _));
        Assert.False(FreeWaterAttemptCodec.TryDeserialize("{\"version\":1,\"entries\":[{\"attemptId\":1,\"dayKey\":\"2026-12-28\",\"slotIndex\":0,\"sentUnixMs\":1,\"phase\":0,\"rejection\":-1,\"extra\":1}]}", out _, out _));
        Assert.False(FreeWaterAttemptCodec.TryDeserialize("not-json", out _, out _));
    }

    [Fact]
    public void empty_serializes_and_roundtrips()
    {
        Assert.Equal("{\"version\":1,\"entries\":[]}", FreeWaterAttemptCodec.Serialize(FreeWaterAttemptLedger.Empty));
        Assert.True(FreeWaterAttemptCodec.TryDeserialize("{\"version\":1,\"entries\":[]}", out var decoded, out _));
        Assert.Empty(decoded!.Entries);
    }
}
