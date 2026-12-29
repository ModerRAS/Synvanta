using System.Globalization;
using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.FlowerRack;

/// <summary>Resolves the archive store for one yyyy-MM month shard of the flower-rack gold-collect
/// attempt ledger. The shard path keeps the live store's directory and extension and uses
/// stem + "-archive-" + yyyy-MM, so every shard lives next to the live file.</summary>
public interface IFlowerRackGoldCollectAttemptArchiveResolver
{
    IFlowerRackGoldCollectAttemptStore ForMonth(string monthKey);
    IReadOnlyList<string> KnownMonthKeys();
}

public sealed class FlowerRackGoldCollectAttemptArchiveFileResolver : IFlowerRackGoldCollectAttemptArchiveResolver
{
    private readonly string _livePath;
    private readonly IAtomicLedgerStorage _storage;
    private readonly Func<string, IFlowerRackGoldCollectAttemptStore> _storeFactory;

    public FlowerRackGoldCollectAttemptArchiveFileResolver(string livePath, IAtomicLedgerStorage storage, Func<string, IFlowerRackGoldCollectAttemptStore> storeFactory)
    {
        if (string.IsNullOrWhiteSpace(livePath))
            throw new ArgumentException("A nonblank explicit flower-rack gold-collect attempt path is required.", nameof(livePath));
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _storeFactory = storeFactory ?? throw new ArgumentNullException(nameof(storeFactory));
        _livePath = _storage.NormalizePath(livePath);
    }

    public IFlowerRackGoldCollectAttemptStore ForMonth(string monthKey)
    {
        if (!IsValidMonthKey(monthKey))
            throw new ArgumentException("A yyyy-MM month key is required.", nameof(monthKey));
        return _storeFactory(PathForMonth(monthKey));
    }

    public IReadOnlyList<string> KnownMonthKeys()
    {
        var directory = Path.GetDirectoryName(_livePath);
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory)) return Array.Empty<string>();
        var stem = Path.GetFileNameWithoutExtension(_livePath);
        var extension = Path.GetExtension(_livePath);
        var months = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(directory))
        {
            if (!string.Equals(Path.GetExtension(file), extension, StringComparison.Ordinal)) continue;
            var name = Path.GetFileNameWithoutExtension(file);
            var prefix = stem + "-archive-";
            if (!name.StartsWith(prefix, StringComparison.Ordinal)) continue;
            var suffix = name.Substring(prefix.Length);
            if (IsValidMonthKey(suffix)) months.Add(suffix);
        }
        return months.ToArray();
    }

    public string PathForMonth(string monthKey)
    {
        if (!IsValidMonthKey(monthKey))
            throw new ArgumentException("A yyyy-MM month key is required.", nameof(monthKey));
        var directory = Path.GetDirectoryName(_livePath) ?? string.Empty;
        var fileName = Path.GetFileNameWithoutExtension(_livePath) + "-archive-" + monthKey + Path.GetExtension(_livePath);
        return string.IsNullOrEmpty(directory) ? fileName : Path.Combine(directory, fileName);
    }

    public static bool IsValidMonthKey(string? monthKey)
    {
        if (string.IsNullOrWhiteSpace(monthKey) || monthKey.Length != 7) return false;
        return DateTime.TryParseExact(monthKey, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            && parsed.ToString("yyyy-MM", CultureInfo.InvariantCulture) == monthKey;
    }
}
