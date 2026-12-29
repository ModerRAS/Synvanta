using MyGardenWorld.Game.FlowerUpgrade;
using MyGardenWorld.Rules.FlowerUpgrade;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class FlowerUpgradeGuardRunEvidenceSourceTests
{
    [Fact]
    public void Run_counter_increments_only_while_below_explicit_cap_and_reset_is_manual()
    {
        var counter = new FlowerUpgradeGuardRunCounter();
        Assert.Equal(0, counter.Value); Assert.False(counter.TryRecordAttempt(0)); Assert.False(counter.TryRecordAttempt(-1)); Assert.Equal(0, counter.Value);
        Assert.True(counter.TryRecordAttempt(2)); Assert.True(counter.TryRecordAttempt(2)); Assert.False(counter.TryRecordAttempt(2)); Assert.Equal(2, counter.Value);
        counter.ResetForNewRun(); Assert.Equal(0, counter.Value); Assert.True(counter.TryRecordAttempt(1)); Assert.Equal(1, counter.Value);
    }

    [Fact]
    public async Task Concurrent_attempt_recording_never_exceeds_budget_and_composed_source_reads_counter_and_real_cooldown_file()
    {
        var counter = new FlowerUpgradeGuardRunCounter();
        using var start = new ManualResetEventSlim(false);
        var tasks = Enumerable.Range(0, 32).Select(_ => Task.Run(() => { start.Wait(); return counter.TryRecordAttempt(3); })).ToArray();
        start.Set(); var results = await Task.WhenAll(tasks);
        Assert.Equal(3, results.Count(static accepted => accepted)); Assert.Equal(3, counter.Value);
        var directory = Path.Combine(Path.GetTempPath(), "mygarden-flower-run-evidence-" + Guid.NewGuid().ToString("N")); var path = Path.Combine(directory, "cooldown.json");
        try
        {
            var store = new FlowerUpgradeGuardCooldownFileStore(path, new FileSystemLedgerStorage()); var source = new FlowerUpgradeGuardRunEvidenceSource(counter, store.AsReader());
            Assert.Equal(3, source.ReadUpgradesThisRun()); Assert.Null(source.ReadCooldown()!.BlockedUntilUnixMs);
            Assert.True(store.RecordBusinessRejection(1_800_000_000_000, 300_000).Accepted);
            Assert.Equal(1_800_000_300_000, source.ReadCooldown()!.BlockedUntilUnixMs);
            Assert.Throws<ArgumentNullException>(() => new FlowerUpgradeGuardRunEvidenceSource(null!, store.AsReader()));
            Assert.Throws<ArgumentNullException>(() => new FlowerUpgradeGuardRunEvidenceSource(counter, null!));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }
}
