using MyGardenWorld.Game.Mail;
using MyGardenWorld.Rules.Mail;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Host.Tests;

public sealed class MailAttemptCoordinatorTests : IDisposable
{
    private const string CorruptJson = @"{""version"":1,""entries"":[{""attemptId"":1}]}";
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mgw-mail-" + Guid.NewGuid().ToString("N"));

    private MailAttemptFileStore Store() => new(Path.Combine(_directory, "attempts.json"), new FileSystemLedgerStorage());

    [Fact]
    public void Reserve_persists_before_any_dispatch_and_repeat_is_already_recorded()
    {
        var store = Store();
        Assert.Equal(MailAttemptCoordinator.CoordinatorOutcome.Reserved, MailAttemptCoordinator.Reserve(store, 1, 42, 0));
        var read = store.Read();
        Assert.Equal(MailAttemptFileStatus.Valid, read.Status);
        Assert.Equal(MailAttemptState.Attempted, MailAttemptRules.Lookup(read.Ledger, 42, 0)); // reservation blocks re-planning
        Assert.Equal(MailAttemptCoordinator.CoordinatorOutcome.AlreadyRecorded, MailAttemptCoordinator.Reserve(store, 2, 42, 0));
    }

    [Fact]
    public void Mark_attempted_transitions_reserved_entry_and_unreserved_is_not_reserved()
    {
        var store = Store();
        Assert.Equal(MailAttemptCoordinator.CoordinatorOutcome.Reserved, MailAttemptCoordinator.Reserve(store, 1, 0, 7));
        Assert.Equal(MailAttemptCoordinator.CoordinatorOutcome.Attempted, MailAttemptCoordinator.MarkAttempted(store, 1));
        Assert.Equal(MailAttemptState.Attempted, MailAttemptRules.Lookup(store.Read().Ledger, 0, 7));
        Assert.Equal(MailAttemptCoordinator.CoordinatorOutcome.NotReserved, MailAttemptCoordinator.MarkAttempted(store, 1));
        Assert.Equal(MailAttemptCoordinator.CoordinatorOutcome.Unavailable, MailAttemptCoordinator.MarkAttempted(store, 99));
    }

    [Fact]
    public void Held_lease_makes_reserve_and_mark_unavailable_without_writing()
    {
        var store = Store();
        var held = store.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        Assert.Equal(MailAttemptCoordinator.CoordinatorOutcome.Unavailable, MailAttemptCoordinator.Reserve(store, 1, 42, 0));
        Assert.Equal(MailAttemptCoordinator.CoordinatorOutcome.Unavailable, MailAttemptCoordinator.MarkAttempted(store, 1));
        Assert.False(File.Exists(store.FullPath));
        held.Dispose();
        Assert.Equal(MailAttemptCoordinator.CoordinatorOutcome.Reserved, MailAttemptCoordinator.Reserve(store, 1, 42, 0));
    }

    [Fact]
    public void Corrupt_store_is_unavailable_and_file_is_unchanged()
    {
        var store = Store();
        Directory.CreateDirectory(_directory);
        File.WriteAllText(store.FullPath, CorruptJson);
        Assert.Equal(MailAttemptFileStatus.Invalid, store.Read().Status);
        Assert.Equal(MailAttemptCoordinator.CoordinatorOutcome.Unavailable, MailAttemptCoordinator.Reserve(store, 1, 42, 0));
        Assert.Equal(CorruptJson, File.ReadAllText(store.FullPath));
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
        var store = new MailAttemptFileStore(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "attempts.json"), new FileSystemLedgerStorage());
        Assert.Equal(MailAttemptCoordinator.CoordinatorOutcome.Reserved, MailAttemptCoordinator.Reserve(store, 5, 42, 0));
        var before = File.ReadAllText(store.FullPath);
        Assert.Equal(MailAttemptCoordinator.CoordinatorOutcome.IdNotIncreasing, MailAttemptCoordinator.Reserve(store, 2, 43, 0));
        Assert.Equal(before, File.ReadAllText(store.FullPath));
        Assert.Equal(MailAttemptCoordinator.CoordinatorOutcome.Reserved, MailAttemptCoordinator.Reserve(store, 6, 43, 0));
        var read = store.Read();
        Assert.Equal(MailAttemptFileStatus.Valid, read.Status);
        Assert.Equal(new long[] { 5, 6 }, read.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

}