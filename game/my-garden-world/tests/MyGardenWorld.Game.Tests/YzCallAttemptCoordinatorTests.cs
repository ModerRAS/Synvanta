using MyGardenWorld.Game.ActivityRewards;
using MyGardenWorld.Rules.ActivityRewards;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Host.Tests;

public sealed class YzCallAttemptCoordinatorTests : IDisposable
{
    private static readonly DateOnly Period = new(2026, 12, 28);
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mgw-yzcall-" + Guid.NewGuid().ToString("N"));

    private YzCallAttemptFileStore Store() => new(Path.Combine(_directory, "attempts.json"), new FileSystemLedgerStorage());

    [Fact]
    public void Reserve_persists_before_any_dispatch_and_repeat_is_already_recorded()
    {
        var store = Store();
        Assert.Equal(YzCallAttemptCoordinator.CoordinatorOutcome.Reserved, YzCallAttemptCoordinator.Reserve(store, 1, 5801, Period));
        var read = store.Read();
        Assert.Equal(YzCallAttemptFileStatus.Valid, read.Status);
        Assert.Equal(YzCallAttemptState.Attempted, YzCallAttemptRules.Lookup(read.Ledger, 5801, Period)); // reservation blocks re-planning
        Assert.Equal(YzCallAttemptCoordinator.CoordinatorOutcome.AlreadyRecorded, YzCallAttemptCoordinator.Reserve(store, 2, 5801, Period));
    }

    [Fact]
    public void Mark_attempted_transitions_reserved_entry_and_lookup_becomes_attempted()
    {
        var store = Store();
        Assert.Equal(YzCallAttemptCoordinator.CoordinatorOutcome.Reserved, YzCallAttemptCoordinator.Reserve(store, 1, 5801, Period));
        Assert.Equal(YzCallAttemptCoordinator.CoordinatorOutcome.Attempted, YzCallAttemptCoordinator.MarkAttempted(store, 1));
        Assert.Equal(YzCallAttemptState.Attempted, YzCallAttemptRules.Lookup(store.Read().Ledger, 5801, Period));
        Assert.Equal(YzCallAttemptCoordinator.CoordinatorOutcome.NotReserved, YzCallAttemptCoordinator.MarkAttempted(store, 1));
    }

    [Fact]
    public void Held_lease_makes_reserve_and_mark_unavailable_without_writing()
    {
        var store = Store();
        var held = store.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        Assert.Equal(YzCallAttemptCoordinator.CoordinatorOutcome.Unavailable, YzCallAttemptCoordinator.Reserve(store, 1, 5801, Period));
        Assert.Equal(YzCallAttemptCoordinator.CoordinatorOutcome.Unavailable, YzCallAttemptCoordinator.MarkAttempted(store, 1));
        Assert.False(File.Exists(store.FullPath));
        held.Dispose();
        Assert.Equal(YzCallAttemptCoordinator.CoordinatorOutcome.Reserved, YzCallAttemptCoordinator.Reserve(store, 1, 5801, Period));
    }

    [Fact]
    public void Invalid_stored_state_is_unavailable_and_untouched()
    {
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, "attempts.json");
        File.WriteAllText(path, "{not-json");
        var store = Store();
        Assert.Equal(YzCallAttemptCoordinator.CoordinatorOutcome.Unavailable, YzCallAttemptCoordinator.Reserve(store, 1, 5801, Period));
        Assert.Equal(YzCallAttemptCoordinator.CoordinatorOutcome.Unavailable, YzCallAttemptCoordinator.MarkAttempted(store, 1));
        Assert.Equal("{not-json", File.ReadAllText(path));
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
    [Fact]
    public void non_increasing_reserve_rejected_without_writing_bad_file()
    {
        var store = new YzCallAttemptFileStore(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "attempts.json"), new FileSystemLedgerStorage());
        Assert.Equal(YzCallAttemptCoordinator.CoordinatorOutcome.Reserved, YzCallAttemptCoordinator.Reserve(store, 5, 5801, Period));
        var before = File.ReadAllText(store.FullPath);
        Assert.Equal(YzCallAttemptCoordinator.CoordinatorOutcome.IdNotIncreasing, YzCallAttemptCoordinator.Reserve(store, 2, 5802, Period));
        Assert.Equal(before, File.ReadAllText(store.FullPath));
        Assert.Equal(YzCallAttemptCoordinator.CoordinatorOutcome.Reserved, YzCallAttemptCoordinator.Reserve(store, 6, 5802, Period));
        var read = store.Read();
        Assert.Equal(YzCallAttemptFileStatus.Valid, read.Status);
        Assert.Equal(new long[] { 5, 6 }, read.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

}
