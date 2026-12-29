using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.FlowerRack;

namespace MyGardenWorld.Game.FlowerRack;

/// <summary>Resolves the archive store for one yyyy-MM month shard of the flower-rack sell
/// attempt ledger. The shard path keeps the live store's directory and extension and inserts
/// <c>-archive-yyyy-MM</c> before the extension, so every shard lives beside the live ledger.</summary>
public interface IFlowerRackSellAttemptArchiveResolver
{
    IFlowerRackSellAttemptStore ForMonth(string monthKey);
    IReadOnlyList<string> KnownMonthKeys();
}

public sealed class FlowerRackSellAttemptArchiveFileResolver : IFlowerRackSellAttemptArchiveResolver
{
    private readonly string _liveAttemptPath;
    private readonly Func<string, IFlowerRackSellAttemptStore> _storeFactory;

    public FlowerRackSellAttemptArchiveFileResolver(string liveAttemptPath, IAtomicLedgerStorage storage, Func<string, IFlowerRackSellAttemptStore> storeFactory)
    {
        if (string.IsNullOrWhiteSpace(liveAttemptPath))
            throw new ArgumentException("A nonblank explicit flower-rack sell attempt path is required.", nameof(liveAttemptPath));
        _storeFactory = storeFactory ?? throw new ArgumentNullException(nameof(storeFactory));
        _liveAttemptPath = (storage ?? throw new ArgumentNullException(nameof(storage))).NormalizePath(liveAttemptPath);
    }

    /// <summary>Strict canonical <c>yyyy-MM</c> month key, delegating to the pure rules.</summary>
    public static bool IsValidMonthKey(string? monthKey) => FlowerRackSellAttemptRules.IsValidMonthKey(monthKey);

    public IFlowerRackSellAttemptStore ForMonth(string monthKey)
    {
        if (!FlowerRackSellAttemptRules.IsValidMonthKey(monthKey))
            throw new ArgumentException("A yyyy-MM month key is required.", nameof(monthKey));
        return _storeFactory(PathForMonth(monthKey));
    }

    public IReadOnlyList<string> KnownMonthKeys()
    {
        var directory = Path.GetDirectoryName(_liveAttemptPath);
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory)) return Array.Empty<string>();
        var prefix = Path.GetFileNameWithoutExtension(_liveAttemptPath) + "-archive-";
        var extension = Path.GetExtension(_liveAttemptPath);
        var months = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(directory))
        {
            var name = Path.GetFileName(file);
            if (!name.StartsWith(prefix, StringComparison.Ordinal) || !string.Equals(Path.GetExtension(name), extension, StringComparison.Ordinal)) continue;
            var suffix = name[prefix.Length..];
            if (extension.Length > 0) suffix = suffix[..^extension.Length];
            if (FlowerRackSellAttemptRules.IsValidMonthKey(suffix)) months.Add(suffix);
        }
        return months.ToArray();
    }

    public string PathForMonth(string monthKey)
    {
        if (!FlowerRackSellAttemptRules.IsValidMonthKey(monthKey))
            throw new ArgumentException("A yyyy-MM month key is required.", nameof(monthKey));
        var directory = Path.GetDirectoryName(_liveAttemptPath) ?? string.Empty;
        var fileName = Path.GetFileNameWithoutExtension(_liveAttemptPath) + "-archive-" + monthKey + Path.GetExtension(_liveAttemptPath);
        return string.IsNullOrEmpty(directory) ? fileName : Path.Combine(directory, fileName);
    }
}