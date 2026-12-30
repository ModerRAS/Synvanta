using System.Collections.Immutable;
using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Game.VideoRewards;
using MyGardenWorld.Host;
using MyGardenWorld.Rules.VideoRewards;
using Xunit;

namespace MyGardenWorld.Game.Tests;

/// <summary>Real-file integration through Host DI: no in-memory resolver, only real disk files.</summary>
public sealed class VideoRewardAttemptArchiveIntegrationTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mgw-video-reward-it-" + Guid.NewGuid().ToString("N"));
    private readonly ServiceProvider _provider;
    private readonly VideoRewardAttemptLocalEntry _entry;
    private readonly IVideoRewardAttemptArchiveResolver _resolver;
    private readonly VideoRewardAttemptFileStore _live;
    private readonly string _livePath;
    private static readonly string[] ExpectedMonths = ["2025-12", "2026-01", "2026-02"];

    public VideoRewardAttemptArchiveIntegrationTests()
    {
        Directory.CreateDirectory(_dir);
        _livePath = Path.Combine(_dir, "video-reward-attempt.json");
        var services = new ServiceCollection();
        services.AddSingleton<IAtomicLedgerStorage>(_ => new FileSystemLedgerStorage());
        services.AddMyGardenWorldVideoRewardAttempt(new VideoRewardAttemptHostConfiguration(_livePath));
        _provider = services.BuildServiceProvider();
        _entry = _provider.GetRequiredService<VideoRewardAttemptLocalEntry>();
        _resolver = _provider.GetRequiredService<IVideoRewardAttemptArchiveResolver>();
        _live = _provider.GetRequiredService<VideoRewardAttemptFileStore>();
    }

    public void Dispose() { _provider.Dispose(); try { if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true); } catch { } }

    private static VideoRewardAttemptEntry Entry(long id, string day, int shareId = 11, VideoRewardAttemptPhase phase = VideoRewardAttemptPhase.Confirmed, int rejection = VideoRewardAttemptRules.NoRejection)
        => new(id, day, shareId, 1000, phase, rejection);

    private static VideoRewardAttemptLedger Ledger(params VideoRewardAttemptEntry[] entries) => new(entries.ToImmutableArray());

    [Fact]
    public void host_di_archive_discovers_prior_and_earlier_months()
    {
        _live.Write(Ledger(
            Entry(1, "2025-12-31"),
            Entry(2, "2026-01-15"),
            Entry(3, "2026-02-01"),
            Entry(4, "2026-03-01", 11, VideoRewardAttemptPhase.Reserved)));
        Assert.Equal(VideoRewardAttemptArchiveCoordinator.ArchiveOutcome.Archived, _entry.Archive("2026-03-02"));
        Assert.Equal(ExpectedMonths, _resolver.KnownMonthKeys());
        Assert.True(File.Exists(Path.Combine(_dir, "video-reward-attempt-archive-2025-12.json")));
        Assert.True(File.Exists(Path.Combine(_dir, "video-reward-attempt-archive-2026-01.json")));
        Assert.True(File.Exists(Path.Combine(_dir, "video-reward-attempt-archive-2026-02.json")));
        Assert.Equal(new long[] { 4 }, _live.Read().Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 1 }, _resolver.ForMonth("2025-12").Read().Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void host_di_reserve_next_high_water_500_to_501()
    {
        var start = new DateOnly(2025, 1, 1);
        var entries = Enumerable.Range(1, 500).Select(i => Entry(i, start.AddDays(i - 1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))).ToArray();
        _resolver.ForMonth("2025-01").Write(Ledger(entries));
        Assert.Equal(VideoRewardAttemptLocalEntry.ReserveOutcome.Reserved, _entry.ReserveNext("2026-12-28", 11, 2000, out var attemptId));
        Assert.Equal(501, attemptId);
    }

    [Fact]
    public void host_di_archive_confirmed_counts_toward_daily_limit()
    {
        _resolver.ForMonth("2026-11").Write(Ledger(Entry(1, "2026-11-01", 14)));
        var before = File.Exists(_livePath) ? File.ReadAllBytes(_livePath) : Array.Empty<byte>();
        Assert.Equal(VideoRewardAttemptLocalEntry.ReserveOutcome.Unavailable, _entry.ReserveNext("2026-11-01", 14, 2000, out var attemptId));
        Assert.Equal(0, attemptId);
        Assert.Equal(before, File.Exists(_livePath) ? File.ReadAllBytes(_livePath) : Array.Empty<byte>());
        Assert.Equal(VideoRewardAttemptLocalEntry.ReserveOutcome.Reserved, _entry.ReserveNext("2026-11-02", 14, 2000, out _));
    }

    [Fact]
    public void host_di_corrupt_shard_is_unavailable()
    {
        var shardPath = Path.Combine(_dir, "video-reward-attempt-archive-2026-11.json");
        File.WriteAllText(shardPath, "{ not json");
        _live.Write(Ledger(Entry(1, "2026-11-01")));
        Assert.Equal(VideoRewardAttemptLocalEntry.ReserveOutcome.Unavailable, _entry.ReserveNext("2026-12-28", 11, 2000, out var attemptId));
        Assert.Equal(0, attemptId);
        Assert.Equal(VideoRewardAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, _entry.Archive("2026-12-28"));
    }

    [Fact]
    public void host_di_shard_lease_busy_is_unavailable_then_retry_succeeds()
    {
        _resolver.ForMonth("2026-11").Write(Ledger(Entry(1, "2026-11-01")));
        var shard = _resolver.ForMonth("2026-11");
        using (shard.TryAcquireExclusiveLease(out _))
        {
            Assert.Equal(VideoRewardAttemptLocalEntry.ReserveOutcome.Unavailable, _entry.ReserveNext("2026-12-28", 11, 2000, out _));
        }
        Assert.Equal(VideoRewardAttemptLocalEntry.ReserveOutcome.Reserved, _entry.ReserveNext("2026-12-28", 11, 2000, out _));
    }

    [Fact]
    public void host_di_registration_has_no_side_effects_and_path_for_month_matches_resolver()
    {
        var config = new VideoRewardAttemptHostConfiguration(_livePath);
        Assert.Equal(_resolver.PathForMonth("2026-11"), config.ArchiveStorePathForMonth("2026-11"));
        Assert.False(File.Exists(_livePath));
        Assert.Empty(Directory.EnumerateFiles(_dir));
        Assert.Throws<ArgumentException>(() => config.ArchiveStorePathForMonth("2026-13"));
        Assert.Throws<ArgumentException>(() => config.ArchiveStorePathForMonth("2026-2"));
    }
}
