using System.Collections.Immutable;
using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.ResidentOrders;
using MyGardenWorld.Host;
using MyGardenWorld.Rules.ResidentOrders;
using Xunit;

namespace MyGardenWorld.Game.Tests;

/// <summary>Real-disk integration: Host DI registration + real files on disk, not in-memory stores.</summary>
public sealed class ResidentOrderSubmitAttemptArchiveIntegrationTests
{
    private static ResidentOrderSubmitAttemptEntry Entry(long id, string dayKey, long boxId, string orderId, ResidentOrderSubmitAttemptPhase phase, int rejection = ResidentOrderSubmitAttemptRules.NoRejection)
        => new(id, dayKey, boxId, orderId, 1000 + id, phase, rejection);

    private static ResidentOrderSubmitAttemptLedger Ledger(params ResidentOrderSubmitAttemptEntry[] entries)
        => new(ImmutableArray.Create(entries));

    private static ServiceProvider BuildProvider(string dir, out string livePath)
    {
        livePath = Path.Combine(dir, "resident-order-submit-attempts.json");
        var services = new ServiceCollection();
        services.AddMyGardenWorldResidentOrderSubmitAttempt(new ResidentOrderSubmitAttemptHostConfiguration(livePath));
        return services.BuildServiceProvider();
    }

    [Fact]
    public void archive_multi_month_known_months_and_high_water_500_to_501()
    {
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "ledgers");
        using var provider = BuildProvider(dir, out _);
        var liveStore = provider.GetRequiredService<ResidentOrderSubmitAttemptFileStore>();
        liveStore.Write(Ledger(
            Entry(499, "2026-11-30", 499, "ord-499", ResidentOrderSubmitAttemptPhase.Rejected, (int)ResidentOrderSubmitRejectionCategory.ServerRejected),
            Entry(500, "2026-12-27", 500, "ord-500", ResidentOrderSubmitAttemptPhase.Confirmed)));
        var entry = provider.GetRequiredService<ResidentOrderSubmitAttemptLocalEntry>();
        var resolver = provider.GetRequiredService<IResidentOrderSubmitAttemptArchiveResolver>();

