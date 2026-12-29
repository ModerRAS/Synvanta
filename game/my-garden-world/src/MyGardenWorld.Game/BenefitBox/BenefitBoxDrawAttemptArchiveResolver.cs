using System.Globalization;
using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.BenefitBox;

/// <summary>Resolves the archive store for one yyyy-MM month shard of the benefit-box draw
/// attempt ledger. The base archive path keeps its directory and gains a -yyyy-MM suffix before
/// the extension, so every shard lives next to the base archive file.</summary>
public interface IBenefitBoxDrawAttemptArchiveResolver
{
    IBenefitBoxDrawAttemptStore ForMonth(string monthKey);
    IReadOnlyList<string> KnownMonthKeys();
}

public sealed class BenefitBoxDrawAttemptArchiveFileResolver : IBenefitBoxDrawAttemptArchiveResolver
{
    private readonly string _baseArchivePath;
    private readonly IAtomicLedgerStorage _storage;
    private readonly Func<string, IBenefitBoxDrawAttemptStore> _storeFactory;

    public BenefitBoxDrawAttemptArchiveFileResolver(string baseArchivePath, IAtomicLedgerStorage storage, Func<string, IBenefitBoxDrawAttemptStore> storeFactory)
    {
        if (string.IsNullOrWhiteSpace(baseArchivePath))
            throw new ArgumentException("A nonblank explicit benefit-box draw attempt archive path is required.", nameof(baseArchivePath));
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _storeFactory = storeFactory ?? throw new ArgumentNullException(nameof(storeFactory));
        _baseArchivePath = _storage.NormalizePath(baseArchivePath);
    }

    public IBenefitBoxDrawAttemptStore ForMonth(string monthKey)
    {
        if (!IsValidMonthKey(monthKey))
            throw new ArgumentException("A yyyy-MM month key is required.", nameof(monthKey));
        return _storeFactory(PathForMonth(monthKey));
    }

    public IReadOnlyList<string> KnownMonthKeys()
    {
        var directory = Path.GetDirectoryName(_baseArchivePath);
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory)) return Array.Empty<string>();
        var stem = Path.GetFileNameWithoutExtension(_baseArchivePath);
        var extension = Path.GetExtension(_baseArchivePath);
        var months = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(directory, stem + "-" + "*." + extension.TrimStart('.')))
        {
            var name = Path.GetFileNameWithoutExtension(file);
            var suffix = name[(stem.Length + 1)..];
            if (IsValidMonthKey(suffix)) months.Add(suffix);
        }
        return months.ToArray();
    }

    public string PathForMonth(string monthKey)
    {
        if (!IsValidMonthKey(monthKey))
            throw new ArgumentException("A yyyy-MM month key is required.", nameof(monthKey));
        var directory = Path.GetDirectoryName(_baseArchivePath) ?? string.Empty;
        var fileName = Path.GetFileNameWithoutExtension(_baseArchivePath) + "-" + monthKey + Path.GetExtension(_baseArchivePath);
        return string.IsNullOrEmpty(directory) ? fileName : Path.Combine(directory, fileName);
    }

    public static bool IsValidMonthKey(string? monthKey)
    {
        if (string.IsNullOrWhiteSpace(monthKey) || monthKey.Length != 7) return false;
        return DateTime.TryParseExact(monthKey, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            && parsed.ToString("yyyy-MM", CultureInfo.InvariantCulture) == monthKey;
    }
}
