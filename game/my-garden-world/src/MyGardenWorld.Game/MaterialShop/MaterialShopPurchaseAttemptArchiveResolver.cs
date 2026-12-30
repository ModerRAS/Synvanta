using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.MaterialShop;

namespace MyGardenWorld.Game.MaterialShop;

/// <summary>Resolves the archive store for one yyyy-MM month shard of the material-shop purchase
/// attempt ledger. The shard path keeps the live store's directory and extension and uses
/// stem + "-archive-" + yyyy-MM, so every shard lives next to the live file.</summary>
public interface IMaterialShopPurchaseAttemptArchiveResolver
{
    IMaterialShopPurchaseAttemptStore ForMonth(string monthKey);
    IReadOnlyList<string> KnownMonthKeys();
}

public sealed class MaterialShopPurchaseAttemptArchiveFileResolver : IMaterialShopPurchaseAttemptArchiveResolver
{
    private readonly string _livePath;
    private readonly IAtomicLedgerStorage _storage;
    private readonly Func<string, IMaterialShopPurchaseAttemptStore> _storeFactory;

    public MaterialShopPurchaseAttemptArchiveFileResolver(string livePath, IAtomicLedgerStorage storage, Func<string, IMaterialShopPurchaseAttemptStore> storeFactory)
    {
        if (string.IsNullOrWhiteSpace(livePath))
            throw new ArgumentException("A nonblank explicit material-shop purchase attempt path is required.", nameof(livePath));
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _storeFactory = storeFactory ?? throw new ArgumentNullException(nameof(storeFactory));
        _livePath = _storage.NormalizePath(livePath);
    }

    public IMaterialShopPurchaseAttemptStore ForMonth(string monthKey)
    {
        if (!MaterialShopPurchaseAttemptRules.IsValidMonthKey(monthKey))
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
            if (MaterialShopPurchaseAttemptRules.IsValidMonthKey(suffix)) months.Add(suffix);
        }
        return months.ToArray();
    }

    public string PathForMonth(string monthKey)
    {
        if (!MaterialShopPurchaseAttemptRules.IsValidMonthKey(monthKey))
            throw new ArgumentException("A yyyy-MM month key is required.", nameof(monthKey));
        var directory = Path.GetDirectoryName(_livePath) ?? string.Empty;
        var fileName = Path.GetFileNameWithoutExtension(_livePath) + "-archive-" + monthKey + Path.GetExtension(_livePath);
        return string.IsNullOrEmpty(directory) ? fileName : Path.Combine(directory, fileName);
    }
}
