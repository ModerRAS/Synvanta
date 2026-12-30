using System.Collections.Immutable;
using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Game.Pearl;
using MyGardenWorld.Host;
using MyGardenWorld.Rules.Pearl;
using Xunit;

namespace MyGardenWorld.Game.Tests;

/// <summary>Real-file integration through Host DI: no in-memory resolver, only real disk files.</summary>
public sealed class PearlDailyFreeAttemptArchiveIntegrationTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mgw-pearl-free-it-" + Guid.NewGuid().ToString("N"));
    private readonly ServiceProvider _provider;
    private readonly PearlDailyFreeAttemptLocalEntry _entry;
    private readonly IPearlDailyFreeAttemptArchiveResolver _resolver;
    private readonly PearlDailyFreeAttemptFileStore _live;
    private readonly string _livePath;

    public PearlDailyFreeAttemptArchiveIntegrationTests()
    {
        Directory.CreateDirectory(_dir);
        _livePath = Path.Combine(_dir, "pearl-daily-free.json");
        var services = new ServiceCollection();
        services.AddSingleton<IAtomicLedgerStorage>(_ => new FileSystemLedgerStorage());
        services.AddMyGardenWorldPearlDailyFreeAttempt(new PearlDailyFreeAttemptHostConfiguration(_livePath));
        _provider = services.BuildServiceProvider();
        _entry = _provider.GetRequiredService<PearlDailyFreeAttemptLocalEntry>();
        _resolver = _provider.GetRequiredService<IPearlDailyFreeAttemptArchiveResolver>();
        _live = _provider.GetRequiredService<PearlDailyFreeAttemptFileStore>();
    }

    public void Dispose() { _provider.Dispose(); try { if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true); } catch { } }

    private static PearlDailyFreeAttemptEntry Entry(long id, string day, PearlDailyFreeAttemptPhase phase = PearlDailyFreeAttemptPhase.Confirmed, int rejection = -1)
        => new(id, day, 1000, phase, rejection);

    private static PearlDailyFreeAttemptLedger Ledger(params PearlDailyFreeAttemptEntry[] entries) => new(entries.ToImmutableArray());

    private static string DayFrom(DateOnly start, int offset) => start.AddDays(offset).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public void host_di_archive_discovers_prior_and_earlier_months()
    {
        Assert.True(_live.Write(Ledger(
            Entry(1, "2025-12-31"),
            Entry(2, "2026-01-15"),
            Entry(3, "2026-02-01"),
            Entry(4, "2026-03-01", PearlDailyFreeAttemptPhase.Reserved))));
        Assert.Equal(PearlDailyFreeAttemptArchiveCoordinator.ArchiveOutcome.Archived, _entry.Archive("2026-03-02"));
        string[] expectedMonths = { "2025-12", "2026-01", "2026-02" };
        Assert.Equal(expectedMonths, _resolver.KnownMonthKeys().OrderBy(k => k, StringComparer.Ordinal).ToArray());
        Assert.True(File.Exists(Path.Combine(_dir, "pearl-daily-free-archive-2025-12.json")));
        Assert.True(File.Exists(Path.Combine(_dir, "pearl-daily-free-archive-2026-01.json")));
        Assert.True(File.Exists(Path.Combine(_dir, "pearl-daily-free-archive-2026-02.json")));
        Assert.Equal(new long[] { 4 }, _live.Read().Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 1 }, _resolver.ForMonth("2025-12").Read().Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void host_di_reserve_next_high_water_500_to_501()
    {
        var start = new DateOnly(2025, 1, 1);
        var entries = Enumerable.Range(1, 500).Select(i => Entry(i, DayFrom(start, i - 1))).ToArray();
        Assert.True(_resolver.ForMonth("2025-01").Write(Ledger(entries)));
        Assert.Equal(PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.Reserved, _entry.ReserveNext("2026-12-28", 2000, out var attemptId));
        Assert.Equal(501, attemptId);
    }

    [Fact]
    public void host_di_archived_day_key_rejected_and_live_not_written()
    {
        Assert.True(_resolver.ForMonth("2026-01").Write(Ledger(Entry(7, "2026-01-15"))));
        Assert.Equal(PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.DayAlreadyAttempted, _entry.ReserveNext("2026-01-15", 2000, out var attemptId));
        Assert.Equal(0, attemptId);
        Assert.Equal(PearlDailyFreeAttemptFileStatus.Missing, _live.Read().Status);
        Assert.False(File.Exists(_livePath));
    }

    [Fact]
    public void host_di_corrupt_shard_reserve_next_unavailable()
    {
        File.WriteAllText(Path.Combine(_dir, "pearl-daily-free-archive-2026-01.json"), "{not-json");
        Assert.Equal(PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.Unavailable, _entry.ReserveNext("2026-12-28", 2000, out var attemptId));
        Assert.Equal(0, attemptId);
        Assert.Equal(PearlDailyFreeAttemptFileStatus.Missing, _live.Read().Status);
    }

    [Fact]
    public void host_di_corrupt_shard_archive_unavailable_live_unchanged()
    {
        Assert.True(_live.Write(Ledger(Entry(1, "2026-11-30"))));
        var before = File.ReadAllBytes(_livePath);
        File.WriteAllText(Path.Combine(_dir, "pearl-daily-free-archive-2026-11.json"), "{not-json");
        Assert.Equal(PearlDailyFreeAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, _entry.Archive("2026-12-28"));
        Assert.Equal(before, File.ReadAllBytes(_livePath));
    }

    [Fact]
    public void host_di_locked_shard_reserve_next_unavailable()
    {
        Assert.True(_resolver.ForMonth("2026-11").Write(Ledger(Entry(7, "2026-11-15"))));
        using var held = _resolver.ForMonth("2026-11").TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        Assert.Equal(PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.Unavailable, _entry.ReserveNext("2026-12-28", 2000, out var attemptId));
        Assert.Equal(0, attemptId);
        Assert.False(File.Exists(_livePath));
    }

    [Fact]
    public void host_di_locked_shard_archive_unavailable_live_unchanged()
    {
        Assert.True(_live.Write(Ledger(Entry(1, "2026-11-30"))));
        using var held = _resolver.ForMonth("2026-11").TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        Assert.Equal(PearlDailyFreeAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, _entry.Archive("2026-12-28"));
        Assert.Equal(new long[] { 1 }, _live.Read().Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }
}
