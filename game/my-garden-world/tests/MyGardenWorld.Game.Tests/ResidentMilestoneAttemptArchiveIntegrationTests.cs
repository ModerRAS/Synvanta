using System.Collections.Immutable;
using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.LedgerStorage;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Game.ResidentOrders;
using MyGardenWorld.Host;
using MyGardenWorld.Rules.ResidentOrders;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class ResidentMilestoneAttemptArchiveIntegrationTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    private readonly string _livePath;

    public ResidentMilestoneAttemptArchiveIntegrationTests()
    {
        _livePath = Path.Combine(_directory, "resident-milestone-attempts.json");
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }

    private ServiceProvider BuildProvider()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IAtomicLedgerStorage, FileSystemLedgerStorage>();
        services.AddMyGardenWorldResidentMilestoneAttempt(new ResidentMilestoneAttemptHostConfiguration(_livePath));
        return services.BuildServiceProvider();
    }

    private void SeedLive(params ResidentMilestoneAttemptEntry[] entries)
    {
        var storage = new FileSystemLedgerStorage();
        Directory.CreateDirectory(_directory);
        Assert.True(storage.TryWriteTextAtomic(_livePath, ResidentMilestoneAttemptCodec.Serialize(new ResidentMilestoneAttemptLedger(ImmutableArray.Create(entries)))));
    }

    private ResidentMilestoneAttemptLedger ReadLive()
    {
        var storage = new FileSystemLedgerStorage();
        Assert.Equal(LedgerFileReadKind.Ok, storage.TryReadText(_livePath, out var text));
        Assert.True(ResidentMilestoneAttemptCodec.TryDeserialize(text, out var ledger, out _));
        return ledger!;
    }

    private ResidentMilestoneAttemptLedger ReadShard(string monthKey)
    {
        var path = new ResidentMilestoneAttemptHostConfiguration(_livePath).ArchiveStorePathForMonth(monthKey);
        Assert.Equal(LedgerFileReadKind.Ok, new FileSystemLedgerStorage().TryReadText(path, out var text));
        Assert.True(ResidentMilestoneAttemptCodec.TryDeserialize(text, out var ledger, out _));
        return ledger!;
    }

    [Fact]
    public void archive_moves_terminal_entries_into_month_shards_and_keeps_recent_live()
    {
        SeedLive(
            new ResidentMilestoneAttemptEntry(1, "2026-12-01", 1, 10, ResidentMilestoneAttemptPhase.Confirmed, ResidentMilestoneAttemptRules.NoRejection),
            new ResidentMilestoneAttemptEntry(2, "2026-12-01", 2, 20, ResidentMilestoneAttemptPhase.Rejected, (int)ResidentMilestoneRejectionCategory.AlreadyReceived),
            new ResidentMilestoneAttemptEntry(3, "2027-01-05", 1, 30, ResidentMilestoneAttemptPhase.Confirmed, ResidentMilestoneAttemptRules.NoRejection),
            new ResidentMilestoneAttemptEntry(4, "2027-01-10", 3, 40, ResidentMilestoneAttemptPhase.Reserved, ResidentMilestoneAttemptRules.NoRejection),
            new ResidentMilestoneAttemptEntry(5, "2027-01-10", 4, 50, ResidentMilestoneAttemptPhase.Pending, ResidentMilestoneAttemptRules.NoRejection));

        using var provider = BuildProvider();
        var local = provider.GetRequiredService<ResidentMilestoneAttemptLocalEntry>();
        Assert.Equal(ResidentMilestoneAttemptArchiveCoordinator.ArchiveOutcome.Archived, local.Archive("2027-01-11"));

        var resolver = provider.GetRequiredService<IResidentMilestoneAttemptArchiveResolver>();
        var known = resolver.KnownMonthKeys(); Assert.Equal(2, known.Count); Assert.Contains("2026-12", known); Assert.Contains("2027-01", known);
        var december = ReadShard("2026-12");
        Assert.Equal(2, december.Entries.Length);
        var january = ReadShard("2027-01");
        Assert.Single(january.Entries);
        Assert.Equal(3L, january.Entries[0].AttemptId);

        var live = ReadLive();
        Assert.Equal(new long[] { 4, 5 }, live.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void reserve_next_after_archive_uses_cross_shard_high_water()
    {
        SeedLive(
            new ResidentMilestoneAttemptEntry(500, "2026-11-30", 1, 10, ResidentMilestoneAttemptPhase.Confirmed, ResidentMilestoneAttemptRules.NoRejection));
        using var provider = BuildProvider();
        var local = provider.GetRequiredService<ResidentMilestoneAttemptLocalEntry>();
        Assert.Equal(ResidentMilestoneAttemptArchiveCoordinator.ArchiveOutcome.Archived, local.Archive("2026-12-01"));
        var result = local.ReserveNext("2026-12-01", 2, 99, out var attemptId);
        Assert.Equal(ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.Reserved, result);
        Assert.Equal(501L, attemptId);
        Assert.Equal(new long[] { 501 }, ReadLive().Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void reserve_next_rejects_confirmed_already_in_archive_without_writing_live()
    {
        SeedLive(
            new ResidentMilestoneAttemptEntry(1, "2026-11-15", 2, 10, ResidentMilestoneAttemptPhase.Confirmed, ResidentMilestoneAttemptRules.NoRejection));
        using var provider = BuildProvider();
        var local = provider.GetRequiredService<ResidentMilestoneAttemptLocalEntry>();
        Assert.Equal(ResidentMilestoneAttemptArchiveCoordinator.ArchiveOutcome.Archived, local.Archive("2026-12-01"));
        var before = File.ReadAllBytes(_livePath);
        var result = local.ReserveNext("2026-11-15", 2, 99, out var attemptId);
        Assert.Equal(ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.TierAlreadyAttempted, result);
        Assert.Equal(0L, attemptId);
        Assert.Equal(before, File.ReadAllBytes(_livePath));
    }

    [Fact]
    public void reserve_next_allows_retry_after_rejected_already_in_archive()
    {
        SeedLive(
            new ResidentMilestoneAttemptEntry(1, "2026-11-15", 2, 10, ResidentMilestoneAttemptPhase.Rejected, (int)ResidentMilestoneRejectionCategory.PanelNotEntered));
        using var provider = BuildProvider();
        var local = provider.GetRequiredService<ResidentMilestoneAttemptLocalEntry>();
        Assert.Equal(ResidentMilestoneAttemptArchiveCoordinator.ArchiveOutcome.Archived, local.Archive("2026-12-01"));
        var result = local.ReserveNext("2026-11-15", 2, 99, out var attemptId);
        Assert.Equal(ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.Reserved, result);
        Assert.Equal(2L, attemptId);
    }

    [Fact]
    public void corrupt_archive_shard_makes_reserve_next_unavailable_and_preserves_live()
    {
        SeedLive(
            new ResidentMilestoneAttemptEntry(1, "2026-11-15", 2, 10, ResidentMilestoneAttemptPhase.Confirmed, ResidentMilestoneAttemptRules.NoRejection));
        using var provider = BuildProvider();
        var local = provider.GetRequiredService<ResidentMilestoneAttemptLocalEntry>();
        Assert.Equal(ResidentMilestoneAttemptArchiveCoordinator.ArchiveOutcome.Archived, local.Archive("2026-12-01"));
        var shardPath = new ResidentMilestoneAttemptHostConfiguration(_livePath).ArchiveStorePathForMonth("2026-11");
        File.WriteAllText(shardPath, "not json");
        var before = File.ReadAllBytes(_livePath);
        var result = local.ReserveNext("2026-12-01", 1, 99, out var attemptId);
        Assert.Equal(ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.Unavailable, result);
        Assert.Equal(0L, attemptId);
        Assert.Equal(before, File.ReadAllBytes(_livePath));
    }

    [Fact]
    public void resolving_and_registering_local_entry_has_no_side_effects()
    {
        Directory.CreateDirectory(_directory);
        using var provider = BuildProvider();
        Assert.NotNull(provider.GetService<IResidentMilestoneAttemptArchiveResolver>());
        Assert.NotNull(provider.GetService<ResidentMilestoneAttemptLocalEntry>());
        Assert.False(File.Exists(_livePath));
        Assert.Empty(Directory.EnumerateFiles(_directory));
    }
}