        Assert.Equal(ResidentOrderSubmitAttemptArchiveCoordinator.ArchiveOutcome.Archived, entry.Archive("2026-12-28"));
        Assert.Empty(liveStore.Read().Ledger!.Entries);
        Assert.Equal(2, resolver.KnownMonthKeys().Count);
        Assert.Contains("2026-11", resolver.KnownMonthKeys());
        Assert.Contains("2026-12", resolver.KnownMonthKeys());
        var november = (ResidentOrderSubmitAttemptArchiveFileStore)resolver.ForMonth("2026-11")!;
        var december = (ResidentOrderSubmitAttemptArchiveFileStore)resolver.ForMonth("2026-12")!;
        Assert.Equal(new long[] { 499 }, november.Read().Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 500 }, december.Read().Ledger!.Entries.Select(e => e.AttemptId).ToArray());

        Assert.Equal(ResidentOrderSubmitAttemptCoordinator.CoordinatorOutcome.Reserved,
            entry.ReserveNext("2026-12-28", 9, "ord-next", 1234, out var attemptId));
        Assert.Equal(501, attemptId);
        Assert.Equal(new long[] { 501 }, liveStore.Read().Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void reserve_next_rejects_archived_business_key_and_live_file_unchanged()
    {
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "ledgers");
        using var provider = BuildProvider(dir, out var livePath);
        var liveStore = provider.GetRequiredService<ResidentOrderSubmitAttemptFileStore>();
        liveStore.Write(Ledger(Entry(500, "2026-12-27", 500, "ord-500", ResidentOrderSubmitAttemptPhase.Confirmed)));
        var entry = provider.GetRequiredService<ResidentOrderSubmitAttemptLocalEntry>();
        Assert.Equal(ResidentOrderSubmitAttemptArchiveCoordinator.ArchiveOutcome.Archived, entry.Archive("2026-12-28"));
        var liveBytesBefore = File.ReadAllBytes(livePath);
        Assert.Equal(ResidentOrderSubmitAttemptCoordinator.CoordinatorOutcome.OrderDayAlreadyAttempted,
            entry.ReserveNext("2026-12-27", 500, "ord-500", 1, out var attemptId));
        Assert.Equal(0, attemptId);
        Assert.Equal(liveBytesBefore, File.ReadAllBytes(livePath));
    }

    [Fact]
    public void corrupt_shard_is_unavailable_and_live_unchanged()
    {
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "ledgers");
        using var provider = BuildProvider(dir, out var livePath);
        var liveStore = provider.GetRequiredService<ResidentOrderSubmitAttemptFileStore>();
        liveStore.Write(Ledger(Entry(1, "2026-12-27", 1, "ord-1", ResidentOrderSubmitAttemptPhase.Confirmed)));
        var entry = provider.GetRequiredService<ResidentOrderSubmitAttemptLocalEntry>();
        var configuration = provider.GetRequiredService<ResidentOrderSubmitAttemptHostConfiguration>();
        var shardPath = configuration.ArchiveStorePathForMonth("2026-12");
        Directory.CreateDirectory(Path.GetDirectoryName(shardPath)!);
        File.WriteAllText(shardPath, "not-json{{{");
        var liveBytesBefore = File.ReadAllBytes(livePath);
        Assert.Equal(ResidentOrderSubmitAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, entry.Archive("2026-12-28"));
        Assert.Equal(liveBytesBefore, File.ReadAllBytes(livePath));
        Assert.Equal(ResidentOrderSubmitAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext("2026-12-28", 9, "ord-next", 1, out var attemptId));
        Assert.Equal(0, attemptId);
    }

    [Fact]
    public void locked_shard_is_unavailable_and_live_unchanged()
    {
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "ledgers");
        using var provider = BuildProvider(dir, out var livePath);
        var liveStore = provider.GetRequiredService<ResidentOrderSubmitAttemptFileStore>();
        liveStore.Write(Ledger(Entry(1, "2026-12-27", 1, "ord-1", ResidentOrderSubmitAttemptPhase.Confirmed)));
        var entry = provider.GetRequiredService<ResidentOrderSubmitAttemptLocalEntry>();
        var resolver = provider.GetRequiredService<IResidentOrderSubmitAttemptArchiveResolver>();
        var shard = (ResidentOrderSubmitAttemptArchiveFileStore)resolver.ForMonth("2026-12")!;
        using var held = shard.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        var liveBytesBefore = File.ReadAllBytes(livePath);
        Assert.Equal(ResidentOrderSubmitAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, entry.Archive("2026-12-28"));
        Assert.Equal(liveBytesBefore, File.ReadAllBytes(livePath));
        held.Dispose();
        Assert.Equal(ResidentOrderSubmitAttemptArchiveCoordinator.ArchiveOutcome.Archived, entry.Archive("2026-12-28"));
    }

    [Fact]
    public void resolver_paths_match_host_config_and_known_months_excludes_non_month_files()
    {
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "ledgers");
        using var provider = BuildProvider(dir, out var livePath);
        var configuration = provider.GetRequiredService<ResidentOrderSubmitAttemptHostConfiguration>();
        var resolver = provider.GetRequiredService<IResidentOrderSubmitAttemptArchiveResolver>();
        var liveStore = provider.GetRequiredService<ResidentOrderSubmitAttemptFileStore>();
        liveStore.Write(Ledger(Entry(1, "2026-12-27", 1, "ord-1", ResidentOrderSubmitAttemptPhase.Confirmed)));
        var entry = provider.GetRequiredService<ResidentOrderSubmitAttemptLocalEntry>();
        Assert.Equal(ResidentOrderSubmitAttemptArchiveCoordinator.ArchiveOutcome.Archived, entry.Archive("2026-12-28"));
        var december = (ResidentOrderSubmitAttemptArchiveFileStore)resolver.ForMonth("2026-12")!;
        Assert.Equal(Path.GetFullPath(configuration.ArchiveStorePathForMonth("2026-12")), december.FullPath);
        File.WriteAllText(Path.Combine(dir, "resident-order-submit-attempts-archive-2026-13.json"), "{}");
        File.WriteAllText(Path.Combine(dir, "resident-order-submit-attempts-archive.json"), "{}");
        File.WriteAllText(Path.Combine(dir, "resident-order-submit-attempts-archive-2026-12.txt"), "{}");
        File.WriteAllText(Path.Combine(dir, "resident-order-submit-attempts-archive-2026-2.json"), "{}");
        Assert.Single(resolver.KnownMonthKeys(), "2026-12");
        Assert.True(File.Exists(livePath));
    }

    [Fact]
    public void host_registration_creates_no_files()
    {
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "ledgers");
        using var provider = BuildProvider(dir, out var livePath);
        Assert.NotNull(provider.GetService<ResidentOrderSubmitAttemptLocalEntry>());
        Assert.NotNull(provider.GetService<IResidentOrderSubmitAttemptArchiveResolver>());
        Assert.False(File.Exists(livePath));
        Assert.False(Directory.Exists(dir));
    }
}
