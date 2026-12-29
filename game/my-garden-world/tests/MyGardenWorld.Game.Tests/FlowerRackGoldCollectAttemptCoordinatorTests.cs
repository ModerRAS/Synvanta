using MyGardenWorld.Game.FlowerRack;
using MyGardenWorld.Rules.FlowerRack;
using Xunit;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class FlowerRackGoldCollectAttemptCoordinatorTests
{
    private static FlowerRackGoldCollectAttemptFileStore NewStore() => new(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "flower-rack-gold-collect-attempts.json"), new FileSystemLedgerStorage());

    [Fact]
    public void reserve_pending_confirm_persists_across_instances()
    {
        var store = NewStore();
        Assert.Equal(FlowerRackGoldCollectAttemptCoordinator.CoordinatorOutcome.Reserved, FlowerRackGoldCollectAttemptCoordinator.Reserve(store, 1, "2026-12-28", "rack-batch-1", 3, 1000));
        Assert.Equal(FlowerRackGoldCollectAttemptCoordinator.CoordinatorOutcome.Pending, FlowerRackGoldCollectAttemptCoordinator.MarkPending(store, 1));
        Assert.Equal(FlowerRackGoldCollectAttemptCoordinator.CoordinatorOutcome.Confirmed, FlowerRackGoldCollectAttemptCoordinator.MarkConfirmed(store, 1));
        var reopened = new FlowerRackGoldCollectAttemptFileStore(store.FullPath, new FileSystemLedgerStorage());
        var read = reopened.Read();
        Assert.Equal(FlowerRackGoldCollectAttemptFileStatus.Valid, read.Status);
        Assert.Equal(FlowerRackGoldCollectAttemptPhase.Confirmed, read.Ledger!.Entries[0].Phase);
    }

    [Fact]
    public void duplicate_collect_day_is_already_attempted()
    {
        var store = NewStore();
        Assert.Equal(FlowerRackGoldCollectAttemptCoordinator.CoordinatorOutcome.Reserved, FlowerRackGoldCollectAttemptCoordinator.Reserve(store, 1, "2026-12-28", "rack-batch-1", 3, 1000));
        Assert.Equal(FlowerRackGoldCollectAttemptCoordinator.CoordinatorOutcome.CollectDayAlreadyAttempted, FlowerRackGoldCollectAttemptCoordinator.Reserve(store, 2, "2026-12-28", "rack-batch-1", 3, 1001));
    }

    [Fact]
    public void held_lease_makes_reserve_unavailable()
    {
        var store = NewStore();
        using var held = store.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        Assert.Equal(FlowerRackGoldCollectAttemptCoordinator.CoordinatorOutcome.Unavailable, FlowerRackGoldCollectAttemptCoordinator.Reserve(store, 1, "2026-12-28", "rack-batch-1", 3, 1000));
    }

    [Fact]
    public void rejected_and_locked_unknown_terminal_states()
    {
        var store = NewStore();
        FlowerRackGoldCollectAttemptCoordinator.Reserve(store, 1, "2026-12-28", "rack-batch-1", 3, 1000);
        FlowerRackGoldCollectAttemptCoordinator.Reserve(store, 2, "2026-12-28", "rack-batch-2", 1, 1000);
        FlowerRackGoldCollectAttemptCoordinator.MarkPending(store, 1);
        FlowerRackGoldCollectAttemptCoordinator.MarkPending(store, 2);
        Assert.Equal(FlowerRackGoldCollectAttemptCoordinator.CoordinatorOutcome.Rejected, FlowerRackGoldCollectAttemptCoordinator.MarkRejected(store, 1, FlowerRackGoldCollectRejectionCategory.NoMatureGold));
        Assert.Equal(FlowerRackGoldCollectAttemptCoordinator.CoordinatorOutcome.LockedUnknown, FlowerRackGoldCollectAttemptCoordinator.MarkLockedUnknown(store, 2));
        Assert.Equal(FlowerRackGoldCollectAttemptCoordinator.CoordinatorOutcome.NotPending, FlowerRackGoldCollectAttemptCoordinator.MarkConfirmed(store, 1));
    }
    [Fact]
    public void non_increasing_reserve_rejected_without_writing_bad_file()
    {
        var store = new FlowerRackGoldCollectAttemptFileStore(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "attempts.json"), new FileSystemLedgerStorage());
        Assert.Equal(FlowerRackGoldCollectAttemptCoordinator.CoordinatorOutcome.Reserved, FlowerRackGoldCollectAttemptCoordinator.Reserve(store, 5, "2026-12-28", "rack-batch-1", 3, 1000));
        var before = File.ReadAllText(store.FullPath);
        Assert.Equal(FlowerRackGoldCollectAttemptCoordinator.CoordinatorOutcome.IdNotIncreasing, FlowerRackGoldCollectAttemptCoordinator.Reserve(store, 2, "2026-12-28", "rack-batch-2", 3, 1001));
        Assert.Equal(before, File.ReadAllText(store.FullPath));
        Assert.Equal(FlowerRackGoldCollectAttemptCoordinator.CoordinatorOutcome.Reserved, FlowerRackGoldCollectAttemptCoordinator.Reserve(store, 6, "2026-12-28", "rack-batch-2", 3, 1001));
        var read = store.Read();
        Assert.Equal(FlowerRackGoldCollectAttemptFileStatus.Valid, read.Status);
        Assert.Equal(new long[] { 5, 6 }, read.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void in_memory_substitute_runs_main_flow_lock_busy_and_write_failure_mapping()
    {
        var store = new InMemoryGoldCollectStore();
        Assert.Equal(FlowerRackGoldCollectAttemptCoordinator.CoordinatorOutcome.Reserved, FlowerRackGoldCollectAttemptCoordinator.Reserve(store, 1, "2026-12-28", "rack-batch-1", 3, 1000));
        Assert.Equal(FlowerRackGoldCollectAttemptCoordinator.CoordinatorOutcome.Pending, FlowerRackGoldCollectAttemptCoordinator.MarkPending(store, 1));
        Assert.Equal(FlowerRackGoldCollectAttemptCoordinator.CoordinatorOutcome.Confirmed, FlowerRackGoldCollectAttemptCoordinator.MarkConfirmed(store, 1));
        Assert.Equal(FlowerRackGoldCollectAttemptPhase.Confirmed, store.Read().Ledger!.Entries[0].Phase);

        using var held = store.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        Assert.Equal(FlowerRackGoldCollectAttemptCoordinator.CoordinatorOutcome.Unavailable, FlowerRackGoldCollectAttemptCoordinator.Reserve(store, 2, "2026-12-28", "rack-batch-2", 1, 1001));

        store.ThrowOnWrite = true;
        Assert.Equal(FlowerRackGoldCollectAttemptCoordinator.CoordinatorOutcome.Unavailable, FlowerRackGoldCollectAttemptCoordinator.Reserve(store, 2, "2026-12-28", "rack-batch-2", 1, 1001));
        Assert.Single(store.Read().Ledger!.Entries);
    }

    private sealed class InMemoryGoldCollectStore : IFlowerRackGoldCollectAttemptStore
    {
        private FlowerRackGoldCollectAttemptLedger? _ledger;
        private bool _held;
        public bool ThrowOnWrite { get; set; }
        public FlowerRackGoldCollectAttemptFileRead Read() => _ledger is null
            ? new(FlowerRackGoldCollectAttemptFileStatus.Missing, null, null)
            : new(FlowerRackGoldCollectAttemptFileStatus.Valid, _ledger, null);
        public void Write(FlowerRackGoldCollectAttemptLedger ledger)
        {
            if (ThrowOnWrite) throw new IOException("in-memory write failed.");
            _ledger = ledger;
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
