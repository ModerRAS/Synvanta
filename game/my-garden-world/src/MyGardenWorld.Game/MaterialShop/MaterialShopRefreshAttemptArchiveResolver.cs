using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.MaterialShop;

namespace MyGardenWorld.Game.MaterialShop;

/// <summary>Resolves the archive store for one yyyy-MM month shard of the material-shop refresh
/// attempt ledger. The shard path keeps the live store's directory and extension and uses
/// stem + "-archive-" + yyyy-MM, so every shard lives next to the live file.</summary>
public interface IMaterialShopRefreshAttemptArchiveResolver
{
    IMaterialShopRefreshAttemptStore ForMonth(string monthKey);
    IReadOnlyList<string> KnownMonthKeys();
    string PathForMonth(string monthKey);
}

public sealed class MaterialShopRefreshAttemptArchiveFileResolver : IMaterialShopRefreshAttemptArchiveResolver
{
    private readonly string _livePath;
    private readonly IAtomicLedgerStorage _storage;
    private readonly Func<string, IMaterialShopRefreshAttemptStore> _storeFactory;

    public MaterialShopRefreshAttemptArchiveFileResolver(string livePath, IAtomicLedgerStorage storage, Func<string, IMaterialShopRefreshAttemptStore> storeFactory)
    {
        if (string.IsNullOrWhiteSpace(livePath))
            throw new ArgumentException("A nonblank explicit material-shop refresh attempt path is required.", nameof(livePath));
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _storeFactory = storeFactory ?? throw new ArgumentNullException(nameof(storeFactory));
        _livePath = _storage.NormalizePath(livePath);
    }

    public IMaterialShopRefreshAttemptStore ForMonth(string monthKey)
    {
        if (!MaterialShopRefreshAttemptRules.IsValidMonthKey(monthKey))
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
            if (MaterialShopRefreshAttemptRules.IsValidMonthKey(suffix)) months.Add(suffix);
        }
        return months.ToArray();
    }

    public string PathForMonth(string monthKey)
    {
        if (!MaterialShopRefreshAttemptRules.IsValidMonthKey(monthKey))
            throw new ArgumentException("A yyyy-MM month key is required.", nameof(monthKey));
        var directory = Path.GetDirectoryName(_livePath) ?? string.Empty;
        var fileName = Path.GetFileNameWithoutExtension(_livePath) + "-archive-" + monthKey + Path.GetExtension(_livePath);
        return string.IsNullOrEmpty(directory) ? fileName : Path.Combine(directory, fileName);
    }
}