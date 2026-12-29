using System.Collections.Immutable;
using MyGardenWorld.Game.SpecialOrders;
using MyGardenWorld.Rules.SpecialOrders;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class SpecialOrderHandinAttemptFileStoreTests
{
    private static string TempPath() => Path.Combine(Path.GetTempPath(), "mygarden-handin-attempt-" + Guid.NewGuid().ToString("N"), "nested", "attempts.json");
    private static SpecialOrderFingerprint Fp(long npc = 1) => SpecialOrderStockFreezeRules.TryCreateFingerprint(npc, 2, 3, 1000, new long[] { 10, 20 })!;
    private static SpecialOrderHandinAttemptLedger Empty => SpecialOrderHandinAttemptLedger.Empty;

    [Fact]
    public void Missing_empty_confirmed_and_pending_states_roundtrip_across_instances_without_implicit_transitions()
    {
        var path = TempPath(); var dir = Path.GetDirectoryName(Path.GetDirectoryName(path))!;
        try
        {
            var store = new SpecialOrderHandinAttemptFileStore(path, new FileSystemLedgerStorage()); var missing = store.Read();
            Assert.Equal(SpecialOrderHandinAttemptFileStatus.Missing, missing.Status); Assert.Null(missing.Ledger); Assert.Null(missing.Error); Assert.False(File.Exists(path));
            store.Write(Empty); var empty = new SpecialOrderHandinAttemptFileStore(path, new FileSystemLedgerStorage()).Read();
            Assert.Equal(SpecialOrderHandinAttemptFileStatus.Valid, empty.Status); Assert.Equal(Empty, empty.Ledger); Assert.Null(empty.Error);
            Assert.Equal("{\"version\":1,\"entries\":[]}", File.ReadAllText(path));
            var pending = SpecialOrderHandinAttemptRules.Reserve(Empty, 1, SpecialOrderKind.Satin, Fp()).State;
            store.Write(pending); var readPending = new SpecialOrderHandinAttemptFileStore(path, new FileSystemLedgerStorage()).Read();
            Assert.Equal(SpecialOrderHandinAttemptFileStatus.Valid, readPending.Status); Assert.Equal(pending, readPending.Ledger);
            Assert.Equal(SpecialOrderHandinAttemptPhase.Pending, readPending.Ledger!.Entries.Single().Phase); Assert.Empty(pending.Entries.Where(e => e.Phase == SpecialOrderHandinAttemptPhase.Confirmed));
            var inFlight = SpecialOrderHandinAttemptRules.MarkInFlight(readPending.Ledger, 1).State;
            var confirmed = SpecialOrderHandinAttemptRules.SettleInFlight(inFlight, 1, SpecialOrderHandinOutcome.Confirmed).State;
            var secondPending = SpecialOrderHandinAttemptRules.Reserve(confirmed, 4, SpecialOrderKind.Decorate, Fp(npc: 9)).State;
            store.Write(secondPending); var readBoth = new SpecialOrderHandinAttemptFileStore(path, new FileSystemLedgerStorage()).Read();
            Assert.Equal(secondPending, readBoth.Ledger); Assert.Equal(2, readBoth.Ledger!.Entries.Length);
            Assert.Equal(SpecialOrderHandinAttemptPhase.Confirmed, readBoth.Ledger.Entries[0].Phase); Assert.Equal(SpecialOrderHandinAttemptPhase.Pending, readBoth.Ledger.Entries[1].Phase);
            Assert.Equal(SpecialOrderHandinAttemptPhase.Pending, pending.Entries.Single().Phase); Assert.NotEqual(pending, readBoth.Ledger);
            Assert.Equal("special-handin-attempt-unresolved-blocks", SpecialOrderHandinAttemptRules.Reserve(readBoth.Ledger, 5, SpecialOrderKind.Satin, Fp(npc: 77)).Reason);
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp")); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Invalid_inputs_write_nothing_corrupt_files_stay_unchanged_until_explicit_valid_write_and_directories_are_not_missing()
    {
        var path = TempPath(); var dir = Path.GetDirectoryName(Path.GetDirectoryName(path))!;
        try
        {
            foreach (var blank in new string?[] { null, "", "  " }) Assert.Throws<ArgumentException>(() => new SpecialOrderHandinAttemptFileStore(blank!, new FileSystemLedgerStorage()));
            var store = new SpecialOrderHandinAttemptFileStore(path, new FileSystemLedgerStorage()); Assert.Throws<ArgumentNullException>(() => store.Write(null!));
            Assert.Throws<ArgumentException>(() => store.Write(new SpecialOrderHandinAttemptLedger(default)));
            var valid = SpecialOrderHandinAttemptRules.Reserve(Empty, 1, SpecialOrderKind.Satin, Fp()).State;
            Assert.Throws<ArgumentException>(() => store.Write(valid with { Entries = valid.Entries.Add(valid.Entries[0] with { AttemptId = 0 }) }));
            Assert.Throws<ArgumentException>(() => store.Write(valid with { Entries = valid.Entries.SetItem(0, valid.Entries[0] with { Phase = (SpecialOrderHandinAttemptPhase)99 }) }));
            Assert.False(Directory.Exists(dir));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path, "{\"version\":1,\"entries\":[null]}");
            var corrupt = store.Read(); Assert.Equal(SpecialOrderHandinAttemptFileStatus.Invalid, corrupt.Status); Assert.Null(corrupt.Ledger); Assert.Equal("special-handin-attempt-schema-invalid", corrupt.Error);
            Assert.Throws<ArgumentException>(() => store.Write(new SpecialOrderHandinAttemptLedger(default))); Assert.Equal("{\"version\":1,\"entries\":[null]}", File.ReadAllText(path));
            File.WriteAllText(path, "{not-json"); Assert.Equal("special-handin-attempt-json-invalid", new SpecialOrderHandinAttemptFileStore(path, new FileSystemLedgerStorage()).Read().Error); Assert.Equal("{not-json", File.ReadAllText(path));
            store.Write(valid); var recovered = new SpecialOrderHandinAttemptFileStore(path, new FileSystemLedgerStorage()).Read(); Assert.Equal(SpecialOrderHandinAttemptFileStatus.Valid, recovered.Status); Assert.Equal(valid, recovered.Ledger);
            var directoryTarget = Path.Combine(Path.GetDirectoryName(path)!, "directory-at-data-path"); Directory.CreateDirectory(directoryTarget); var directoryRead = new SpecialOrderHandinAttemptFileStore(directoryTarget, new FileSystemLedgerStorage()).Read();
            Assert.Equal(SpecialOrderHandinAttemptFileStatus.Invalid, directoryRead.Status); Assert.Null(directoryRead.Ledger); Assert.Equal("special-handin-attempt-file-read-failed", directoryRead.Error);
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp"));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Optional_exclusive_lease_is_nonwaiting_releasable_and_does_not_auto_lock_reads_or_writes()
    {
        var path = TempPath(); var dir = Path.GetDirectoryName(Path.GetDirectoryName(path))!;
        try
        {
            var store = new SpecialOrderHandinAttemptFileStore(path, new FileSystemLedgerStorage()); var lease = store.TryAcquireExclusiveLease(out var error);
            Assert.NotNull(lease); Assert.Null(error); Assert.True(File.Exists(path + ".lock"));
            Assert.Null(store.TryAcquireExclusiveLease(out var sameError)); Assert.Equal("special-handin-attempt-file-lock-busy", sameError);
            Assert.Null(new SpecialOrderHandinAttemptFileStore(path, new FileSystemLedgerStorage()).TryAcquireExclusiveLease(out var otherError)); Assert.Equal("special-handin-attempt-file-lock-busy", otherError);
            var one = SpecialOrderHandinAttemptRules.Reserve(Empty, 1, SpecialOrderKind.Satin, Fp()).State; store.Write(one);
            Assert.Equal(one, store.Read().Ledger); lease!.Dispose(); lease.Dispose(); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
            var next = store.TryAcquireExclusiveLease(out error); Assert.NotNull(next); Assert.Null(error); next!.Dispose(); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }
}