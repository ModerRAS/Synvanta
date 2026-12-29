using System.Collections.Immutable;
using MyGardenWorld.Game.Waterwheel;
using MyGardenWorld.Rules.GardenWater;
using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Host.Tests;

public sealed class WaterwheelBucketFailureStoreTests : IDisposable
{
    private static readonly TimeZoneInfo Utc = TimeZoneInfo.Utc;
    private static readonly long Noon = new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mgw-waterwheel-" + Guid.NewGuid().ToString("N"));

    private WaterwheelBucketFailureStore Store() => new(Path.Combine(_directory, "failures.json"), new FileSystemLedgerStorage());

    [Fact]
    public void Codec_round_trips_entries_and_rejects_duplicates_or_bad_shapes()
    {
        var entries = ImmutableArray.Create(
            new WaterwheelBucketFailureState("2026-12-28", 1, 1, Noon + 60_000),
            new WaterwheelBucketFailureState("2026-12-28", 2, 3, null));
        Assert.True(WaterwheelBucketFailureCodec.TryDeserialize(WaterwheelBucketFailureCodec.Serialize(entries), out var back, out _));
        Assert.True(back.SequenceEqual(entries));
        Assert.True(WaterwheelBucketFailureCodec.TryDeserialize(WaterwheelBucketFailureCodec.Serialize(ImmutableArray<WaterwheelBucketFailureState>.Empty), out var emptyBack, out _));
        Assert.Empty(emptyBack);
        Assert.False(WaterwheelBucketFailureCodec.TryDeserialize(@"{""version"":2,""entries"":[]}", out _, out _));
        Assert.False(WaterwheelBucketFailureCodec.TryDeserialize(@"{""version"":1,""entries"":[{""dayKey"":""2026-12-28"",""bucketNo"":1,""failureCount"":2,""retryAfterUnixMs"":null}]}", out _, out _));
        Assert.False(WaterwheelBucketFailureCodec.TryDeserialize(@"{""version"":1,""entries"":[{""dayKey"":""2026-12-28"",""bucketNo"":1,""failureCount"":1,""retryAfterUnixMs"":100},{""dayKey"":""2026-12-28"",""bucketNo"":1,""failureCount"":2,""retryAfterUnixMs"":200}]}", out _, out _));
    }

    [Fact]
    public void Record_failure_escalates_backoff_and_third_failure_exhausts_bucket()
    {
        var store = Store();
        Assert.Equal(WaterwheelBucketFailureCoordinator.CoordinatorOutcome.Recorded, WaterwheelBucketFailureCoordinator.RecordFailure(store, 1, Noon, Utc));
        Assert.Equal(WaterwheelBucketFailureCoordinator.PendingGate.Pending, WaterwheelBucketFailureCoordinator.CheckPending(store, 1, Noon + 30_000, Utc));
        Assert.Equal(WaterwheelBucketFailureCoordinator.PendingGate.NotPending, WaterwheelBucketFailureCoordinator.CheckPending(store, 1, Noon + 60_000, Utc));
        Assert.Equal(WaterwheelBucketFailureCoordinator.CoordinatorOutcome.Recorded, WaterwheelBucketFailureCoordinator.RecordFailure(store, 1, Noon + 60_000, Utc));
        var read = store.Read();
        Assert.Equal(WaterwheelBucketFailureFileStatus.Valid, read.Status);
        Assert.Equal(new WaterwheelBucketFailureState("2026-12-28", 1, 2, Noon + 60_000 + 120_000), Assert.Single(read.Entries));
        Assert.Equal(WaterwheelBucketFailureCoordinator.CoordinatorOutcome.Recorded, WaterwheelBucketFailureCoordinator.RecordFailure(store, 1, Noon + 180_000, Utc));
        Assert.Equal(new WaterwheelBucketFailureState("2026-12-28", 1, 3, null), Assert.Single(store.Read().Entries));
        Assert.Equal(WaterwheelBucketFailureCoordinator.PendingGate.Pending, WaterwheelBucketFailureCoordinator.CheckPending(store, 1, Noon + 28_800_000L, Utc)); // same local day: exhausted bucket stays pending
        Assert.Equal(WaterwheelBucketFailureCoordinator.CoordinatorOutcome.Unavailable, WaterwheelBucketFailureCoordinator.RecordFailure(store, 0, Noon, Utc));
    }

    [Fact]
    public void Corrupt_store_is_unavailable_and_file_is_unchanged()
    {
        var store = Store();
        Directory.CreateDirectory(_directory);
        File.WriteAllText(store.FullPath, @"{""version"":1,""entries"":[{""dayKey"":""not-a-date"",""bucketNo"":1,""failureCount"":1,""retryAfterUnixMs"":100}]}");
        Assert.Equal(WaterwheelBucketFailureFileStatus.Invalid, store.Read().Status);
        // Corrupt stored state is Unavailable, never NotPending (which would allow a receive).
        Assert.Equal(WaterwheelBucketFailureCoordinator.PendingGate.Unavailable, WaterwheelBucketFailureCoordinator.CheckPending(store, 1, Noon, Utc));
        Assert.Equal(WaterwheelBucketFailureCoordinator.CoordinatorOutcome.Unavailable, WaterwheelBucketFailureCoordinator.RecordFailure(store, 1, Noon, Utc));
        Assert.Equal(@"{""version"":1,""entries"":[{""dayKey"":""not-a-date"",""bucketNo"":1,""failureCount"":1,""retryAfterUnixMs"":100}]}", File.ReadAllText(store.FullPath));
    }

    [Fact]
    public void Check_pending_with_null_store_is_unavailable_never_not_pending()
    {
        Assert.Equal(WaterwheelBucketFailureCoordinator.PendingGate.Unavailable,
            WaterwheelBucketFailureCoordinator.CheckPending(null!, 1, Noon, Utc));
    }

    [Fact]
    public void Record_failure_and_is_pending_under_held_lease_fail_closed_then_apply_after_release()
    {
        var store = Store();
        using var lease = store.TryAcquireExclusiveLease(out var leaseError);
        Assert.NotNull(lease);
        Assert.Null(leaseError);
        Assert.Equal(WaterwheelBucketFailureCoordinator.CoordinatorOutcome.Unavailable, WaterwheelBucketFailureCoordinator.RecordFailure(store, 1, Noon, Utc));
        Assert.Equal(WaterwheelBucketFailureCoordinator.PendingGate.Unavailable, WaterwheelBucketFailureCoordinator.CheckPending(store, 1, Noon, Utc));
        Assert.False(File.Exists(store.FullPath));
        lease.Dispose();
        Assert.Equal(WaterwheelBucketFailureCoordinator.CoordinatorOutcome.Recorded, WaterwheelBucketFailureCoordinator.RecordFailure(store, 1, Noon, Utc));
        Assert.Equal(WaterwheelBucketFailureCoordinator.PendingGate.Pending, WaterwheelBucketFailureCoordinator.CheckPending(store, 1, Noon + 30_000, Utc));
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}