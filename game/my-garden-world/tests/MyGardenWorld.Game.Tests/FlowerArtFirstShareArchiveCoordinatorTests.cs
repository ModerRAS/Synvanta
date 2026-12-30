using System.Collections.Immutable;
using MyGardenWorld.Game.FlowerRack;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.FlowerRack;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class FlowerArtFirstShareArchiveCoordinatorTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mgw-first-share-archive-" + Guid.NewGuid().ToString("N"));
    private readonly FlowerArtFirstShareFileStore _live;
    private readonly FlowerArtFirstShareArchiveFileResolver _resolver;

    public FlowerArtFirstShareArchiveCoordinatorTests()
    {
        Directory.CreateDirectory(_dir);
        var storage = new FileSystemLedgerStorage();
        var livePath = Path.Combine(_dir, "first-share.json");
        _live = new FlowerArtFirstShareFileStore(livePath, storage);
        _resolver = new FlowerArtFirstShareArchiveFileResolver(livePath, storage, path => new FlowerArtFirstShareArchiveFileStore(path, storage));
    }

    public void Dispose() { try { if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true); } catch { } }

    private static FlowerArtFirstShareEntry Confirmed(long id, string day, long art) => new(id, day, art, FlowerArtFirstSharePhase.Confirmed, FlowerArtFirstShareRules.NoRejection);

    private static FlowerArtFirstShareEntry Rejected(long id, string day, long art) => new(id, day, art, FlowerArtFirstSharePhase.Rejected, 0);

    private void SeedLive(params FlowerArtFirstShareEntry[] entries) => _live.Write(new FlowerArtFirstShareLedger(ImmutableArray.Create(entries)));

    private static FlowerArtFirstShareLedger Ledger(params FlowerArtFirstShareEntry[] entries) => new(ImmutableArray.Create(entries));

    [Fact]
    public void archive_moves_terminal_entries_to_month_shards_and_keeps_live()
    {
        SeedLive(Confirmed(1, "2025-12-31", 301722), Rejected(2, "2026-02-01", 301723), new FlowerArtFirstShareEntry(3, "2026-03-01", 301724, FlowerArtFirstSharePhase.Reserved, FlowerArtFirstShareRules.NoRejection));
        Assert.Equal(FlowerArtFirstShareArchiveCoordinator.ArchiveOutcome.Archived, FlowerArtFirstShareArchiveCoordinator.Archive(_live, _resolver.ForMonth, "2026-03-01"));
        Assert.Equal("2025-12,2026-02", string.Join(",", _resolver.KnownMonthKeys().OrderBy(k => k, StringComparer.Ordinal)));
        Assert.Equal(new long[] { 3 }, _live.Read().Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 1 }, _resolver.ForMonth("2025-12")!.Read().Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 2 }, _resolver.ForMonth("2026-02")!.Read().Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void archive_no_archivable_entries_when_nothing_terminal_before_current_day()
    {
        SeedLive(new FlowerArtFirstShareEntry(1, "2026-03-01", 301722, FlowerArtFirstSharePhase.Reserved, FlowerArtFirstShareRules.NoRejection));
        Assert.Equal(FlowerArtFirstShareArchiveCoordinator.ArchiveOutcome.NoArchivableEntries, FlowerArtFirstShareArchiveCoordinator.Archive(_live, _resolver.ForMonth, "2026-03-01"));
        Assert.Empty(_resolver.KnownMonthKeys());
    }

    [Fact]
    public void archive_rejects_non_canonical_current_day_key_without_writing()
    {
        SeedLive(Confirmed(1, "2026-02-01", 301722));
        Assert.Equal(FlowerArtFirstShareArchiveCoordinator.ArchiveOutcome.Unavailable, FlowerArtFirstShareArchiveCoordinator.Archive(_live, _resolver.ForMonth, "2026-2-3"));
        Assert.Equal(new long[] { 1 }, _live.Read().Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Empty(_resolver.KnownMonthKeys());
    }

    [Fact]
    public void archive_keeps_live_when_shard_is_corrupt()
    {
        SeedLive(Confirmed(1, "2026-02-01", 301722));
        File.WriteAllText(_resolver.PathForMonth("2026-02"), "{not-json");
        Assert.Equal(FlowerArtFirstShareArchiveCoordinator.ArchiveOutcome.Unavailable, FlowerArtFirstShareArchiveCoordinator.Archive(_live, _resolver.ForMonth, "2026-03-01"));
        Assert.Equal(new long[] { 1 }, _live.Read().Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void archive_keeps_live_when_shard_lease_is_held()
    {
        SeedLive(Confirmed(1, "2026-02-01", 301722));
        using var held = _resolver.ForMonth("2026-02")!.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        Assert.Equal(FlowerArtFirstShareArchiveCoordinator.ArchiveOutcome.Unavailable, FlowerArtFirstShareArchiveCoordinator.Archive(_live, _resolver.ForMonth, "2026-03-01"));
        Assert.Equal(new long[] { 1 }, _live.Read().Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void archive_rejects_month_over_capacity_without_writing()
    {
        var shardEntries = Enumerable.Range(1, 500).Select(i => Confirmed(i, "2026-01-15", 300000 + i)).ToArray();
        _resolver.ForMonth("2026-01")!.Write(Ledger(shardEntries));
        SeedLive(Confirmed(501, "2026-01-20", 400001));
        Assert.Equal(FlowerArtFirstShareArchiveCoordinator.ArchiveOutcome.Unavailable, FlowerArtFirstShareArchiveCoordinator.Archive(_live, _resolver.ForMonth, "2026-02-01"));
        Assert.Equal(500, _resolver.ForMonth("2026-01")!.Read().Ledger!.Entries.Length);
        Assert.Equal(new long[] { 501 }, _live.Read().Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void archive_merges_into_existing_shard_sorted()
    {
        _resolver.ForMonth("2026-01")!.Write(Ledger(Confirmed(5, "2026-01-10", 301725)));
        SeedLive(Confirmed(2, "2026-01-12", 301722), Confirmed(3, "2026-01-13", 301723));
        Assert.Equal(FlowerArtFirstShareArchiveCoordinator.ArchiveOutcome.Archived, FlowerArtFirstShareArchiveCoordinator.Archive(_live, _resolver.ForMonth, "2026-02-01"));
        Assert.Equal(new long[] { 2, 3, 5 }, _resolver.ForMonth("2026-01")!.Read().Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Empty(_live.Read().Ledger!.Entries);
    }

    [Fact]
    public void resolver_path_for_month_matches_archive_naming()
    {
        Assert.Equal(Path.Combine(_dir, "first-share-archive-2026-02.json"), _resolver.PathForMonth("2026-02"));
    }
}