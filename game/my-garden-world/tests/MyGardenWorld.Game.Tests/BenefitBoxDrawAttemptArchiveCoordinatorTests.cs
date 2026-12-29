using System.Collections.Immutable;
using MyGardenWorld.Game.BenefitBox;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.BenefitBox;

namespace MyGardenWorld.Game.Tests;

public sealed class BenefitBoxDrawAttemptArchiveCoordinatorTests
{
    private static BenefitBoxDrawAttemptEntry Entry(long attemptId, string dayKey, long drawNo, BenefitBoxDrawAttemptPhase phase) =>
        new(attemptId, dayKey, drawNo, 1000 + attemptId, phase, -1);

    private static BenefitBoxDrawAttemptLedger Ledger(params BenefitBoxDrawAttemptEntry[] entries) =>
        new(ImmutableArray.Create(entries));

    [Fact]
    public void archive_moves_prior_day_confirmed_only_and_keeps_locks_live()
    {
        var live = new InMemoryDrawAttemptStore(Ledger(
            Entry(1, "2026-12-27", 1, BenefitBoxDrawAttemptPhase.Confirmed),
            Entry(2, "2026-12-28", 1, BenefitBoxDrawAttemptPhase.Confirmed),
            Entry(3, "2026-12-27", 2, BenefitBoxDrawAttemptPhase.LockedUnknown)));
        var archive = new InMemoryDrawAttemptStore();

        var outcome = BenefitBoxDrawAttemptArchiveCoordinator.Archive(live, archive, "2026-12-28");

        Assert.Equal(BenefitBoxDrawAttemptArchiveCoordinator.ArchiveOutcome.Archived, outcome);
        Assert.Equal(new long[] { 2, 3 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 1 }, archive.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void archive_reports_no_archivable_entries_without_writing()
    {
        var live = new InMemoryDrawAttemptStore(Ledger(Entry(1, "2026-12-28", 1, BenefitBoxDrawAttemptPhase.Confirmed)));
        var archive = new InMemoryDrawAttemptStore();

        var outcome = BenefitBoxDrawAttemptArchiveCoordinator.Archive(live, archive, "2026-12-28");

        Assert.Equal(BenefitBoxDrawAttemptArchiveCoordinator.ArchiveOutcome.NoArchivableEntries, outcome);
        Assert.False(archive.Wrote);
        Assert.Equal(new long[] { 1 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void archive_reports_unavailable_when_archive_lease_is_held()
    {
        var live = new InMemoryDrawAttemptStore(Ledger(Entry(1, "2026-12-27", 1, BenefitBoxDrawAttemptPhase.Confirmed)));
        var archive = new InMemoryDrawAttemptStore();
        using var held = archive.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);

        var outcome = BenefitBoxDrawAttemptArchiveCoordinator.Archive(live, archive, "2026-12-28");

        Assert.Equal(BenefitBoxDrawAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, outcome);
        Assert.Equal(new long[] { 1 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void archive_reports_unavailable_and_leaves_live_untouched_when_archive_write_fails()
    {
        var live = new InMemoryDrawAttemptStore(Ledger(Entry(1, "2026-12-27", 1, BenefitBoxDrawAttemptPhase.Confirmed)));
        var archive = new InMemoryDrawAttemptStore { FailWrite = true };

        var outcome = BenefitBoxDrawAttemptArchiveCoordinator.Archive(live, archive, "2026-12-28");

        Assert.Equal(BenefitBoxDrawAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, outcome);
        Assert.Equal(new long[] { 1 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Null(archive.Ledger);
    }

    [Fact]
    public void live_write_failure_leaves_entry_in_both_ledgers_and_retry_is_idempotent()
    {
        var live = new InMemoryDrawAttemptStore(Ledger(Entry(1, "2026-12-27", 1, BenefitBoxDrawAttemptPhase.Confirmed))) { FailWrite = true };
        var archive = new InMemoryDrawAttemptStore();

        Assert.Equal(BenefitBoxDrawAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            BenefitBoxDrawAttemptArchiveCoordinator.Archive(live, archive, "2026-12-28"));
        Assert.Equal(new long[] { 1 }, archive.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 1 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());

        live.FailWrite = false;
        Assert.Equal(BenefitBoxDrawAttemptArchiveCoordinator.ArchiveOutcome.Archived,
            BenefitBoxDrawAttemptArchiveCoordinator.Archive(live, archive, "2026-12-28"));
        Assert.Empty(live.Ledger!.Entries);
        Assert.Single(archive.Ledger!.Entries);
    }

    [Fact]
    public void real_file_archive_store_round_trips_through_coordinator()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bb-archive-" + Guid.NewGuid().ToString("N"));
        try
        {
            var storage = new FileSystemLedgerStorage();
            var live = new BenefitBoxDrawAttemptFileStore(Path.Combine(dir, "live.json"), storage);
            var archive = new BenefitBoxDrawAttemptArchiveFileStore(Path.Combine(dir, "archive.json"), storage);
            Assert.True(live.Write(Ledger(
                Entry(1, "2026-12-27", 1, BenefitBoxDrawAttemptPhase.Confirmed),
                Entry(2, "2026-12-28", 1, BenefitBoxDrawAttemptPhase.Confirmed))));

            var outcome = BenefitBoxDrawAttemptArchiveCoordinator.Archive(live, archive, "2026-12-28");

            Assert.Equal(BenefitBoxDrawAttemptArchiveCoordinator.ArchiveOutcome.Archived, outcome);
            var liveRead = live.Read();
            var archiveRead = archive.Read();
            Assert.Equal(BenefitBoxDrawAttemptFileStatus.Valid, liveRead.Status);
            Assert.Equal(BenefitBoxDrawAttemptFileStatus.Valid, archiveRead.Status);
            Assert.Equal(new long[] { 2 }, liveRead.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
            Assert.Equal(new long[] { 1 }, archiveRead.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    private sealed class InMemoryDrawAttemptStore : IBenefitBoxDrawAttemptStore
    {
        public InMemoryDrawAttemptStore(BenefitBoxDrawAttemptLedger? ledger = null) => Ledger = ledger;
        public BenefitBoxDrawAttemptLedger? Ledger { get; private set; }
        public bool FailWrite { get; set; }
        public bool Wrote { get; private set; }
        private bool _leaseHeld;

        public BenefitBoxDrawAttemptFileRead Read() => Ledger is null
            ? new(BenefitBoxDrawAttemptFileStatus.Missing, null, null)
            : new(BenefitBoxDrawAttemptFileStatus.Valid, Ledger, null);

        public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage)
        {
            if (_leaseHeld)
            {
                errorMessage = "in-memory lease held";
                return null;
            }
            _leaseHeld = true;
            errorMessage = null;
            return new MemoryLease(() => _leaseHeld = false);
        }

        public bool Write(BenefitBoxDrawAttemptLedger? ledger)
        {
            if (FailWrite) return false;
            Ledger = ledger;
            Wrote = true;
            return true;
        }

        private sealed class MemoryLease(Action release) : ILedgerLease
        {
            private bool _released;
            public void Dispose()
            {
                if (_released) return;
                _released = true;
                release();
            }
        }
    }
}
