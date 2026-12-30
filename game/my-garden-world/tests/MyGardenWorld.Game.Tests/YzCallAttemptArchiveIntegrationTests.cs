using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.ActivityRewards;
using MyGardenWorld.Host;
using MyGardenWorld.Rules.ActivityRewards;

namespace MyGardenWorld.Game.Tests;

public sealed class YzCallAttemptArchiveIntegrationTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mgw-yzcall-integration-" + Guid.NewGuid().ToString("N"));

    private (ServiceProvider Provider, YzCallAttemptHostConfiguration Config) Build()
    {
        var config = new YzCallAttemptHostConfiguration(Path.Combine(_dir, "yzcall-attempt.json"));
        var services = new ServiceCollection();
        services.AddMyGardenWorldYzCallAttempt(config);
        return (services.BuildServiceProvider(), config);
    }

    [Fact]
    public void HostDi_reserve_mark_attempted_then_archive_moves_period_to_month_shard()
    {
        var (provider, config) = Build();
        using var _ = provider;
        var entry = provider.GetRequiredService<YzCallAttemptLocalEntry>();
        var live = provider.GetRequiredService<YzCallAttemptFileStore>();
        Assert.Equal(YzCallAttemptCoordinator.CoordinatorOutcome.Reserved,
            entry.ReserveNext(5801, new DateOnly(2026, 11, 30), out var attemptId));
        Assert.Equal(1, attemptId);
        Assert.Equal(YzCallAttemptCoordinator.CoordinatorOutcome.Attempted,
            YzCallAttemptCoordinator.MarkAttempted(live, attemptId));
        Assert.Equal(YzCallAttemptArchiveCoordinator.ArchiveOutcome.Archived, entry.Archive(new DateOnly(2026, 12, 1)));
        Assert.Empty(live.Read().Ledger!.Entries);
        var shardPath = config.ArchiveStorePathForMonth("2026-11");
        Assert.True(File.Exists(shardPath));
        Assert.Equal(shardPath, provider.GetRequiredService<IYzCallAttemptArchiveResolver>().PathForMonth("2026-11"));
        var shard = new YzCallAttemptArchiveFileStore(shardPath, provider.GetRequiredService<MyGardenWorld.Game.Persistence.IAtomicLedgerStorage>()).Read();
        Assert.Equal(YzCallAttemptFileStatus.Valid, shard.Status);
        Assert.Single(shard.Ledger!.Entries);
        Assert.Equal(1, shard.Ledger.Entries[0].AttemptId);
        Assert.Equal(YzCallAttemptPhase.Attempted, shard.Ledger.Entries[0].Phase);
        Assert.Equal(YzCallAttemptArchiveCoordinator.ArchiveOutcome.NoArchivableEntries, entry.Archive(new DateOnly(2026, 12, 1)));
    }

    [Fact]
    public void Archived_attempted_key_permanently_blocks_reserve_and_new_key_continues_high_water()
    {
        var (provider, _) = Build();
        using var _ = provider;
        var entry = provider.GetRequiredService<YzCallAttemptLocalEntry>();
        var live = provider.GetRequiredService<YzCallAttemptFileStore>();
        Assert.Equal(YzCallAttemptCoordinator.CoordinatorOutcome.Reserved,
            entry.ReserveNext(5801, new DateOnly(2026, 11, 30), out var firstId));
        Assert.Equal(YzCallAttemptCoordinator.CoordinatorOutcome.Attempted,
            YzCallAttemptCoordinator.MarkAttempted(live, firstId));
        Assert.Equal(YzCallAttemptArchiveCoordinator.ArchiveOutcome.Archived, entry.Archive(new DateOnly(2026, 12, 1)));
        var liveBefore = File.ReadAllText(live.FullPath);
        Assert.Equal(YzCallAttemptCoordinator.CoordinatorOutcome.AlreadyRecorded,
            entry.ReserveNext(5801, new DateOnly(2026, 11, 30), out var blockedId));
        Assert.Equal(0, blockedId);
        Assert.Equal(liveBefore, File.ReadAllText(live.FullPath));
        Assert.Equal(YzCallAttemptCoordinator.CoordinatorOutcome.Reserved,
            entry.ReserveNext(5802, new DateOnly(2026, 12, 1), out var nextId));
        Assert.Equal(2, nextId);
    }

    [Fact]
    public void HostDi_registration_alone_creates_no_files()
    {
        var (provider, _) = Build();
        using var _ = provider;
        Assert.NotNull(provider.GetService<YzCallAttemptLocalEntry>());
        Assert.NotNull(provider.GetService<IYzCallAttemptArchiveResolver>());
        Assert.False(Directory.Exists(_dir));
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
