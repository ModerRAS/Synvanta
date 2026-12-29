using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Rules.CyclicStory;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class CyclicStoryAttemptFileStoreTests
{
    private static string TempPath() => Path.Combine(Path.GetTempPath(), "mygarden-cyclic-story-attempt-" + Guid.NewGuid().ToString("N"), "nested", "attempts.json");
    private static CyclicStoryAttemptLedger Empty => CyclicStoryAttemptLedger.Empty;
    private static CyclicStoryAttemptKey K(long order = 0, string period = "day-1", long batch = 99) => new(batch, period, order);

    [Fact]
    public void Missing_empty_pending_confirmed_and_multi_attempt_states_roundtrip_across_instances_without_state_advance()
    {
        var path = TempPath(); var dir = Path.GetDirectoryName(Path.GetDirectoryName(path))!;
        try
        {
            var store = new CyclicStoryAttemptFileStore(path, new FileSystemLedgerStorage()); var missing = store.Read();
            Assert.Equal(CyclicStoryAttemptFileStatus.Missing, missing.Status); Assert.Null(missing.Ledger); Assert.Null(missing.Error); Assert.False(File.Exists(path));
            store.Write(Empty); var empty = new CyclicStoryAttemptFileStore(path, new FileSystemLedgerStorage()).Read(); Assert.Equal(CyclicStoryAttemptFileStatus.Valid, empty.Status); Assert.Equal(Empty, empty.Ledger); Assert.Null(empty.Error); Assert.Equal("{\"version\":1,\"entries\":[]}", File.ReadAllText(path));
            var pending = CyclicStoryAttemptRules.Reserve(Empty, 1, K()).State; store.Write(pending);
            var readPending = new CyclicStoryAttemptFileStore(path, new FileSystemLedgerStorage()).Read(); Assert.Equal(CyclicStoryAttemptFileStatus.Valid, readPending.Status); Assert.Equal(pending, readPending.Ledger);
            var only = Assert.Single(readPending.Ledger!.Entries); Assert.Equal(CyclicStoryAttemptPhase.Pending, only.Phase); Assert.Equal(K(), only.Key); Assert.Equal(1, only.AttemptId);
            Assert.Equal("cyclic-story-attempt-target-already-recorded", CyclicStoryAttemptRules.Reserve(readPending.Ledger, 2, K()).Reason); Assert.Equal(only, pending.Entries.Single());
            var inFlight = CyclicStoryAttemptRules.MarkInFlight(readPending.Ledger, 1).State; var confirmed = CyclicStoryAttemptRules.SettleInFlight(inFlight, 1, CyclicStoryAttemptOutcome.Confirmed).State;
            var next = CyclicStoryAttemptRules.Reserve(confirmed, 4, K(order: 2, period: "day-2", batch: 100)).State; store.Write(next);
            var both = new CyclicStoryAttemptFileStore(path, new FileSystemLedgerStorage()).Read(); Assert.Equal(CyclicStoryAttemptFileStatus.Valid, both.Status); Assert.Equal(next, both.Ledger); Assert.Equal(new long[] { 1, 4 }, both.Ledger!.Entries.Select(e => e.AttemptId));
            Assert.Equal(CyclicStoryAttemptPhase.Confirmed, both.Ledger.Entries[0].Phase); Assert.Equal(CyclicStoryAttemptPhase.Pending, both.Ledger.Entries[1].Phase); Assert.Equal(CyclicStoryAttemptPhase.Pending, pending.Entries.Single().Phase);
            Assert.Equal("cyclic-story-attempt-unresolved-blocks", CyclicStoryAttemptRules.Reserve(next, 5, K(order: 9)).Reason);
            Assert.Equal(next, new CyclicStoryAttemptFileStore(path, new FileSystemLedgerStorage()).Read().Ledger); Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp")); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Invalid_inputs_write_nothing_and_corrupt_files_stay_byte_for_byte_unchanged_until_explicit_valid_write()
    {
        var path = TempPath(); var dir = Path.GetDirectoryName(Path.GetDirectoryName(path))!;
        try
        {
            foreach (var blank in new string?[] { null, "", "  " }) Assert.Throws<ArgumentException>(() => new CyclicStoryAttemptFileStore(blank!, new FileSystemLedgerStorage()));
            var store = new CyclicStoryAttemptFileStore(path, new FileSystemLedgerStorage()); Assert.Throws<ArgumentNullException>(() => store.Write(null!));
            Assert.Throws<ArgumentException>(() => store.Write(new CyclicStoryAttemptLedger(default)));
            var pending = CyclicStoryAttemptRules.Reserve(Empty, 1, K()).State;
            Assert.Throws<ArgumentException>(() => store.Write(pending with { Entries = pending.Entries.Add(pending.Entries[0] with { AttemptId = 0 }) }));
            Assert.Throws<ArgumentException>(() => store.Write(pending with { Entries = pending.Entries.SetItem(0, pending.Entries[0] with { Key = K(period: "  ") }) }));
            Assert.Throws<ArgumentException>(() => store.Write(pending with { Entries = pending.Entries.Add(pending.Entries[0] with { AttemptId = 2, Phase = CyclicStoryAttemptPhase.Confirmed }) }));
            Assert.False(Directory.Exists(dir));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!); const string corrupt = "{\"version\":1,\"entries\":[null]}"; File.WriteAllText(path, corrupt);
            var bad = store.Read(); Assert.Equal(CyclicStoryAttemptFileStatus.Invalid, bad.Status); Assert.Null(bad.Ledger); Assert.Equal("cyclic-story-attempt-schema-invalid", bad.Error);
            Assert.Throws<ArgumentException>(() => store.Write(new CyclicStoryAttemptLedger(default))); Assert.Equal(corrupt, File.ReadAllText(path));
            File.WriteAllText(path, "{not-json"); Assert.Equal("cyclic-story-attempt-json-invalid", new CyclicStoryAttemptFileStore(path, new FileSystemLedgerStorage()).Read().Error); Assert.Equal("{not-json", File.ReadAllText(path));
            store.Write(pending); var recovered = new CyclicStoryAttemptFileStore(path, new FileSystemLedgerStorage()).Read(); Assert.Equal(CyclicStoryAttemptFileStatus.Valid, recovered.Status); Assert.Equal(pending, recovered.Ledger);
            var directoryTarget = Path.Combine(Path.GetDirectoryName(path)!, "directory-at-data-path"); Directory.CreateDirectory(directoryTarget); var directoryRead = new CyclicStoryAttemptFileStore(directoryTarget, new FileSystemLedgerStorage()).Read();
            Assert.Equal(CyclicStoryAttemptFileStatus.Invalid, directoryRead.Status); Assert.Null(directoryRead.Ledger); Assert.Equal("cyclic-story-attempt-file-read-failed", directoryRead.Error);
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp"));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Optional_exclusive_lease_is_nonwaiting_releasable_and_never_auto_locks_writes_or_reads()
    {
        var path = TempPath(); var dir = Path.GetDirectoryName(Path.GetDirectoryName(path))!;
        try
        {
            var store = new CyclicStoryAttemptFileStore(path, new FileSystemLedgerStorage()); var lease = store.TryAcquireExclusiveLease(out var error);
            Assert.NotNull(lease); Assert.Null(error); Assert.True(File.Exists(path + ".lock"));
            Assert.Null(store.TryAcquireExclusiveLease(out var sameError)); Assert.Equal("cyclic-story-attempt-file-lock-busy", sameError);
            Assert.Null(new CyclicStoryAttemptFileStore(path, new FileSystemLedgerStorage()).TryAcquireExclusiveLease(out var otherError)); Assert.Equal("cyclic-story-attempt-file-lock-busy", otherError);
            var one = CyclicStoryAttemptRules.Reserve(Empty, 1, K()).State; store.Write(one); Assert.Equal(one, store.Read().Ledger);
            lease!.Dispose(); lease.Dispose(); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
            var next = store.TryAcquireExclusiveLease(out error); Assert.NotNull(next); Assert.Null(error); next!.Dispose(); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

}