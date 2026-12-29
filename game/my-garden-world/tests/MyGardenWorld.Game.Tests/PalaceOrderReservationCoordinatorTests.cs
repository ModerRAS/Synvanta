using MyGardenWorld.Game.PalaceOrders;
using MyGardenWorld.Rules.PalaceOrders;
using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Host.Tests;

public sealed class PalaceOrderReservationCoordinatorTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mgw-palace-reservation-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private PalaceOrderReservationFileStore NewStore() => new(Path.Combine(_directory, "reservation.json"), new FileSystemLedgerStorage());

    [Fact]
    public void Codec_round_trips_and_rejects_bad_shapes()
    {
        Assert.True(PalaceOrderReservationCodec.TryDeserialize(PalaceOrderReservationCodec.Serialize(null), out var none, out _));
        Assert.Null(none);
        var reservation = new PalaceInventoryReservation(9, 3, 7);
        Assert.True(PalaceOrderReservationCodec.TryDeserialize(PalaceOrderReservationCodec.Serialize(reservation), out var parsed, out _));
        Assert.Equal(reservation, parsed);
        Assert.False(PalaceOrderReservationCodec.TryDeserialize(
            @"{""version"":1,""reservation"":{""orderId"":9,""quantity"":0,""inventoryVersion"":7}}", out _, out _));
        Assert.False(PalaceOrderReservationCodec.TryDeserialize(
            @"{""version"":1,""reservation"":{""orderId"":9,""quantity"":3,""inventoryVersion"":7,""extra"":1}}", out _, out _));
        Assert.False(PalaceOrderReservationCodec.TryDeserialize(
            @"{""version"":2,""reservation"":null}", out _, out _));
    }

    [Fact]
    public void Reserve_then_evaluate_intact_only_at_same_version()
    {
        var store = NewStore();
        Assert.Equal(PalaceOrderReservationCoordinator.CoordinatorOutcome.Applied,
            PalaceOrderReservationCoordinator.Reserve(store, 9, 3, 10, 7));
        var same = PalaceOrderReservationCoordinator.Evaluate(store, 9, 3, 10, 7);
        Assert.False(same.StoreUnavailable);
        Assert.True(same.Intact);
        Assert.Equal(7L, same.AvailableForOtherUse);
        var newVersion = PalaceOrderReservationCoordinator.Evaluate(store, 9, 3, 10, 8);
        Assert.False(newVersion.Intact);
        Assert.Null(newVersion.AvailableForOtherUse);
        Assert.Equal(PalaceOrderReservationCoordinator.CoordinatorOutcome.Rejected,
            PalaceOrderReservationCoordinator.Reserve(store, 9, 3, 2, 7));
    }

    [Fact]
    public void Leased_reserve_and_evaluate_work_and_busy_lease_fails_closed()
    {
        var store = NewStore();
        Assert.Equal(PalaceOrderReservationCoordinator.CoordinatorOutcome.Applied,
            PalaceOrderReservationCoordinator.Reserve(store, 9, 3, 10, 7));
        var same = PalaceOrderReservationCoordinator.Evaluate(store, 9, 3, 10, 7);
        Assert.False(same.StoreUnavailable); Assert.True(same.Intact); Assert.Equal(7L, same.AvailableForOtherUse);
        using var held = store.TryAcquireExclusiveLease(out var holdError);
        Assert.NotNull(held); Assert.Null(holdError);
        Assert.Equal(PalaceOrderReservationCoordinator.CoordinatorOutcome.Unavailable,
            PalaceOrderReservationCoordinator.Reserve(store, 9, 3, 10, 7));
        var blocked = PalaceOrderReservationCoordinator.Evaluate(store, 9, 3, 10, 7);
        Assert.True(blocked.StoreUnavailable); Assert.False(blocked.Intact); Assert.Null(blocked.AvailableForOtherUse);
        held.Dispose();
        Assert.True(PalaceOrderReservationCoordinator.Evaluate(store, 9, 3, 10, 7).Intact);
    }

    [Fact]
    public void Corrupt_store_is_unavailable_and_file_is_unchanged()
    {
        var store = NewStore();
        Directory.CreateDirectory(_directory);
        File.WriteAllText(store.FullPath, @"{""version"":1,""reservation"":null,""junk"":1}");
        var before = File.ReadAllText(store.FullPath);
        Assert.Equal(PalaceOrderReservationCoordinator.CoordinatorOutcome.Unavailable,
            PalaceOrderReservationCoordinator.Reserve(store, 9, 3, 10, 7));
        var evaluation = PalaceOrderReservationCoordinator.Evaluate(store, 9, 3, 10, 7);
        Assert.True(evaluation.StoreUnavailable);
        Assert.False(evaluation.Intact);
        Assert.Equal(before, File.ReadAllText(store.FullPath));
    }
}