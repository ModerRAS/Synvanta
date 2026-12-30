using System.Text;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.WeeklyRewards;

namespace MyGardenWorld.Game.WeeklyRewards;

/// <summary>Resolves the archive store for one opaque week-key shard of the weekly-reward claim
/// attempt ledger. The shard path keeps the live store's directory and extension and uses
/// stem + "-archive-" + the lowercase hex encoding of the UTF-8 bytes of the week key, so
/// keys differing only by case, reserved names or separators never collide. The raw week key
/// is never placed in a file name.</summary>
public interface IWeeklyRewardClaimAttemptArchiveResolver
{
    IWeeklyRewardClaimAttemptStore ForPeriod(string periodKey);
    IReadOnlyList<string> KnownPeriodKeys();
    string PathForPeriod(string periodKey);
}

public sealed class WeeklyRewardClaimAttemptArchiveFileResolver : IWeeklyRewardClaimAttemptArchiveResolver
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly string _livePath;
    private readonly IAtomicLedgerStorage _storage;
    private readonly Func<string, IWeeklyRewardClaimAttemptStore> _storeFactory;

    public WeeklyRewardClaimAttemptArchiveFileResolver(string livePath, IAtomicLedgerStorage storage, Func<string, IWeeklyRewardClaimAttemptStore> storeFactory)
    {
        if (string.IsNullOrWhiteSpace(livePath))
            throw new ArgumentException("A nonblank explicit weekly-reward claim attempt path is required.", nameof(livePath));
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _storeFactory = storeFactory ?? throw new ArgumentNullException(nameof(storeFactory));
        _livePath = _storage.NormalizePath(livePath);
    }

    public IWeeklyRewardClaimAttemptStore ForPeriod(string periodKey)
    {
        if (!WeeklyRewardClaimAttemptRules.IsValidPeriodKey(periodKey))
            throw new ArgumentException("A 1..64 UTF-8 byte period key is required.", nameof(periodKey));
        return _storeFactory(PathForPeriod(periodKey));
    }

    public IReadOnlyList<string> KnownPeriodKeys()
    {
        var directory = Path.GetDirectoryName(_livePath);
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory)) return Array.Empty<string>();
        var stem = Path.GetFileNameWithoutExtension(_livePath);
        var extension = Path.GetExtension(_livePath);
        var prefix = stem + "-archive-";
        var periodKeys = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(directory))
        {
            if (!string.Equals(Path.GetExtension(file), extension, StringComparison.Ordinal)) continue;
            var name = Path.GetFileNameWithoutExtension(file);
            if (!name.StartsWith(prefix, StringComparison.Ordinal)) continue;
            var suffix = name.Substring(prefix.Length);
            if (!TryDecodePeriodKey(suffix, out var periodKey))
                throw new IOException($"Undecodable archive shard file name '{file}'.");
            periodKeys.Add(periodKey);
        }
        return periodKeys.ToArray();
    }

    public string PathForPeriod(string periodKey)
    {
        if (!WeeklyRewardClaimAttemptRules.IsValidPeriodKey(periodKey))
            throw new ArgumentException("A 1..64 UTF-8 byte period key is required.", nameof(periodKey));
        var directory = Path.GetDirectoryName(_livePath) ?? string.Empty;
        var fileName = Path.GetFileNameWithoutExtension(_livePath) + "-archive-" + EncodePeriodKey(periodKey) + Path.GetExtension(_livePath);
        return string.IsNullOrEmpty(directory) ? fileName : Path.Combine(directory, fileName);
    }

    public static string EncodePeriodKey(string periodKey)
    {
        if (!WeeklyRewardClaimAttemptRules.IsValidPeriodKey(periodKey))
            throw new ArgumentException("A 1..64 UTF-8 byte period key is required.", nameof(periodKey));
        return Convert.ToHexString(Encoding.UTF8.GetBytes(periodKey)).ToLowerInvariant();
    }

    public static bool TryDecodePeriodKey(string hex, out string periodKey)
    {
        periodKey = string.Empty;
        if (string.IsNullOrEmpty(hex) || (hex.Length & 1) != 0) return false;
        foreach (var c in hex)
            if (c is not (>= '0' and <= '9' or >= 'a' and <= 'f')) return false;
        byte[] bytes;
        try { bytes = Convert.FromHexString(hex); }
        catch (Exception ex) when (ex is FormatException or ArgumentException) { return false; }
        if (bytes.Length < 1 || bytes.Length > 64) return false;
        string decoded;
        try { decoded = StrictUtf8.GetString(bytes); }
        catch (DecoderFallbackException) { return false; }
        if (!WeeklyRewardClaimAttemptRules.IsValidPeriodKey(decoded)) return false;
        if (!string.Equals(EncodePeriodKey(decoded), hex, StringComparison.Ordinal)) return false;
        periodKey = decoded;
        return true;
    }
}