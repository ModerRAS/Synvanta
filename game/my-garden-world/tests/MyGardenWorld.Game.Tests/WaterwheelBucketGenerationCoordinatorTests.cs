using MyGardenWorld.Game.Waterwheel;
using MyGardenWorld.Rules.GardenWater;
using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Host.Tests;

public sealed class WaterwheelBucketGenerationCoordinatorTests : IDisposable
{
    private const long Noon = 1_798_453_200_000L; // 2026-12-28T12:00:00Z

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mgw-bucket-generation-" + Guid.NewGuid().ToString("N"));

    private static readonly TimeZoneInfo Utc = TimeZoneInfo.Utc;

    private static readonly WaterwheelStaticConfig Config =
        new(true, null, 60, 5, 8, Array.Empty<WaterwheelRewardBand>());

    private WaterwheelBucketGenerationFileStore Store() => new(Path.Combine(_directory, "generation.json"), new FileSystemLedgerStorage());

    [Fact]
    public void Codec_round_trips_state_and_rejects_bad_shapes()
    {
        var state = new WaterwheelBucketGenerationState("2026-12-28", 1, Noon + 60_000, Noon);
        Assert.True(WaterwheelBucketGenerationCodec.TryDeserialize(WaterwheelBucketGenerationCodec.Serialize(state), out var back, out _));
        Assert.Equal(state, back);
        Assert.False(WaterwheelBucketGenerationCodec.TryDeserialize(@"{""version"":1,""dayKey"":""2026-12-28"",""storedBucketCount"":0,""nextGenerationAtUnixMs"":1798453200000,""lastObservedAtUnixMs"":1798453200000}", out _, out _));
        Assert.False(WaterwheelBucketGenerationCodec.TryDeserialize(@"{""version"":1,""dayKey"":""2026-13-01"",""storedBucketCount"":0,""nextGenerationAtUnixMs"":null,""lastObservedAtUnixMs"":1798453200000}", out _, out _));
        Assert.False(WaterwheelBucketGenerationCodec.TryDeserialize(@"{""version"":1,""dayKey"":""2026-12-28"",""storedBucketCount"":-1,""nextGenerationAtUnixMs"":null,""lastObservedAtUnixMs"":1798453200000}", out _, out _));
    }

    [Fact]
    public void Plan_and_persist_creates_then_generates_and_unchanged_repeat_does_not_write()
    {
        var store = Store();
        var first = WaterwheelBucketGenerationCoordinator.PlanAndPersist(store, 8, Config, Noon, Utc);
        Assert.Equal(WaterwheelBucketGenerationCoordinator.CoordinatorOutcome.Applied, first.Outcome);
        Assert.True(first.Plan.Valid);
        Assert.Equal(new WaterwheelBucketGenerationState("2026-12-28", 0, Noon + 60_000, Noon), store.Read().State);
        var repeat = WaterwheelBucketGenerationCoordinator.PlanAndPersist(store, 8, Config, Noon, Utc);
        Assert.Equal(WaterwheelBucketGenerationCoordinator.CoordinatorOutcome.Unchanged, repeat.Outcome);
        var later = WaterwheelBucketGenerationCoordinator.PlanAndPersist(store, 8, Config, Noon + 61_000, Utc);
        Assert.Equal(WaterwheelBucketGenerationCoordinator.CoordinatorOutcome.Applied, later.Outcome);
        Assert.Equal(1L, later.Plan.GeneratedBucketCount);
        Assert.Equal(new WaterwheelBucketGenerationState("2026-12-28", 1, Noon + 120_000, Noon + 61_000), store.Read().State);
    }

    [Fact]
    public void Corrupt_store_is_unavailable_and_file_is_unchanged()
    {
        var store = Store();
        Directory.CreateDirectory(_directory);
        File.WriteAllText(store.FullPath, "{not-json");
        var evaluation = WaterwheelBucketGenerationCoordinator.PlanAndPersist(store, 8, Config, Noon, Utc);
        Assert.Equal(WaterwheelBucketGenerationCoordinator.CoordinatorOutcome.Unavailable, evaluation.Outcome);
        Assert.False(evaluation.Plan.Valid);
        Assert.Equal("{not-json", File.ReadAllText(store.FullPath));
    }

    [Fact]
    public void Plan_and_persist_under_held_lease_is_unavailable_then_applies_after_release()
    {
        var store = Store();
        using var lease = store.TryAcquireExclusiveLease(out var leaseError);
        Assert.NotNull(lease);
        Assert.Null(leaseError);
        var busy = WaterwheelBucketGenerationCoordinator.PlanAndPersist(store, 8, Config, Noon, Utc);
        Assert.Equal(WaterwheelBucketGenerationCoordinator.CoordinatorOutcome.Unavailable, busy.Outcome);
        Assert.False(busy.Plan.Valid);
        Assert.Equal("waterwheel-generation-ledger-lock-unavailable", busy.Plan.Reason);
        Assert.False(File.Exists(store.FullPath));
        lease.Dispose();
        var applied = WaterwheelBucketGenerationCoordinator.PlanAndPersist(store, 8, Config, Noon, Utc);
        Assert.Equal(WaterwheelBucketGenerationCoordinator.CoordinatorOutcome.Applied, applied.Outcome);
        Assert.True(applied.Plan.Valid);
        Assert.Equal(new WaterwheelBucketGenerationState("2026-12-28", 0, Noon + 60_000, Noon), store.Read().State);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}