using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.VideoRewards;

namespace MyGardenWorld.Game.VideoRewards;

public interface IVideoRewardAttemptArchiveResolver
{
    IVideoRewardAttemptStore ForMonth(string monthKey);
    IReadOnlyList<string> KnownMonthKeys();
    string PathForMonth(string monthKey);
}

public sealed class VideoRewardAttemptArchiveFileResolver : IVideoRewardAttemptArchiveResolver
{
    private readonly string _liveFullPath;
    private readonly IAtomicLedgerStorage _storage;
    private readonly Func<string, IAtomicLedgerStorage, IVideoRewardAttemptStore> _factory;

    public VideoRewardAttemptArchiveFileResolver(string livePath, IAtomicLedgerStorage storage, Func<string, IAtomicLedgerStorage, IVideoRewardAttemptStore> factory)
    {
        if (string.IsNullOrWhiteSpace(livePath)) throw new ArgumentException("A nonblank video-reward attempt store path is required.", nameof(livePath));
        _liveFullPath = Path.GetFullPath(livePath);
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _factory = factory ?? throw new ArgumentNullException(nameof(factory));
    }

    public string PathForMonth(string monthKey)
    {
        if (!VideoRewardAttemptRules.IsValidMonthKey(monthKey)) throw new ArgumentException("A canonical yyyy-MM month key is required.", nameof(monthKey));
        var directory = Path.GetDirectoryName(_liveFullPath) ?? string.Empty;
        var fileName = Path.GetFileNameWithoutExtension(_liveFullPath) + "-archive-" + monthKey + Path.GetExtension(_liveFullPath);
        return string.IsNullOrEmpty(directory) ? fileName : Path.Combine(directory, fileName);
    }

    public IVideoRewardAttemptStore ForMonth(string monthKey) => _factory(PathForMonth(monthKey), _storage);

    public IReadOnlyList<string> KnownMonthKeys()
    {
        var directory = Path.GetDirectoryName(_liveFullPath);
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory)) return Array.Empty<string>();
        var stem = Path.GetFileNameWithoutExtension(_liveFullPath);
        var prefix = stem + "-archive-";
        var extension = Path.GetExtension(_liveFullPath);
        var months = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(directory))
        {
            var name = Path.GetFileName(file);
            if (!name.StartsWith(prefix, StringComparison.Ordinal) || !name.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) continue;
            var monthKey = name[prefix.Length..^extension.Length];
            if (VideoRewardAttemptRules.IsValidMonthKey(monthKey)) months.Add(monthKey);
        }
        return months.ToArray();
    }
}
