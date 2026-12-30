using System.Collections.Immutable;
using MyGardenWorld.Game.ActivityRewards;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.ActivityRewards;

namespace MyGardenWorld.Game.Tests;

public sealed class YzCallAttemptArchiveCoordinatorTests : IDisposable
{
    private static readonly string[] ExpectedKnownMonths = ["2025-12", "2026-11"];

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mgw-yzcall-archive-" + Guid.NewGuid().ToString("N"));
    private readonly string _livePath;
    private readonly FileSystemLedgerStorage _storage = new();

    public YzCallAttemptArchiveCoordinatorTests() => _livePath = Path.Combine(_dir, "yzcall-attempt.json");

    private YzCallAttemptFileStore Live() => new(_livePath, _storage);

    private YzCallAttemptArchiveFileResolver Resolver()
        => new(_livePath, _storage, path => new YzCallAttemptArchiveFileStore(path, _storage));

    private static YzCallAttemptEntry Entry(long id, long batchId, int year, int month, int day, YzCallAttemptPhase phase = YzCallAttemptPhase.Attempted)
        => new(id, new YzCallAttemptKey(batchId, new DateOnly(year, month, day)), phase);

    private static YzCallAttemptLedger Ledger(params YzCallAttemptEntry[] entries) => new(entries.ToImmutableArray());

    private static YzCallAttemptLedger MonthLedger(int count, int year, int month, long startId = 1)
    {
        var builder = ImmutableArray.CreateBuilder<YzCallAttemptEntry>();
        for (var i = 0; i < count; i++)
            builder.Add(Entry(startId + i, 1000 + startId + i, year, month, 1 + (i % 28)));
        return new YzCallAttemptLedger(builder.ToImmutable());
    }

