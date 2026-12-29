using MyGardenWorld.Game.PalaceOrders;
using MyGardenWorld.Rules.PalaceOrders;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class MainTaskRewardAttemptFileStoreTests
{
    private static string TempPath() => Path.Combine(Path.GetTempPath(), "mygarden-main-task-attempt-" + Guid.NewGuid().ToString("N"), "nested", "attempts.json");
    private static MainTaskRewardAttemptLedgerState Apply(MainTaskRewardAttemptLedgerState state, long task, MainTaskRewardRoundOutcome outcome) => MainTaskRewardAttemptRules.Settle(MainTaskRewardAttemptRules.MarkInFlight(MainTaskRewardAttemptRules.Reserve(state, task).State).State, outcome).State;

    [Fact]
    public void Missing_then_sorted_confirmed_rejected_pending_inflight_unknown_and_roll_roundtrip_without_side_effects()
    {
        var path = TempPath(); var dir = Path.GetDirectoryName(Path.GetDirectoryName(path))!;
        try
        {
            var store = new MainTaskRewardAttemptFileStore(path, new FileSystemLedgerStorage()); var missing = store.Read(); Assert.Equal(MainTaskAttemptLedgerFileStatus.Missing, missing.Status); Assert.Null(missing.State); Assert.Null(missing.Error); Assert.False(File.Exists(path));
            var confirmed = Apply(Apply(MainTaskRewardAttemptLedgerState.Empty, 30, MainTaskRewardRoundOutcome.Confirmed), 5, MainTaskRewardRoundOutcome.BusinessRejected); store.Write(confirmed); var reread = new MainTaskRewardAttemptFileStore(path, new FileSystemLedgerStorage()).Read(); Assert.Equal(MainTaskAttemptLedgerFileStatus.Valid, reread.Status); Assert.Null(reread.Error); Assert.Equal(confirmed, reread.State); Assert.Equal(new long[] { 5, 30 }, reread.State!.Entries.Select(x => x.TaskId));
            var pending = MainTaskRewardAttemptRules.Reserve(reread.State, 7).State!; store.Write(pending); var r2 = new MainTaskRewardAttemptFileStore(path, new FileSystemLedgerStorage()).Read().State!; Assert.Equal(pending, r2); Assert.Equal(MainTaskAttemptPhase.Pending, r2.Entries[1].Phase);
            Assert.Equal("main-task-attempt-task-already-recorded-this-round", MainTaskRewardAttemptRules.Reserve(r2, 30).Reason); var flight = MainTaskRewardAttemptRules.MarkInFlight(r2).State!; store.Write(flight); Assert.Equal(new MainTaskRewardAttemptFileStore(path, new FileSystemLedgerStorage()).Read().State, flight);
            var unknown = MainTaskRewardAttemptRules.Settle(flight, MainTaskRewardRoundOutcome.Unknown).State!; store.Write(unknown); var r3 = new MainTaskRewardAttemptFileStore(path, new FileSystemLedgerStorage()).Read().State!; Assert.Equal(unknown, r3); Assert.Equal(MainTaskAttemptPhase.Unknown, r3.Entries[1].Phase); Assert.Equal("main-task-attempt-unresolved-prevents-roll", MainTaskRewardAttemptRules.RollToNextRound(r3).Reason);
            var full = confirmed; foreach (var id in new long[] { 1, 2, 3, 4, 6, 7, 8, 9 }) full = Apply(full, id, MainTaskRewardRoundOutcome.Confirmed); store.Write(full); Assert.Equal(10, new MainTaskRewardAttemptFileStore(path, new FileSystemLedgerStorage()).Read().State!.Entries.Length); store.Write(MainTaskRewardAttemptLedgerState.Empty); Assert.Empty(new MainTaskRewardAttemptFileStore(path, new FileSystemLedgerStorage()).Read().State!.Entries); Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp")); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Invalid_write_does_not_create_or_overwrite_and_optional_lease_is_exclusive_among_cooperators()
    {
        var path = TempPath(); var dir = Path.GetDirectoryName(Path.GetDirectoryName(path))!;
        try
        {
            Assert.Throws<ArgumentException>(() => new MainTaskRewardAttemptFileStore(" \t", new FileSystemLedgerStorage())); var store = new MainTaskRewardAttemptFileStore(path, new FileSystemLedgerStorage());
            Assert.Throws<ArgumentNullException>(() => store.Write(null!)); Assert.Throws<ArgumentException>(() => store.Write(new(default(System.Collections.Immutable.ImmutableArray<MainTaskAttemptEntry>)))); Assert.Throws<ArgumentException>(() => store.Write(new([new(2, MainTaskAttemptPhase.Confirmed), new(1, MainTaskAttemptPhase.Confirmed)]))); Assert.Throws<ArgumentException>(() => store.Write(new([new(0, MainTaskAttemptPhase.Confirmed)]))); Assert.False(Directory.Exists(dir));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!); var corrupt = "{\"version\":1,\"entries\":[]} trailing"; File.WriteAllText(path, corrupt); var bad = store.Read(); Assert.Equal(MainTaskAttemptLedgerFileStatus.Invalid, bad.Status); Assert.Null(bad.State); Assert.Equal("main-task-attempt-json-invalid", bad.Error);
            Assert.Throws<ArgumentException>(() => store.Write(new([new(1, MainTaskAttemptPhase.Pending), new(2, MainTaskAttemptPhase.InFlight)]))); Assert.Equal(corrupt, File.ReadAllText(path));
            using (var held = store.TryAcquireExclusiveLease(out var error))
            {
                Assert.NotNull(held); Assert.Null(error); Assert.Null(store.TryAcquireExclusiveLease(out var busy)); Assert.Equal("main-task-attempt-file-lock-busy", busy); Assert.Null(new MainTaskRewardAttemptFileStore(path, new FileSystemLedgerStorage()).TryAcquireExclusiveLease(out var other)); Assert.Equal("main-task-attempt-file-lock-busy", other);
                var reserved = MainTaskRewardAttemptRules.Reserve(MainTaskRewardAttemptLedgerState.Empty, 1).State!; store.Write(reserved); Assert.Equal(reserved, new MainTaskRewardAttemptFileStore(path, new FileSystemLedgerStorage()).Read().State);
            }
            using (var released = new MainTaskRewardAttemptFileStore(path, new FileSystemLedgerStorage()).TryAcquireExclusiveLease(out var after)) { Assert.NotNull(released); Assert.Null(after); }
            Assert.True(PersistentLockReleasedProbe.IsReleased(path)); Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp"));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }
}
