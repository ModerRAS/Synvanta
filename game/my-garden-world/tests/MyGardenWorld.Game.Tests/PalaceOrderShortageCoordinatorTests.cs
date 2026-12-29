using MyGardenWorld.Game.PalaceOrders;
using MyGardenWorld.Rules.PalaceOrders;
using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Host.Tests;

public sealed class PalaceOrderShortageCoordinatorTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mgw-palace-shortage-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private PalaceOrderShortageFileStore NewStore() => new(Path.Combine(_directory, "shortage.json"), new FileSystemLedgerStorage());

    [Fact]
    public void Codec_round_trips_and_rejects_bad_shapes()
    {
        Assert.True(PalaceOrderShortageCodec.TryDeserialize(PalaceOrderShortageCodec.Serialize(null), out var none, out _));
        Assert.Null(none);
        var record = new PalaceOrderShortageRecord(9, 3);
        Assert.True(PalaceOrderShortageCodec.TryDeserialize(PalaceOrderShortageCodec.Serialize(record), out var parsed, out _));
        Assert.Equal(record, parsed);
        Assert.False(PalaceOrderShortageCodec.TryDeserialize(
            @"{""version"":1,""record"":{""orderId"":0,""inventoryAtShortage"":3}}", out _, out _));
        Assert.False(PalaceOrderShortageCodec.TryDeserialize(
            @"{""version"":1,""record"":{""orderId"":9,""inventoryAtShortage"":-1}}", out _, out _));
        Assert.False(PalaceOrderShortageCodec.TryDeserialize(
            @"{""version"":2,""record"":null}", out _, out _));
        Assert.False(PalaceOrderShortageCodec.TryDeserialize(
            @"{""version"":1,""record"":null,""extra"":1}", out _, out _));
    }

    [Fact]
    public void Record_then_evaluate_reevaluates_only_on_change_or_recovery()
    {
        var store = NewStore();
        Assert.Equal(PalaceOrderShortageCoordinator.CoordinatorOutcome.Applied,
            PalaceOrderShortageCoordinator.RecordShortage(store, 9, 3));
        var same = PalaceOrderShortageCoordinator.Evaluate(store,
            new PalaceOrderRecoveryObservation(true, 9, 3, false));
        Assert.False(same.StoreUnavailable);
        Assert.False(same.Decision.MayReevaluate);
        Assert.Equal("palace-shortage-inventory-not-recovered", same.Decision.Reason);
        var recovered = PalaceOrderShortageCoordinator.Evaluate(store,
            new PalaceOrderRecoveryObservation(true, 9, 4, false));
        Assert.True(recovered.Decision.MayReevaluate);
        var changed = PalaceOrderShortageCoordinator.Evaluate(store,
            new PalaceOrderRecoveryObservation(true, 10, 3, false));
        Assert.True(changed.Decision.MayReevaluate);
        Assert.Equal(PalaceOrderShortageCoordinator.CoordinatorOutcome.Rejected,
            PalaceOrderShortageCoordinator.RecordShortage(store, 0, 3));
    }

    [Fact]
    public void Leased_record_and_evaluate_work_and_busy_lease_fails_closed()
    {
        var store = NewStore();
        Assert.Equal(PalaceOrderShortageCoordinator.CoordinatorOutcome.Applied,
            PalaceOrderShortageCoordinator.RecordShortage(store, 9, 3));
        var same = PalaceOrderShortageCoordinator.Evaluate(store, new PalaceOrderRecoveryObservation(true, 9, 3, false));
        Assert.False(same.StoreUnavailable); Assert.False(same.Decision.MayReevaluate);
        using var held = store.TryAcquireExclusiveLease(out var holdError);
        Assert.NotNull(held); Assert.Null(holdError);
        Assert.Equal(PalaceOrderShortageCoordinator.CoordinatorOutcome.Unavailable,
            PalaceOrderShortageCoordinator.RecordShortage(store, 9, 3));
        var blocked = PalaceOrderShortageCoordinator.Evaluate(store, new PalaceOrderRecoveryObservation(true, 9, 99, false));
        Assert.True(blocked.StoreUnavailable); Assert.False(blocked.Decision.MayReevaluate);
        Assert.Equal("palace-shortage-store-unavailable-conservative", blocked.Decision.Reason);
        held.Dispose();
        Assert.False(PalaceOrderShortageCoordinator.Evaluate(store, new PalaceOrderRecoveryObservation(true, 9, 3, false)).StoreUnavailable);
    }

    [Fact]
    public void Corrupt_store_is_unavailable_and_file_is_unchanged()
    {
        var store = NewStore();
        Directory.CreateDirectory(_directory);
        File.WriteAllText(store.FullPath, @"{""version"":1,""record"":null,""junk"":1}");
        var before = File.ReadAllText(store.FullPath);
        Assert.Equal(PalaceOrderShortageCoordinator.CoordinatorOutcome.Unavailable,
            PalaceOrderShortageCoordinator.RecordShortage(store, 9, 3));
        var evaluation = PalaceOrderShortageCoordinator.Evaluate(store,
            new PalaceOrderRecoveryObservation(true, 9, 99, false));
        Assert.True(evaluation.StoreUnavailable);
        Assert.False(evaluation.Decision.MayReevaluate);
        Assert.Equal(before, File.ReadAllText(store.FullPath));
    }
}