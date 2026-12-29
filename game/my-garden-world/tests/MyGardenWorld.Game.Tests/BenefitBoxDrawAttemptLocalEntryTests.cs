using System.Collections.Immutable;
using MyGardenWorld.Game.BenefitBox;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.BenefitBox;

namespace MyGardenWorld.Game.Tests;

public sealed class BenefitBoxDrawAttemptLocalEntryTests
{
    private static BenefitBoxDrawAttemptEntry Confirmed(long attemptId, string dayKey, long drawNo) =>
        new(attemptId, dayKey, drawNo, 1000 + attemptId, BenefitBoxDrawAttemptPhase.Confirmed, -1);

    [Fact]
    public void full_live_ledger_archives_then_reserve_next_uses_archived_high_water_mark()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bb-entry-" + Guid.NewGuid().ToString("N"));
        try
        {
            var storage = new FileSystemLedgerStorage();
            var live = new BenefitBoxDrawAttemptFileStore(Path.Combine(dir, "live.json"), storage);
            var resolver = new BenefitBoxDrawAttemptArchiveFileResolver(Path.Combine(dir, "archive.json"), storage, path => new BenefitBoxDrawAttemptArchiveFileStore(path, storage));
            var entry = new BenefitBoxDrawAttemptLocalEntry(live, resolver);
            var entries = Enumerable.Range(1, BenefitBoxDrawAttemptRules.MaxKeptAttempts)
                .Select(i => Confirmed(i, "2026-12-27", i)).ToArray();
            Assert.True(live.Write(new BenefitBoxDrawAttemptLedger(ImmutableArray.Create(entries))));

            var archived = entry.Archive("2026-12-28", BenefitBoxDrawAttemptArchiveTrigger.CapacityPressure);
            Assert.Equal(BenefitBoxDrawAttemptArchiveCoordinator.ArchiveOutcome.Archived, archived);
            Assert.Empty(live.Read().Ledger!.Entries);

            var shard = resolver.ForMonth("2026-12").Read();
            Assert.Equal(BenefitBoxDrawAttemptFileStatus.Valid, shard.Status);
            Assert.Equal(BenefitBoxDrawAttemptRules.MaxKeptAttempts, shard.Ledger!.Entries.Length);
            Assert.Equal("2026-12", string.Join(",", resolver.KnownMonthKeys()));

            // The live ledger is empty, so a live-only maximum would reuse id 1.
            var outcome = entry.ReserveNext("2026-12-28", 1, 2000, out var attemptId);
            Assert.Equal(BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Reserved, outcome);
            Assert.Equal(BenefitBoxDrawAttemptRules.MaxKeptAttempts + 1L, attemptId);
            Assert.Equal(new long[] { attemptId }, live.Read().Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void reserve_next_without_archive_starts_at_one()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bb-entry-" + Guid.NewGuid().ToString("N"));
        try
        {
            var storage = new FileSystemLedgerStorage();
            var live = new BenefitBoxDrawAttemptFileStore(Path.Combine(dir, "live.json"), storage);
            var entry = new BenefitBoxDrawAttemptLocalEntry(live,
                new BenefitBoxDrawAttemptArchiveFileResolver(Path.Combine(dir, "archive.json"), storage, path => new BenefitBoxDrawAttemptArchiveFileStore(path, storage)));

            Assert.Equal(BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Reserved,
                entry.ReserveNext("2026-12-28", 1, 2000, out var attemptId));
            Assert.Equal(1L, attemptId);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }
}
