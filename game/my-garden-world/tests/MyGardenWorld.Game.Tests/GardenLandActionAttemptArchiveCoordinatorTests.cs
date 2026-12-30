using System.Collections.Immutable;
using MyGardenWorld.Game.GardenLand;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.GardenLand;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class GardenLandActionAttemptArchiveCoordinatorTests
{
    private static GardenLandActionAttemptEntry Entry(long id, string dayKey, GardenLandActionKind action, long landId, long flowerId, GardenLandActionAttemptPhase phase, int rejection = GardenLandActionAttemptRules.NoRejection)
        => new(id, dayKey, action, landId, flowerId, 1000 + id, phase, rejection);

    private static GardenLandActionAttemptLedger Ledger(params GardenLandActionAttemptEntry[] entries)
        => new(ImmutableArray.Create(entries));

    [Fact]
    public void archive_moves_prior_day_terminal_entries_only()
    {
        var live = new InMemoryActionAttemptStore(Ledger(
            Entry(1, "2026-12-27", GardenLandActionKind.Water, 1, 0, GardenLandActionAttemptPhase.Confirmed),
            Entry(2, "2026-12-27", GardenLandActionKind.Plant, 2, 42, GardenLandActionAttemptPhase.Rejected, (int)GardenLandActionRejectionCategory.SeedUnavailable),
            Entry(3, "2026-12-27", GardenLandActionKind.Water, 3, 0, GardenLandActionAttemptPhase.Reserved),
            Entry(4, "2026-12-27", GardenLandActionKind.SpeedUpFree, 4, 0, GardenLandActionAttemptPhase.Pending),
            Entry(5, "2026-12-27", GardenLandActionKind.Water, 5, 0, GardenLandActionAttemptPhase.LockedUnknown),
            Entry(6, "2026-12-28", GardenLandActionKind.Water, 6, 0, GardenLandActionAttemptPhase.Confirmed),
            Entry(7, "2026-12-29", GardenLandActionKind.Water, 7, 0, GardenLandActionAttemptPhase.Rejected, (int)GardenLandActionRejectionCategory.ServerRejected)));
        var shards = new Dictionary<string, InMemoryActionAttemptStore>();
        var outcome = GardenLandActionAttemptArchiveCoordinator.Archive(live, month =>
            shards.TryGetValue(month, out var shard) ? shard : shards[month] = new InMemoryActionAttemptStore(), "2026-12-28");
        Assert.Equal(GardenLandActionAttemptArchiveCoordinator.ArchiveOutcome.Archived, outcome);
        Assert.Equal(new long[] { 3, 4, 5, 6, 7 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 1, 2 }, shards["2026-12"].Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void archive_no_archivable_entries_writes_nothing()
    {
        var live = new InMemoryActionAttemptStore(Ledger(Entry(1, "2026-12-28", GardenLandActionKind.Water, 1, 0, GardenLandActionAttemptPhase.Confirmed)));
        var outcome = GardenLandActionAttemptArchiveCoordinator.Archive(live, _ => new InMemoryActionAttemptStore(), "2026-12-28");
        Assert.Equal(GardenLandActionAttemptArchiveCoordinator.ArchiveOutcome.NoArchivableEntries, outcome);
        Assert.False(live.Wrote);
        Assert.Equal(new long[] { 1 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void archive_rejects_invalid_current_day_key_without_writing()
    {
        var live = new InMemoryActionAttemptStore(Ledger(Entry(1, "2026-12-27", GardenLandActionKind.Water, 1, 0, GardenLandActionAttemptPhase.Confirmed)));
        var shard = new InMemoryActionAttemptStore();
        foreach (var dayKey in new string?[] { "2026-2-3", "2026-02-30", " ", " 2026-12-28", "2026-12-28 ", "2026/12/28", null })
        {
            Assert.Equal(GardenLandActionAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
                GardenLandActionAttemptArchiveCoordinator.Archive(live, _ => shard, dayKey));
            Assert.False(live.Wrote);
            Assert.False(shard.Wrote);
        }
    }

    [Fact]
    public void archive_rejects_invalid_live_ledger_without_writing()
    {
        var live = new InMemoryActionAttemptStore(Ledger(Entry(1, "2026-2-3", GardenLandActionKind.Water, 1, 0, GardenLandActionAttemptPhase.Confirmed)));
        var shard = new InMemoryActionAttemptStore();
        Assert.Equal(GardenLandActionAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            GardenLandActionAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.False(live.Wrote);
        Assert.False(shard.Wrote);
    }

    [Fact]
    public void archive_rejects_invalid_shard_read_without_writing()
    {
        var live = new InMemoryActionAttemptStore(Ledger(Entry(1, "2026-12-27", GardenLandActionKind.Water, 1, 0, GardenLandActionAttemptPhase.Confirmed)));
        var shard = new InMemoryActionAttemptStore { ReturnInvalid = true };
        Assert.Equal(GardenLandActionAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            GardenLandActionAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.False(live.Wrote);
        Assert.False(shard.Wrote);
    }

    [Fact]
    public void archive_rejects_locked_shard_without_writing()
    {
        var live = new InMemoryActionAttemptStore(Ledger(Entry(1, "2026-12-27", GardenLandActionKind.Water, 1, 0, GardenLandActionAttemptPhase.Confirmed)));
        var shard = new InMemoryActionAttemptStore();
        using var held = shard.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        Assert.Equal(GardenLandActionAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            GardenLandActionAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.False(live.Wrote);
        Assert.False(shard.Wrote);
    }

    [Fact]
    public void archive_rejects_full_shard_without_writing()
    {
        var builder = ImmutableArray.CreateBuilder<GardenLandActionAttemptEntry>();
        for (var i = 1; i <= GardenLandActionAttemptRules.MaxArchivedAttemptsPerMonth; i++)
            builder.Add(Entry(i, "2026-12-27", GardenLandActionKind.Water, i, 0, GardenLandActionAttemptPhase.Confirmed));
        var shard = new InMemoryActionAttemptStore(new GardenLandActionAttemptLedger(builder.ToImmutable()));
        var live = new InMemoryActionAttemptStore(Ledger(Entry(GardenLandActionAttemptRules.MaxArchivedAttemptsPerMonth + 1L, "2026-12-27", GardenLandActionKind.Water, GardenLandActionAttemptRules.MaxArchivedAttemptsPerMonth + 1L, 0, GardenLandActionAttemptPhase.Confirmed)));
        Assert.Equal(GardenLandActionAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            GardenLandActionAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.False(live.Wrote);
        Assert.False(shard.Wrote);
    }

    [Fact]
    public void archive_merges_into_existing_shard_and_is_idempotent_for_identical_entries()
    {
        var existing = Entry(1, "2026-12-27", GardenLandActionKind.Water, 1, 0, GardenLandActionAttemptPhase.Confirmed);
        var shard = new InMemoryActionAttemptStore(Ledger(existing));
        var live = new InMemoryActionAttemptStore(Ledger(
            Entry(2, "2026-12-27", GardenLandActionKind.Water, 2, 0, GardenLandActionAttemptPhase.Confirmed),
            Entry(3, "2026-12-28", GardenLandActionKind.Water, 3, 0, GardenLandActionAttemptPhase.Reserved)));
        Assert.Equal(GardenLandActionAttemptArchiveCoordinator.ArchiveOutcome.Archived,
            GardenLandActionAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.Equal(new long[] { 1, 2 }, shard.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 3 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        // Re-archiving the same live content is a no-op: nothing archivable remains.
        Assert.Equal(GardenLandActionAttemptArchiveCoordinator.ArchiveOutcome.NoArchivableEntries,
            GardenLandActionAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
    }

    [Fact]
    public void archive_rejects_conflicting_shard_entry_without_writing()
    {
        var shard = new InMemoryActionAttemptStore(Ledger(Entry(1, "2026-12-27", GardenLandActionKind.Water, 1, 0, GardenLandActionAttemptPhase.Confirmed)));
        var live = new InMemoryActionAttemptStore(Ledger(Entry(2, "2026-12-27", GardenLandActionKind.Water, 1, 0, GardenLandActionAttemptPhase.Confirmed)));
        Assert.Equal(GardenLandActionAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            GardenLandActionAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.False(live.Wrote);
        Assert.False(shard.Wrote);
    }

    [Fact]
    public void archive_keeps_months_isolated()
    {
        var live = new InMemoryActionAttemptStore(Ledger(
            Entry(1, "2026-11-30", GardenLandActionKind.Water, 1, 0, GardenLandActionAttemptPhase.Confirmed),
            Entry(2, "2026-12-27", GardenLandActionKind.Water, 2, 0, GardenLandActionAttemptPhase.Rejected, (int)GardenLandActionRejectionCategory.ServerRejected),
            Entry(3, "2026-12-28", GardenLandActionKind.Water, 3, 0, GardenLandActionAttemptPhase.Confirmed)));
        var shards = new Dictionary<string, InMemoryActionAttemptStore>();
        var outcome = GardenLandActionAttemptArchiveCoordinator.Archive(live, month =>
            shards.TryGetValue(month, out var shard) ? shard : shards[month] = new InMemoryActionAttemptStore(), "2026-12-28");
        Assert.Equal(GardenLandActionAttemptArchiveCoordinator.ArchiveOutcome.Archived, outcome);
        Assert.Equal(new long[] { 1 }, shards["2026-11"].Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 2 }, shards["2026-12"].Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 3 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void archive_shard_write_failure_leaves_live_untouched()
    {
        var live = new InMemoryActionAttemptStore(Ledger(Entry(1, "2026-12-27", GardenLandActionKind.Water, 1, 0, GardenLandActionAttemptPhase.Confirmed)));
        var shard = new InMemoryActionAttemptStore { FailWrites = true };
        Assert.Equal(GardenLandActionAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            GardenLandActionAttemptArchiveCoordinator.Archive(live, _ => shard, "2026-12-28"));
        Assert.False(live.Wrote);
        Assert.Equal(new long[] { 1 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    private sealed class InMemoryActionAttemptStore : IGardenLandActionAttemptStore
    {
        private GardenLandActionAttemptLedger? _ledger;
        private bool _leaseHeld;
        public bool Wrote { get; private set; }
        public bool ReturnInvalid { get; set; }
        public bool FailWrites { get; set; }
        public GardenLandActionAttemptLedger? Ledger => _ledger;
        public InMemoryActionAttemptStore(GardenLandActionAttemptLedger? ledger = null) => _ledger = ledger;
        public GardenLandActionAttemptFileRead Read() => ReturnInvalid
            ? new(GardenLandActionAttemptFileStatus.Invalid, null, "substitute-invalid")
            : _ledger is null
                ? new(GardenLandActionAttemptFileStatus.Missing, null, null)
                : new(GardenLandActionAttemptFileStatus.Valid, _ledger, null);
        public void Write(GardenLandActionAttemptLedger ledger)
        {
            if (FailWrites) throw new IOException("substitute write failure");
            Wrote = true;
            _ledger = ledger;
        }
        public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage)
        {
            if (_leaseHeld) { errorMessage = "substitute lease held"; return null; }
            _leaseHeld = true; errorMessage = null;
            return new SubstituteLease(() => _leaseHeld = false);
        }
        private sealed class SubstituteLease(Action release) : ILedgerLease
        {
            private Action? _release = release;
            public void Dispose() => Interlocked.Exchange(ref _release, null)?.Invoke();
        }
    }
}
