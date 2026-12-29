using System.Collections.Immutable;
using MyGardenWorld.Game.SpecialOrders;
using MyGardenWorld.Rules.SpecialOrders;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class SpecialOrderVideoFailureCooldownCoordinatorTests
{
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "mygarden-special-cooldown-coordinator-" + Guid.NewGuid().ToString("N"));
    private static SpecialOrderVideoCooldownKey Satin => new(19, SpecialOrderVideoCooldownScope.Kind, 7);
    private static SpecialOrderVideoCooldownKey Decorate => new(19, SpecialOrderVideoCooldownScope.Kind, 8);

    [Fact]
    public void Explicit_failure_persists_five_minute_block_for_bound_key_only_and_confirmed_success_clears_just_that_key()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "nested", "cooldown.json");
        try
        {
            var store = new SpecialOrderVideoFailureCooldownFileStore(path, new FileSystemLedgerStorage()); var satin = new SpecialOrderVideoFailureCooldownCoordinator(store, Satin); var decorate = new SpecialOrderVideoFailureCooldownCoordinator(store, Decorate);
            var initial = satin.Inspect(1000); Assert.Equal(SpecialOrderVideoCooldownCoordinatorStatus.Evaluated, initial.Status); Assert.Equal("video-cooldown-no-failure-entry", initial.Reason); Assert.False(initial.CoolingDown); Assert.Null(initial.UntilMs); Assert.Empty(initial.Failures!); Assert.False(File.Exists(path));
            var recorded = satin.RecordExplicitFailure(1000); Assert.Equal(SpecialOrderVideoCooldownCoordinatorStatus.Applied, recorded.Status); Assert.Equal("video-cooldown-failure-recorded", recorded.Reason); Assert.Equal(301000, recorded.Failures![Satin]); Assert.Null(recorded.CoolingDown); Assert.Null(recorded.UntilMs); Assert.Single(recorded.Failures);
            var restarted = new SpecialOrderVideoFailureCooldownCoordinator(new SpecialOrderVideoFailureCooldownFileStore(path, new FileSystemLedgerStorage()), Satin); var active = restarted.Inspect(1000); Assert.True(active.CoolingDown); Assert.Equal(301000, active.UntilMs); Assert.Equal("video-cooldown-active", active.Reason); Assert.True(restarted.Inspect(300999).CoolingDown); Assert.False(restarted.Inspect(301000).CoolingDown); Assert.Equal("video-cooldown-expired", restarted.Inspect(301000).Reason); Assert.Equal(301000, restarted.Inspect(301000).UntilMs); Assert.True(restarted.Inspect(301000).Failures!.ContainsKey(Satin));
            Assert.False(decorate.Inspect(1000).CoolingDown); Assert.True(decorate.RecordExplicitFailure(2000).Status == SpecialOrderVideoCooldownCoordinatorStatus.Applied); Assert.Equal(302000, decorate.Inspect(201000).Failures![Decorate]); Assert.True(decorate.Inspect(201000).CoolingDown); Assert.Equal(301000, satin.Inspect(201000).Failures![Satin]);
            var refreshed = satin.RecordExplicitFailure(250000); Assert.Equal(550000, refreshed.Failures![Satin]); Assert.Equal(302000, refreshed.Failures[Decorate]); Assert.True(satin.Inspect(301000).CoolingDown);
            var cleared = satin.ClearAfterExplicitConfirmedSuccess(); Assert.Equal(SpecialOrderVideoCooldownCoordinatorStatus.Applied, cleared.Status); Assert.Equal("video-cooldown-confirmed-success-cleared", cleared.Reason); Assert.False(cleared.Failures!.ContainsKey(Satin)); Assert.Equal(302000, cleared.Failures[Decorate]); Assert.False(satin.Inspect(301000).CoolingDown); Assert.Equal("video-cooldown-no-failure-entry", satin.Inspect(301000).Reason); Assert.True(decorate.Inspect(301000).CoolingDown);
            var again = new SpecialOrderVideoFailureCooldownCoordinator(new SpecialOrderVideoFailureCooldownFileStore(path, new FileSystemLedgerStorage()), Satin).ClearAfterExplicitConfirmedSuccess(); Assert.Equal(SpecialOrderVideoCooldownCoordinatorStatus.Applied, again.Status); Assert.Single(again.Failures!); Assert.True(again.Failures!.ContainsKey(Decorate)); Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp")); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Invalid_constructor_binding_time_and_corrupt_files_fail_without_overwriting_or_claiming_success()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "cooldown.json");
        try
        {
            var store = new SpecialOrderVideoFailureCooldownFileStore(path, new FileSystemLedgerStorage()); Assert.Throws<ArgumentNullException>(() => new SpecialOrderVideoFailureCooldownCoordinator(null!, Satin)); Assert.Throws<ArgumentException>(() => new SpecialOrderVideoFailureCooldownCoordinator(store, new(0, SpecialOrderVideoCooldownScope.Kind, 7))); Assert.Throws<ArgumentException>(() => new SpecialOrderVideoFailureCooldownCoordinator(store, new(19, SpecialOrderVideoCooldownScope.Box, 0)));
            var coord = new SpecialOrderVideoFailureCooldownCoordinator(store, Satin); var rejected = coord.RecordExplicitFailure(-1); Assert.Equal(SpecialOrderVideoCooldownCoordinatorStatus.Rejected, rejected.Status); Assert.Equal("video-cooldown-time-invalid", rejected.Reason); Assert.NotNull(rejected.Failures); Assert.Null(rejected.CoolingDown); Assert.False(File.Exists(path));
            Directory.CreateDirectory(dir); File.WriteAllText(path, "{\"version\":1,\"entries\":[{\"shareId\":19,\"scope\":1,\"scopeId\":7,\"untilUnixMs\":299999}]}"); var original = File.ReadAllText(path);
            foreach (var result in new[] { coord.RecordExplicitFailure(1000), coord.ClearAfterExplicitConfirmedSuccess(), coord.Inspect(1000) }) { Assert.Equal(SpecialOrderVideoCooldownCoordinatorStatus.Unavailable, result.Status); Assert.Equal("special-video-cooldown-state-invalid", result.Reason); Assert.Null(result.Failures); Assert.Null(result.CoolingDown); Assert.Null(result.UntilMs); }
            Assert.Equal(original, File.ReadAllText(path)); Assert.Empty(Directory.GetFiles(dir, "*.tmp")); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
            var inspect = coord.Inspect(-1); Assert.Equal(SpecialOrderVideoCooldownCoordinatorStatus.Unavailable, inspect.Status); Assert.Null(inspect.CoolingDown);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Held_lease_blocks_coordinator_without_mutation_and_write_failure_is_reported_as_persistence_failed()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "cooldown.json");
        try
        {
            var store = new SpecialOrderVideoFailureCooldownFileStore(path, new FileSystemLedgerStorage()); var coord = new SpecialOrderVideoFailureCooldownCoordinator(store, Satin); using (var held = store.TryAcquireExclusiveLease(out var ignored)) { Assert.Null(ignored); Assert.NotNull(held); foreach (var result in new[] { coord.RecordExplicitFailure(1000), coord.ClearAfterExplicitConfirmedSuccess(), coord.Inspect(1000) }) { Assert.Equal(SpecialOrderVideoCooldownCoordinatorStatus.Unavailable, result.Status); Assert.Equal("special-video-cooldown-file-lock-busy", result.Reason); Assert.Null(result.Failures); Assert.Null(result.CoolingDown); } Assert.False(File.Exists(path)); }
            Assert.True(PersistentLockReleasedProbe.IsReleased(path)); store.Write(ImmutableDictionary<SpecialOrderVideoCooldownKey, long>.Empty); File.SetAttributes(path, FileAttributes.ReadOnly);
            var failed = coord.RecordExplicitFailure(1000); Assert.Equal(SpecialOrderVideoCooldownCoordinatorStatus.PersistenceFailed, failed.Status); Assert.Equal("special-video-cooldown-persist-failed", failed.Reason); Assert.Null(failed.Failures); Assert.Null(failed.CoolingDown); Assert.Empty(Directory.GetFiles(dir, "*.tmp")); Assert.True(File.Exists(path)); Assert.Equal(FileAttributes.ReadOnly, File.GetAttributes(path) & FileAttributes.ReadOnly); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
            var inspected = coord.Inspect(1000); Assert.Equal(SpecialOrderVideoCooldownCoordinatorStatus.Evaluated, inspected.Status); Assert.Equal("video-cooldown-no-failure-entry", inspected.Reason); Assert.False(inspected.CoolingDown); Assert.Empty(inspected.Failures!);
            var unchanged = coord.ClearAfterExplicitConfirmedSuccess(); Assert.Equal(SpecialOrderVideoCooldownCoordinatorStatus.Applied, unchanged.Status); Assert.Equal("video-cooldown-confirmed-success-cleared", unchanged.Reason); Assert.Empty(unchanged.Failures!); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (File.Exists(path)) File.SetAttributes(path, FileAttributes.Normal); if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }
}
