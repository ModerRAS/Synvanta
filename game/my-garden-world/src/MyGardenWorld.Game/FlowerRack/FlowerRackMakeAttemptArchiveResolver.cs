using System.Globalization;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.FlowerRack;

namespace MyGardenWorld.Game.FlowerRack;

public interface IFlowerRackMakeAttemptArchiveResolver
{
    IFlowerRackMakeAttemptStore ForMonth(string monthKey);
    IReadOnlyList<string> KnownMonthKeys();
}

public sealed class FlowerRackMakeAttemptArchiveFileResolver : IFlowerRackMakeAttemptArchiveResolver
{
    private readonly string _baseArchivePath;
    private readonly Func<string, IFlowerRackMakeAttemptStore> _storeFactory;

    public FlowerRackMakeAttemptArchiveFileResolver(string baseArchivePath, IAtomicLedgerStorage storage, Func<string, IFlowerRackMakeAttemptStore> storeFactory)
    {
        if (string.IsNullOrWhiteSpace(baseArchivePath))
            throw new ArgumentException("A nonblank explicit flower-rack make attempt archive path is required.", nameof(baseArchivePath));
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _storeFactory = storeFactory ?? throw new ArgumentNullException(nameof(storeFactory));
        _baseArchivePath = _storage.NormalizePath(baseArchivePath);
    }

    private readonly IAtomicLedgerStorage _storage;

    public IFlowerRackMakeAttemptStore ForMonth(string monthKey)
    {
        if (!FlowerRackMakeAttemptRules.IsValidMonthKey(monthKey))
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
        foreach (var file in Directory.EnumerateFiles(directory, stem + "-archive-*." + extension.TrimStart('.')))
        {
            var name = Path.GetFileNameWithoutExtension(file);
            var prefix = stem + "-archive-";
            if (name.Length <= prefix.Length || !name.StartsWith(prefix, StringComparison.Ordinal)) continue;
            var suffix = name[prefix.Length..];
            if (FlowerRackMakeAttemptRules.IsValidMonthKey(suffix)) months.Add(suffix);
        }
        return months.ToArray();
    }

    public string PathForMonth(string monthKey)
    {
        if (!FlowerRackMakeAttemptRules.IsValidMonthKey(monthKey))
            throw new ArgumentException("A yyyy-MM month key is required.", nameof(monthKey));
        var directory = Path.GetDirectoryName(_baseArchivePath) ?? string.Empty;
        var fileName = Path.GetFileNameWithoutExtension(_baseArchivePath) + "-" + monthKey + Path.GetExtension(_baseArchivePath);
        return string.IsNullOrEmpty(directory) ? fileName : Path.Combine(directory, fileName);
    }
}
