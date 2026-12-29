using System.Collections.Immutable;
using MyGardenWorld.Game.SpecialOrders;
using MyGardenWorld.Rules.SpecialOrders;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class SpecialOrderVideoFailureCooldownFileStoreTests
{
    private static string TempPath() => Path.Combine(Path.GetTempPath(), "mygarden-special-video-cooldown-" + Guid.NewGuid().ToString("N"), "nested", "cooldown.json");
    private static SpecialOrderVideoCooldownKey K(long share, SpecialOrderVideoCooldownScope scope, long id) => new(share, scope, id);
    private static readonly SpecialOrderVideoCooldownKey Satin = K(19, SpecialOrderVideoCooldownScope.Kind, 7);
    private static readonly SpecialOrderVideoCooldownKey Box = K(19, SpecialOrderVideoCooldownScope.Box, 101);
    private static ImmutableDictionary<SpecialOrderVideoCooldownKey, long> Empty => ImmutableDictionary<SpecialOrderVideoCooldownKey, long>.Empty;

    [Fact]
    public void Missing_empty_and_scoped_entries_roundtrip_across_instances_without_auto_purging_expired_values()
    {
        var path = TempPath(); var dir = Path.GetDirectoryName(Path.GetDirectoryName(path))!;
        try
        {
            var store = new SpecialOrderVideoFailureCooldownFileStore(path, new FileSystemLedgerStorage()); var missing = store.Read(); Assert.Equal(SpecialOrderVideoFailureCooldownFileStatus.Missing, missing.Status); Assert.Null(missing.Failures); Assert.Null(missing.Error); Assert.False(File.Exists(path));
            store.Write(Empty); var emptyRead = new SpecialOrderVideoFailureCooldownFileStore(path, new FileSystemLedgerStorage()).Read(); Assert.Equal(SpecialOrderVideoFailureCooldownFileStatus.Valid, emptyRead.Status); Assert.Empty(emptyRead.Failures!); Assert.Null(emptyRead.Error); Assert.Equal("{\"version\":1,\"entries\":[]}", File.ReadAllText(path));
            var recorded = SpecialOrderVideoFailureCooldownRules.RecordExplicitFailure(Empty, Satin, 1000).Failures!; recorded = SpecialOrderVideoFailureCooldownRules.RecordExplicitFailure(recorded, Box, 2000).Failures!; store.Write(recorded);
            var persisted = new SpecialOrderVideoFailureCooldownFileStore(path, new FileSystemLedgerStorage()).Read(); Assert.Equal(SpecialOrderVideoFailureCooldownFileStatus.Valid, persisted.Status); Assert.Equal(2, persisted.Failures!.Count); Assert.Equal(301000, persisted.Failures[Satin]); Assert.Equal(302000, persisted.Failures[Box]);
            Assert.True(SpecialOrderVideoFailureCooldownRules.Evaluate(persisted.Failures, Satin, 300999).CoolingDown); Assert.False(SpecialOrderVideoFailureCooldownRules.Evaluate(persisted.Failures, Satin, 301000).CoolingDown); Assert.True(persisted.Failures.ContainsKey(Satin));
            var cleared = SpecialOrderVideoFailureCooldownRules.ClearAfterExplicitConfirmedSuccess(persisted.Failures, Satin).Failures!; store.Write(cleared); var afterClear = new SpecialOrderVideoFailureCooldownFileStore(path, new FileSystemLedgerStorage()).Read().Failures!; Assert.False(afterClear.ContainsKey(Satin)); Assert.Equal(302000, afterClear[Box]); Assert.Equal(2, persisted.Failures.Count); store.Write(Empty); Assert.Empty(new SpecialOrderVideoFailureCooldownFileStore(path, new FileSystemLedgerStorage()).Read().Failures!);
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp")); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Invalid_serialization_inputs_write_nothing_and_corrupt_existing_files_are_never_rewritten_implicitly()
    {
        var path = TempPath(); var dir = Path.GetDirectoryName(Path.GetDirectoryName(path))!;
        try
        {
            foreach (var blank in new string?[] { null, "", "  " }) Assert.Throws<ArgumentException>(() => new SpecialOrderVideoFailureCooldownFileStore(blank!, new FileSystemLedgerStorage()));
            var store = new SpecialOrderVideoFailureCooldownFileStore(path, new FileSystemLedgerStorage()); Assert.Throws<ArgumentNullException>(() => store.Write(null!)); Assert.Throws<ArgumentException>(() => store.Write(Empty.Add(Satin, 299999))); Assert.Throws<ArgumentException>(() => store.Write(Empty.Add(K(19, SpecialOrderVideoCooldownScope.Kind, 9), 300000))); Assert.Throws<ArgumentException>(() => store.Write(Empty.Add(K(19, SpecialOrderVideoCooldownScope.Box, 0), 300000))); Assert.False(Directory.Exists(dir));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path, "{\"version\":1,\"entries\":[null]}"); var corrupt = store.Read(); Assert.Equal(SpecialOrderVideoFailureCooldownFileStatus.Invalid, corrupt.Status); Assert.Null(corrupt.Failures); Assert.Equal("special-video-cooldown-schema-invalid", corrupt.Error); Assert.Throws<ArgumentException>(() => store.Write(Empty.Add(Satin, 0))); Assert.Equal("{\"version\":1,\"entries\":[null]}", File.ReadAllText(path));
            File.WriteAllText(path, "{not-json"); Assert.Equal("special-video-cooldown-json-invalid", new SpecialOrderVideoFailureCooldownFileStore(path, new FileSystemLedgerStorage()).Read().Error); Assert.Equal("{not-json", File.ReadAllText(path));
            store.Write(Empty.Add(Satin, 300000)); var valid = new SpecialOrderVideoFailureCooldownFileStore(path, new FileSystemLedgerStorage()).Read(); Assert.Equal(SpecialOrderVideoFailureCooldownFileStatus.Valid, valid.Status); Assert.Equal(300000, valid.Failures![Satin]); Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp"));
            var directoryTarget = Path.Combine(dir, "directory-at-data-path"); Directory.CreateDirectory(directoryTarget); var directoryRead = new SpecialOrderVideoFailureCooldownFileStore(directoryTarget, new FileSystemLedgerStorage()).Read(); Assert.Equal(SpecialOrderVideoFailureCooldownFileStatus.Invalid, directoryRead.Status); Assert.Null(directoryRead.Failures); Assert.Equal("special-video-cooldown-file-read-failed", directoryRead.Error);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Optional_exclusive_cooperative_lease_is_nonwaiting_releasable_and_does_not_auto_lock_writes()
    {
        var path = TempPath(); var dir = Path.GetDirectoryName(Path.GetDirectoryName(path))!;
        try
        {
            var store = new SpecialOrderVideoFailureCooldownFileStore(path, new FileSystemLedgerStorage()); var lease = store.TryAcquireExclusiveLease(out var error); Assert.NotNull(lease); Assert.Null(error); Assert.True(File.Exists(path + ".lock"));
            Assert.Null(store.TryAcquireExclusiveLease(out var sameError)); Assert.Equal("special-video-cooldown-file-lock-busy", sameError); Assert.Null(new SpecialOrderVideoFailureCooldownFileStore(path, new FileSystemLedgerStorage()).TryAcquireExclusiveLease(out var otherError)); Assert.Equal("special-video-cooldown-file-lock-busy", otherError);
            store.Write(Empty.Add(Satin, 300000)); Assert.Equal(300000, store.Read().Failures![Satin]); lease!.Dispose(); lease.Dispose(); Assert.True(PersistentLockReleasedProbe.IsReleased(path)); var next = store.TryAcquireExclusiveLease(out error); Assert.NotNull(next); Assert.Null(error); next!.Dispose(); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }
}