    [Fact]
    public void Archive_moves_only_attempted_strictly_before_current_day_by_period_month()
    {
        Directory.CreateDirectory(_dir);
        Live().Write(Ledger(
            Entry(1, 1, 2026, 11, 30),
            Entry(2, 2, 2026, 11, 15, YzCallAttemptPhase.Reserved),
            Entry(3, 3, 2026, 12, 1),
            Entry(4, 4, 2026, 12, 2),
            Entry(5, 5, 2026, 10, 31)));
        var outcome = YzCallAttemptArchiveCoordinator.Archive(Live(), Resolver(), new DateOnly(2026, 12, 1));
        Assert.Equal(YzCallAttemptArchiveCoordinator.ArchiveOutcome.Archived, outcome);
        Assert.Equal(new long[] { 2, 3, 4 }, Live().Read().Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        var nov = new YzCallAttemptArchiveFileStore(Path.Combine(_dir, "yzcall-attempt-archive-2026-11.json"), _storage).Read();
        Assert.Equal(YzCallAttemptFileStatus.Valid, nov.Status);
        Assert.Equal(new long[] { 1 }, nov.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        var oct = new YzCallAttemptArchiveFileStore(Path.Combine(_dir, "yzcall-attempt-archive-2026-10.json"), _storage).Read();
        Assert.Equal(new long[] { 5 }, oct.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.False(File.Exists(Path.Combine(_dir, "yzcall-attempt-archive-2026-12.json")));
    }

    [Fact]
    public void Archive_no_archivable_entries_writes_nothing()
    {
        Directory.CreateDirectory(_dir);
        Live().Write(Ledger(Entry(1, 1, 2026, 11, 15, YzCallAttemptPhase.Reserved), Entry(2, 2, 2026, 12, 1)));
        var before = File.ReadAllBytes(_livePath);
        Assert.Equal(YzCallAttemptArchiveCoordinator.ArchiveOutcome.NoArchivableEntries,
            YzCallAttemptArchiveCoordinator.Archive(Live(), Resolver(), new DateOnly(2026, 12, 1)));
        Assert.Equal(before, File.ReadAllBytes(_livePath));
        Assert.Empty(Directory.GetFiles(_dir, "*-archive-*").ToArray());
    }

    [Fact]
    public void Archive_capacity_499_plus_one_and_500_ok_but_501_rejected_zero_write()
    {
        Directory.CreateDirectory(_dir);
        var shardPath = Path.Combine(_dir, "yzcall-attempt-archive-2026-11.json");
        new YzCallAttemptArchiveFileStore(shardPath, _storage).Write(MonthLedger(499, 2026, 11));
        Live().Write(Ledger(Entry(500, 1500, 2026, 11, 28)));
        Assert.Equal(YzCallAttemptArchiveCoordinator.ArchiveOutcome.Archived,
            YzCallAttemptArchiveCoordinator.Archive(Live(), Resolver(), new DateOnly(2026, 12, 1)));
        Assert.Equal(500, new YzCallAttemptArchiveFileStore(shardPath, _storage).Read().Ledger!.Entries.Length);

        Live().Write(Ledger(Entry(501, 1501, 2026, 11, 28)));
        var liveBefore = File.ReadAllBytes(_livePath);
        var shardBefore = File.ReadAllBytes(shardPath);
        Assert.Equal(YzCallAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            YzCallAttemptArchiveCoordinator.Archive(Live(), Resolver(), new DateOnly(2026, 12, 1)));
        Assert.Equal(liveBefore, File.ReadAllBytes(_livePath));
        Assert.Equal(shardBefore, File.ReadAllBytes(shardPath));
    }

    [Fact]
    public void Archive_bad_shard_is_unavailable_and_live_unchanged()
    {
        Directory.CreateDirectory(_dir);
        Live().Write(Ledger(Entry(1, 1, 2026, 11, 30)));
        File.WriteAllText(Path.Combine(_dir, "yzcall-attempt-archive-2026-11.json"), "{not-json");
        var before = File.ReadAllBytes(_livePath);
        Assert.Equal(YzCallAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            YzCallAttemptArchiveCoordinator.Archive(Live(), Resolver(), new DateOnly(2026, 12, 1)));
        Assert.Equal(before, File.ReadAllBytes(_livePath));
    }

    [Fact]
    public void Archive_shard_containing_reserved_is_unavailable_and_live_unchanged()
    {
        Directory.CreateDirectory(_dir);
        Live().Write(Ledger(Entry(1, 1, 2026, 11, 30)));
        new YzCallAttemptArchiveFileStore(Path.Combine(_dir, "yzcall-attempt-archive-2026-11.json"), _storage)
            .Write(Ledger(Entry(2, 2, 2026, 11, 15, YzCallAttemptPhase.Reserved)));
        var before = File.ReadAllBytes(_livePath);
        Assert.Equal(YzCallAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            YzCallAttemptArchiveCoordinator.Archive(Live(), Resolver(), new DateOnly(2026, 12, 1)));
        Assert.Equal(before, File.ReadAllBytes(_livePath));
    }

    [Fact]
    public void Archive_locked_shard_is_unavailable_and_live_unchanged()
    {
        Directory.CreateDirectory(_dir);
        Live().Write(Ledger(Entry(1, 1, 2026, 11, 30)));
        var shard = new YzCallAttemptArchiveFileStore(Path.Combine(_dir, "yzcall-attempt-archive-2026-11.json"), _storage);
        using var held = shard.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        var before = File.ReadAllBytes(_livePath);
        Assert.Equal(YzCallAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            YzCallAttemptArchiveCoordinator.Archive(Live(), Resolver(), new DateOnly(2026, 12, 1)));
        Assert.Equal(before, File.ReadAllBytes(_livePath));
    }

    [Fact]
    public void KnownMonthKeys_scans_only_valid_month_shards_with_live_extension()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(_livePath, "{}");
        File.WriteAllText(Path.Combine(_dir, "yzcall-attempt-archive-2026-11.json"), "{}");
        File.WriteAllText(Path.Combine(_dir, "yzcall-attempt-archive-2025-12.json"), "{}");
        File.WriteAllText(Path.Combine(_dir, "yzcall-attempt-archive-2026-13.json"), "{}");
        File.WriteAllText(Path.Combine(_dir, "yzcall-attempt-archive-2026-1.json"), "{}");
        File.WriteAllText(Path.Combine(_dir, "yzcall-attempt-archive-2026-11.txt"), "{}");
        File.WriteAllText(Path.Combine(_dir, "other-archive-2026-10.json"), "{}");
        Assert.Equal(ExpectedKnownMonths, Resolver().KnownMonthKeys());
    }

    [Fact]
    public void Resolver_PathForMonth_matches_live_directory_and_extension()
    {
        var resolver = Resolver();
        Assert.Equal(Path.Combine(_dir, "yzcall-attempt-archive-2026-11.json"), resolver.PathForMonth("2026-11"));
        Assert.Throws<ArgumentException>(() => resolver.ForMonth("2026-13"));
        Assert.Throws<ArgumentException>(() => resolver.PathForMonth("2026-1"));
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
