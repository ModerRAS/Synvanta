using MyGardenWorld.Game.SpecialOrders;
using MyGardenWorld.Rules.SpecialOrders;
using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Host.Tests;

public sealed class SpecialOrderStockFreezeCoordinatorTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mgw-stock-freeze-" + Guid.NewGuid().ToString("N"));

    private SpecialOrderStockFreezeFileStore Store() => new(Path.Combine(_directory, "freeze.json"), new FileSystemLedgerStorage());

    private static SpecialOrderFingerprint Fingerprint() =>
        SpecialOrderStockFreezeRules.TryCreateFingerprint(11, 22, 3, 1_700_000_000_000L, new long[] { 101, 102 })!;

    [Fact]
    public void Codec_round_trips_freeze_and_none_and_rejects_bad_shapes()
    {
        var freeze = SpecialOrderStockFreezeRules.TryRecordShortage(Fingerprint(), 101, 2)!;
        Assert.True(SpecialOrderStockFreezeCodec.TryDeserialize(SpecialOrderStockFreezeCodec.Serialize(freeze), out var back, out _));
        Assert.NotNull(back);
        Assert.True(SpecialOrderStockFreezeRules.Matches(back!.Fingerprint, freeze.Fingerprint));
        Assert.Equal(101L, back.MissingFlowerId);
        Assert.Equal(2L, back.ObservedInventoryAtError);
        Assert.True(SpecialOrderStockFreezeCodec.TryDeserialize(SpecialOrderStockFreezeCodec.Serialize(null), out var noneBack, out _));
        Assert.Null(noneBack);
        Assert.False(SpecialOrderStockFreezeCodec.TryDeserialize(@"{""version"":1,""freeze"":{""npcId"":11,""dialogId"":22,""finishCount"":3,""cTimeUtcMs"":1700000000000,""requiredFlowerIds"":[101,102],""missingFlowerId"":999,""observedInventoryAtError"":2}}", out _, out _));
        Assert.False(SpecialOrderStockFreezeCodec.TryDeserialize(@"{""version"":1,""freeze"":{""npcId"":11,""dialogId"":22,""finishCount"":3,""cTimeUtcMs"":1700000000000,""requiredFlowerIds"":[101,102],""missingFlowerId"":101,""observedInventoryAtError"":-1}}", out _, out _));
    }

    [Fact]
    public void Record_and_evaluate_block_until_inventory_recovers_or_fingerprint_changes()
    {
        var store = Store();
        Assert.Equal(SpecialOrderStockFreezeCoordinator.CoordinatorOutcome.Applied,
            SpecialOrderStockFreezeCoordinator.RecordShortage(store, Fingerprint(), 101, 2));
        var blocked = SpecialOrderStockFreezeCoordinator.EvaluateFreeze(store, Fingerprint(), 2);
        Assert.False(blocked.StoreUnavailable);
        Assert.True(blocked.Decision.FreezeActive);
        var recovered = SpecialOrderStockFreezeCoordinator.EvaluateFreeze(store, Fingerprint(), 3);
        Assert.False(recovered.Decision.FreezeActive);
        var changed = SpecialOrderStockFreezeRules.TryCreateFingerprint(11, 22, 4, 1_700_000_000_000L, new long[] { 101, 102 })!;
        Assert.False(SpecialOrderStockFreezeCoordinator.EvaluateFreeze(store, changed, 2).Decision.FreezeActive);
        Assert.Equal(SpecialOrderStockFreezeCoordinator.CoordinatorOutcome.Rejected,
            SpecialOrderStockFreezeCoordinator.RecordShortage(store, Fingerprint(), 999, 0));
    }

    [Fact]
    public void Leased_record_and_evaluate_work_and_busy_lease_fails_conservative()
    {
        var store = Store();
        Assert.Equal(SpecialOrderStockFreezeCoordinator.CoordinatorOutcome.Applied,
            SpecialOrderStockFreezeCoordinator.RecordShortage(store, Fingerprint(), 101, 2));
        var blocked = SpecialOrderStockFreezeCoordinator.EvaluateFreeze(store, Fingerprint(), 2);
        Assert.False(blocked.StoreUnavailable); Assert.True(blocked.Decision.FreezeActive);
        using var held = store.TryAcquireExclusiveLease(out var holdError);
        Assert.NotNull(held); Assert.Null(holdError);
        Assert.Equal(SpecialOrderStockFreezeCoordinator.CoordinatorOutcome.Unavailable,
            SpecialOrderStockFreezeCoordinator.RecordShortage(store, Fingerprint(), 101, 2));
        var leaseBlocked = SpecialOrderStockFreezeCoordinator.EvaluateFreeze(store, Fingerprint(), 3);
        Assert.True(leaseBlocked.StoreUnavailable); Assert.True(leaseBlocked.Decision.FreezeActive);
        Assert.Equal("special-stock-freeze-store-unavailable-conservative", leaseBlocked.Decision.Reason);
        held.Dispose();
        Assert.False(SpecialOrderStockFreezeCoordinator.EvaluateFreeze(store, Fingerprint(), 3).Decision.FreezeActive);
    }

    [Fact]
    public void Corrupt_store_is_unavailable_and_file_is_unchanged()
    {
        var store = Store();
        Directory.CreateDirectory(_directory);
        File.WriteAllText(store.FullPath, "{not-json");
        var evaluation = SpecialOrderStockFreezeCoordinator.EvaluateFreeze(store, Fingerprint(), 9);
        Assert.True(evaluation.StoreUnavailable);
        Assert.True(evaluation.Decision.FreezeActive);
        Assert.Equal(SpecialOrderStockFreezeCoordinator.CoordinatorOutcome.Unavailable,
            SpecialOrderStockFreezeCoordinator.RecordShortage(store, Fingerprint(), 101, 2));
        Assert.Equal("{not-json", File.ReadAllText(store.FullPath));
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
