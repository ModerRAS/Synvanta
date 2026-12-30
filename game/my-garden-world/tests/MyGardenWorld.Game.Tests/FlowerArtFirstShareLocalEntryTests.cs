using System.Collections.Immutable;
using MyGardenWorld.Game.FlowerRack;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.FlowerRack;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class FlowerArtFirstShareLocalEntryTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mgw-first-share-local-" + Guid.NewGuid().ToString("N"));
    private readonly FlowerArtFirstShareFileStore _live;
    private readonly FlowerArtFirstShareArchiveFileResolver _resolver;
    private readonly FlowerArtFirstShareLocalEntry _entry;

    public FlowerArtFirstShareLocalEntryTests()
    {
        Directory.CreateDirectory(_dir);
        var storage = new FileSystemLedgerStorage();
        var livePath = Path.Combine(_dir, "first-share.json");
        _live = new FlowerArtFirstShareFileStore(livePath, storage);
        _resolver = new FlowerArtFirstShareArchiveFileResolver(livePath, storage, path => new FlowerArtFirstShareArchiveFileStore(path, storage));
        _entry = new FlowerArtFirstShareLocalEntry(_live, _resolver);
    }

    public void Dispose() { try { if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true); } catch { } }

    private static FlowerArtFirstShareEntry Confirmed(long id, string day, long art) => new(id, day, art, FlowerArtFirstSharePhase.Confirmed, FlowerArtFirstShareRules.NoRejection);

    private static FlowerArtFirstShareLedger Ledger(params FlowerArtFirstShareEntry[] entries) => new(ImmutableArray.Create(entries));

    [Fact]
    public void reserve_next_uses_live_max_plus_one()
    {
        Assert.Equal(FlowerArtFirstShareCoordinator.CoordinatorOutcome.Reserved, _entry.ReserveNext("2026-03-01", 301722, 0, out var id));
        Assert.Equal(1, id);
        Assert.Equal(FlowerArtFirstShareCoordinator.CoordinatorOutcome.Reserved, _entry.ReserveNext("2026-03-01", 301723, 0, out id));
        Assert.Equal(2, id);
    }

    [Fact]
    public void reserve_next_uses_high_water_across_archived_months()
    {
        _resolver.ForMonth("2025-12")!.Write(Ledger(Confirmed(499, "2025-12-01", 301722)));
        _resolver.ForMonth("2026-01")!.Write(Ledger(Confirmed(500, "2026-01-01", 301723)));
        Assert.Equal(FlowerArtFirstShareCoordinator.CoordinatorOutcome.Reserved, _entry.ReserveNext("2026-03-01", 301724, 0, out var id));
        Assert.Equal(501, id);
    }

    [Fact]
    public void reserve_next_rejects_business_key_already_archived_without_writing_live()
    {
        _resolver.ForMonth("2026-01")!.Write(Ledger(Confirmed(7, "2026-01-15", 301722)));
        Assert.Equal(FlowerArtFirstShareCoordinator.CoordinatorOutcome.AlreadyRecorded, _entry.ReserveNext("2026-01-15", 301722, 0, out var id));
        Assert.Equal(0, id);
        Assert.Equal(FlowerArtFirstShareFileStatus.Missing, _live.Read().Status);
    }

    [Fact]
    public void reserve_next_rejects_corrupt_shard()
    {
        File.WriteAllText(_resolver.PathForMonth("2026-01"), "{not-json");
        Assert.Equal(FlowerArtFirstShareCoordinator.CoordinatorOutcome.Unavailable, _entry.ReserveNext("2026-03-01", 301722, 0, out var id));
        Assert.Equal(0, id);
    }

    [Fact]
    public void reserve_next_rejects_non_terminal_shard_entry()
    {
        _resolver.ForMonth("2026-01")!.Write(Ledger(new FlowerArtFirstShareEntry(1, "2026-01-15", 301722, FlowerArtFirstSharePhase.Reserved, FlowerArtFirstShareRules.NoRejection)));
        Assert.Equal(FlowerArtFirstShareCoordinator.CoordinatorOutcome.Unavailable, _entry.ReserveNext("2026-03-01", 301723, 0, out var id));
        Assert.Equal(0, id);
    }

    [Fact]
    public void reserve_next_rejects_shard_over_month_capacity()
    {
        // 501 entries exceed the monthly cap and cannot be written through the validating
        // store, so write raw v1 JSON directly to simulate an oversized shard on disk.
        var parts = new System.Collections.Generic.List<string>();
        for (var i = 1; i <= 501; i++)
            parts.Add("{\"attemptId\":" + i + ",\"dayKey\":\"2026-01-15\",\"flowerArtId\":" + (300000 + i) + ",\"phase\":2,\"rejection\":-1}");
        File.WriteAllText(_resolver.PathForMonth("2026-01"), "{\"version\":1,\"entries\":[" + string.Join(",", parts) + "]}");
        Assert.Equal(FlowerArtFirstShareCoordinator.CoordinatorOutcome.Unavailable, _entry.ReserveNext("2026-03-01", 400001, 0, out var id));
        Assert.Equal(0, id);
    }

    [Fact]
    public void reserve_next_unavailable_when_shard_lease_held()
    {
        _resolver.ForMonth("2026-01")!.Write(Ledger(Confirmed(1, "2026-01-15", 301722)));
        using var held = _resolver.ForMonth("2026-01")!.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        Assert.Equal(FlowerArtFirstShareCoordinator.CoordinatorOutcome.Unavailable, _entry.ReserveNext("2026-03-01", 301722, 0, out var id));
        Assert.Equal(0, id);
    }

    [Fact]
    public void archive_then_reserve_next_continues_from_archived_high_water()
    {
        _live.Write(Ledger(Confirmed(1, "2026-01-10", 301722), Confirmed(2, "2026-01-11", 301723)));
        Assert.Equal(FlowerArtFirstShareArchiveCoordinator.ArchiveOutcome.Archived, _entry.Archive("2026-02-01"));
        Assert.Equal(FlowerArtFirstShareCoordinator.CoordinatorOutcome.Reserved, _entry.ReserveNext("2026-02-01", 301724, 0, out var id));
        Assert.Equal(3, id);
    }

    [Fact]
    public void reserve_next_rejects_non_canonical_day_key()
    {
        Assert.Equal(FlowerArtFirstShareCoordinator.CoordinatorOutcome.Unavailable, _entry.ReserveNext("2026-2-3", 301722, 0, out var id));
        Assert.Equal(0, id);
    }
}