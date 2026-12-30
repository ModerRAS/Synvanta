using System.Collections.Immutable;
using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.FlowerRack;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Host;
using MyGardenWorld.Rules.FlowerRack;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class FlowerArtFirstShareArchiveIntegrationTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mgw-first-share-it-" + Guid.NewGuid().ToString("N"));
    private readonly ServiceProvider _provider;
    private readonly FlowerArtFirstShareLocalEntry _entry;
    private readonly IFlowerArtFirstShareArchiveResolver _resolver;
    private readonly FlowerArtFirstShareFileStore _live;
    private readonly string _livePath;

    public FlowerArtFirstShareArchiveIntegrationTests()
    {
        Directory.CreateDirectory(_dir);
        _livePath = Path.Combine(_dir, "first-share.json");
        var services = new ServiceCollection();
        services.AddSingleton<IAtomicLedgerStorage>(_ => new FileSystemLedgerStorage());
        services.AddMyGardenWorldFlowerArtFirstShare(new FlowerArtFirstShareHostConfiguration(_livePath));
        _provider = services.BuildServiceProvider();
        _entry = _provider.GetRequiredService<FlowerArtFirstShareLocalEntry>();
        _resolver = _provider.GetRequiredService<IFlowerArtFirstShareArchiveResolver>();
        _live = _provider.GetRequiredService<FlowerArtFirstShareFileStore>();
    }

    public void Dispose() { _provider.Dispose(); try { if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true); } catch { } }

    private static FlowerArtFirstShareEntry Confirmed(long id, string day, long art) => new(id, day, art, FlowerArtFirstSharePhase.Confirmed, FlowerArtFirstShareRules.NoRejection);

    private static FlowerArtFirstShareLedger Ledger(params FlowerArtFirstShareEntry[] entries) => new(ImmutableArray.Create(entries));

    [Fact]
    public void host_di_archive_discovers_earlier_months_and_reserve_next_continues()
    {
        _live.Write(Ledger(Confirmed(1, "2025-12-31", 301722), Confirmed(2, "2026-01-15", 301723), Confirmed(3, "2026-02-01", 301724)));
        Assert.Equal(FlowerArtFirstShareArchiveCoordinator.ArchiveOutcome.Archived, _entry.Archive("2026-03-01"));
        Assert.Equal("2025-12,2026-01,2026-02", string.Join(",", _resolver.KnownMonthKeys().OrderBy(k => k, StringComparer.Ordinal)));
        Assert.True(File.Exists(Path.Combine(_dir, "first-share-archive-2026-01.json")));
        Assert.Empty(_live.Read().Ledger!.Entries);
        Assert.Equal(FlowerArtFirstShareCoordinator.CoordinatorOutcome.Reserved, _entry.ReserveNext("2026-03-01", 301725, 0, out var id));
        Assert.Equal(4, id);
    }

    [Fact]
    public void host_di_reserve_next_high_water_500_to_501()
    {
        var entries = Enumerable.Range(1, 500).Select(i => Confirmed(i, "2026-01-15", 300000 + i)).ToArray();
        _resolver.ForMonth("2026-01")!.Write(Ledger(entries));
        Assert.Equal(FlowerArtFirstShareCoordinator.CoordinatorOutcome.Reserved, _entry.ReserveNext("2026-02-01", 400001, 0, out var id));
        Assert.Equal(501, id);
    }

    [Fact]
    public void host_di_archived_business_key_rejected_and_live_untouched()
    {
        _resolver.ForMonth("2026-01")!.Write(Ledger(Confirmed(7, "2026-01-15", 301722)));
        Assert.Equal(FlowerArtFirstShareCoordinator.CoordinatorOutcome.AlreadyRecorded, _entry.ReserveNext("2026-01-15", 301722, 0, out var id));
        Assert.Equal(0, id);
        Assert.Equal(FlowerArtFirstShareFileStatus.Missing, _live.Read().Status);
    }

    [Fact]
    public void host_di_corrupt_shard_makes_reserve_next_unavailable()
    {
        File.WriteAllText(new FlowerArtFirstShareHostConfiguration(_livePath).ArchiveStorePathForMonth("2026-01"), "{corrupt");
        Assert.Equal(FlowerArtFirstShareCoordinator.CoordinatorOutcome.Unavailable, _entry.ReserveNext("2026-02-01", 301722, 0, out var id));
        Assert.Equal(0, id);
        Assert.Equal(FlowerArtFirstShareFileStatus.Missing, _live.Read().Status);
    }

    [Fact]
    public void host_di_held_shard_lease_makes_archive_unavailable()
    {
        _live.Write(Ledger(Confirmed(1, "2026-01-15", 301722)));
        using var held = _resolver.ForMonth("2026-01")!.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        Assert.Equal(FlowerArtFirstShareArchiveCoordinator.ArchiveOutcome.Unavailable, _entry.Archive("2026-02-01"));
        Assert.Equal(new long[] { 1 }, _live.Read().Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }
}