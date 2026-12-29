using MyGardenWorld.Game.Pearl;
using MyGardenWorld.Rules.Pearl;
using Xunit;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class PearlHireAttemptCoordinatorTests
{
    private static string TempPath() => Path.Combine(Path.GetTempPath(), "pearl-hire-" + Guid.NewGuid().ToString("N") + ".json");

    [Fact]
    public void Reserve_records_once_per_cycle_and_advances_phases()
    {
        var store = new PearlHireAttemptFileStore(TempPath(), new FileSystemLedgerStorage());
        Assert.Equal(PearlHireAttemptCoordinator.CoordinatorOutcome.Reserved,
            PearlHireAttemptCoordinator.Reserve(store, 1, 10, 77));
        Assert.Equal(PearlHireAttemptCoordinator.CoordinatorOutcome.AlreadyRecorded,
            PearlHireAttemptCoordinator.Reserve(store, 2, 10, 88));
        Assert.Equal(PearlHireAttemptCoordinator.CoordinatorOutcome.Attempted,
            PearlHireAttemptCoordinator.MarkAttempted(store, 1));
        Assert.Equal(PearlHireAttemptCoordinator.CoordinatorOutcome.Confirmed,
            PearlHireAttemptCoordinator.MarkConfirmed(store, 1));
        var read = store.Read();
        Assert.Equal(PearlHireAttemptFileStatus.Valid, read.Status);
        Assert.Equal(PearlHireAttemptPhase.Confirmed, read.Ledger!.Entries[0].Phase);
        Assert.Equal(PearlHireCycleAttemptState.Confirmed, PearlHireAttemptRules.Lookup(read.Ledger, 10));
    }

    [Fact]
    public void MarkConfirmed_before_attempted_is_not_attempted()
    {
        var store = new PearlHireAttemptFileStore(TempPath(), new FileSystemLedgerStorage());
        PearlHireAttemptCoordinator.Reserve(store, 1, 10, 77);
        Assert.Equal(PearlHireAttemptCoordinator.CoordinatorOutcome.NotAttempted,
            PearlHireAttemptCoordinator.MarkConfirmed(store, 1));
        Assert.Equal(PearlHireAttemptCoordinator.CoordinatorOutcome.Unavailable,
            PearlHireAttemptCoordinator.MarkAttempted(store, 99));
    }

    [Fact]
    public void Reserve_is_unavailable_while_another_lease_is_held()
    {
        var store = new PearlHireAttemptFileStore(TempPath(), new FileSystemLedgerStorage());
        using var held = store.TryAcquireExclusiveLease(out var holdError);
        Assert.NotNull(held);
        Assert.Null(holdError);
        Assert.Equal(PearlHireAttemptCoordinator.CoordinatorOutcome.Unavailable,
            PearlHireAttemptCoordinator.Reserve(store, 1, 10, 77));
        Assert.Equal(PearlHireAttemptFileStatus.Missing, store.Read().Status);
    }
    [Fact]
    public void non_increasing_reserve_rejected_without_writing_bad_file()
    {
        var store = new PearlHireAttemptFileStore(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "attempts.json"), new FileSystemLedgerStorage());
        Assert.Equal(PearlHireAttemptCoordinator.CoordinatorOutcome.Reserved, PearlHireAttemptCoordinator.Reserve(store, 5, 10, 77));
        var before = File.ReadAllText(store.FullPath);
        Assert.Equal(PearlHireAttemptCoordinator.CoordinatorOutcome.IdNotIncreasing, PearlHireAttemptCoordinator.Reserve(store, 2, 10, 78));
        Assert.Equal(before, File.ReadAllText(store.FullPath));
        Assert.Equal(PearlHireAttemptCoordinator.CoordinatorOutcome.Reserved, PearlHireAttemptCoordinator.Reserve(store, 6, 11, 78));
        var read = store.Read();
        Assert.Equal(PearlHireAttemptFileStatus.Valid, read.Status);
        Assert.Equal(new long[] { 5, 6 }, read.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

}