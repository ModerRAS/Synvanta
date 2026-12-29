using MyGardenWorld.Game.FlowerUpgrade;
using MyGardenWorld.Rules.FlowerUpgrade;
using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Host.Tests;

public sealed class FlowerUpgradeAttemptCoordinatorTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mgw-flower-attempt-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private FlowerUpgradeAttemptFileStore NewStore() => new(Path.Combine(_directory, "attempt.json"), new FileSystemLedgerStorage());

    private static FlowerUpgradeCostRow Cost() => new(42, 3, 100, 7, 2);

    [Fact]
    public void Codec_round_trips_and_rejects_bad_shapes()
    {
        Assert.True(FlowerUpgradeAttemptCodec.TryDeserialize(FlowerUpgradeAttemptCodec.Serialize(null), out var none, out _));
        Assert.Null(none);
        var pending = new FlowerUpgradeAttempt(1, 42, 3, Cost(), FlowerUpgradeAttemptPhase.Pending, null);
        Assert.True(FlowerUpgradeAttemptCodec.TryDeserialize(FlowerUpgradeAttemptCodec.Serialize(pending), out var parsed, out _));
        Assert.Equal(pending, parsed);
        var dispatched = pending with { Phase = FlowerUpgradeAttemptPhase.Dispatched, DispatchedAtUnixMs = 1000 };
        Assert.True(FlowerUpgradeAttemptCodec.TryDeserialize(FlowerUpgradeAttemptCodec.Serialize(dispatched), out var parsedDispatched, out _));
        Assert.Equal(dispatched, parsedDispatched);
        Assert.False(FlowerUpgradeAttemptCodec.TryDeserialize(
            @"{""version"":1,""attempt"":{""attemptId"":1,""flowerId"":42,""fromLevel"":3,""cost"":{""flowerId"":42,""currentLevel"":3,""goldCost"":100,""eliteItemId"":7,""eliteCost"":2},""phase"":0,""dispatchedAtUnixMs"":1000}}", out _, out _));
        Assert.False(FlowerUpgradeAttemptCodec.TryDeserialize(
            @"{""version"":1,""attempt"":{""attemptId"":1,""flowerId"":42,""fromLevel"":3,""cost"":{""flowerId"":42,""currentLevel"":3,""goldCost"":100,""eliteItemId"":7,""eliteCost"":2},""phase"":9,""dispatchedAtUnixMs"":null}}", out _, out _));
        Assert.False(FlowerUpgradeAttemptCodec.TryDeserialize(
            @"{""version"":2,""attempt"":null}", out _, out _));
    }

    [Fact]
    public void Create_dispatch_observe_confirms_only_by_level_increase()
    {
        var store = NewStore();
        Assert.Equal(FlowerUpgradeAttemptCoordinator.CoordinatorOutcome.Applied,
            FlowerUpgradeAttemptCoordinator.Create(store, 1, 42, 3, Cost()));
        Assert.Equal(FlowerUpgradeAttemptCoordinator.CoordinatorOutcome.Rejected,
            FlowerUpgradeAttemptCoordinator.Create(store, 1, 42, 3, Cost()));
        Assert.Equal(FlowerUpgradeAttemptCoordinator.CoordinatorOutcome.Applied,
            FlowerUpgradeAttemptCoordinator.MarkDispatched(store, 1000));
        Assert.Equal(FlowerUpgradeAttemptCoordinator.CoordinatorOutcome.Rejected,
            FlowerUpgradeAttemptCoordinator.MarkDispatched(store, 2000));
        var evidence = FlowerUpgradeEvidenceEvaluator.Evaluate(3, 4, 1000, 900, null, null, Cost());
        Assert.True(evidence.Confirmed);
        Assert.Equal(FlowerUpgradeAttemptCoordinator.CoordinatorOutcome.Applied,
            FlowerUpgradeAttemptCoordinator.Observe(store, evidence));
        var read = store.Read();
        Assert.Equal(FlowerUpgradeAttemptPhase.Confirmed, read.Attempt!.Phase);
        Assert.Equal(1000L, read.Attempt.DispatchedAtUnixMs);
    }

    [Fact]
    public void Leased_create_and_dispatch_work_and_busy_lease_fails_closed()
    {
        var store = NewStore();
        Assert.Equal(FlowerUpgradeAttemptCoordinator.CoordinatorOutcome.Applied,
            FlowerUpgradeAttemptCoordinator.Create(store, 1, 42, 3, Cost()));
        using var held = store.TryAcquireExclusiveLease(out var holdError);
        Assert.NotNull(held); Assert.Null(holdError);
        Assert.Equal(FlowerUpgradeAttemptCoordinator.CoordinatorOutcome.Unavailable,
            FlowerUpgradeAttemptCoordinator.MarkDispatched(store, 1000));
        Assert.Equal(FlowerUpgradeAttemptCoordinator.CoordinatorOutcome.Unavailable,
            FlowerUpgradeAttemptCoordinator.Observe(store, null));
        held.Dispose();
        Assert.Equal(FlowerUpgradeAttemptCoordinator.CoordinatorOutcome.Applied,
            FlowerUpgradeAttemptCoordinator.MarkDispatched(store, 1000));
    }

    [Fact]
    public void Corrupt_store_is_unavailable_and_file_is_unchanged()
    {
        var store = NewStore();
        Directory.CreateDirectory(_directory);
        File.WriteAllText(store.FullPath, @"{""version"":1,""attempt"":null,""junk"":1}");
        var before = File.ReadAllText(store.FullPath);
        Assert.Equal(FlowerUpgradeAttemptCoordinator.CoordinatorOutcome.Unavailable,
            FlowerUpgradeAttemptCoordinator.Create(store, 1, 42, 3, Cost()));
        Assert.Equal(FlowerUpgradeAttemptCoordinator.CoordinatorOutcome.Unavailable,
            FlowerUpgradeAttemptCoordinator.MarkDispatched(store, 1000));
        Assert.Equal(before, File.ReadAllText(store.FullPath));
    }

    [Fact]
    public void in_memory_substitute_runs_create_dispatch_observe_lock_busy_and_write_failure_mapping()
    {
        var store = new InMemoryAttemptStore();
        Assert.Equal(FlowerUpgradeAttemptCoordinator.CoordinatorOutcome.Applied, FlowerUpgradeAttemptCoordinator.Create(store, 1, 42, 3, Cost()));
        Assert.Equal(FlowerUpgradeAttemptCoordinator.CoordinatorOutcome.Applied, FlowerUpgradeAttemptCoordinator.MarkDispatched(store, 1000));
        var evidence = FlowerUpgradeEvidenceEvaluator.Evaluate(3, 4, 1000, 900, null, null, Cost());
        Assert.Equal(FlowerUpgradeAttemptCoordinator.CoordinatorOutcome.Applied, FlowerUpgradeAttemptCoordinator.Observe(store, evidence));
        Assert.Equal(FlowerUpgradeAttemptPhase.Confirmed, store.Read().Attempt!.Phase);

        using var held = store.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        Assert.Equal(FlowerUpgradeAttemptCoordinator.CoordinatorOutcome.Unavailable, FlowerUpgradeAttemptCoordinator.Create(store, 2, 42, 3, Cost()));

        var failing = new InMemoryAttemptStore { ThrowOnWrite = true };
        Assert.Equal(FlowerUpgradeAttemptCoordinator.CoordinatorOutcome.Unavailable, FlowerUpgradeAttemptCoordinator.Create(failing, 1, 42, 3, Cost()));
        Assert.Null(failing.Read().Attempt);
    }

    private sealed class InMemoryAttemptStore : IFlowerUpgradeAttemptStore
    {
        private FlowerUpgradeAttempt? _attempt;
        private bool _held;
        public bool ThrowOnWrite { get; set; }
        public FlowerUpgradeAttemptFileRead Read() => _attempt is null
            ? new(FlowerUpgradeAttemptFileStatus.Missing, null, null)
            : new(FlowerUpgradeAttemptFileStatus.Valid, _attempt, null);
        public void Write(FlowerUpgradeAttempt? attempt)
        {
            if (ThrowOnWrite) throw new IOException("in-memory write failed.");
            _attempt = attempt;
        }
        public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage)
        {
            if (_held) { errorMessage = "in-memory-lock-busy"; return null; }
            _held = true; errorMessage = null;
            return new InMemoryLease(() => _held = false);
        }
        private sealed class InMemoryLease : ILedgerLease
        {
            private Action? _release;
            public InMemoryLease(Action release) => _release = release;
            public void Dispose() => Interlocked.Exchange(ref _release, null)?.Invoke();
        }
    }
}