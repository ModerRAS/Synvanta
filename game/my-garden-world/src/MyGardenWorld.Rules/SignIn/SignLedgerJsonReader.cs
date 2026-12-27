using System.Globalization;
using System.Text.Json;

namespace MyGardenWorld.Rules.SignIn;

/// <summary>
/// Reads the sign ledger out of a decoded sync snapshot without performing any I/O or time lookup.
/// It accepts the historical sync locations but treats malformed or missing fields as unknown instead of zero.
/// This reader never executes script and never invents a daily state from a missing timestamp.
/// </summary>
public static class SignLedgerJsonReader
{
    private static readonly string[][] SyncPaths =
    [
        ["$usrTot", "sign"],
        ["usrTot", "sign"],
        ["$usrTot", "usr", "sign"],
        ["usrTot", "usr", "sign"],
    ];

    /// <summary>Locates and reads the sign ledger in the historical sync envelope shapes. Returns null when unusable.</summary>
    public static SignLedgerSnapshot? ReadFromSync(JsonElement sync)
    {
        if (sync.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        foreach (var path in SyncPaths)
        {
            if (TryTraverse(sync, path, out var ledgerElement) && ledgerElement.ValueKind == JsonValueKind.Object)
            {
                return ReadLedger(ledgerElement);
            }
        }

        return null;
    }

    /// <summary>Reads a ledger object directly. Missing lTime produces a known ledger with unknown last-sign state, which fail-closes later.</summary>
    public static SignLedgerSnapshot? ReadLedger(JsonElement ledger)
    {
        if (ledger.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (!ledger.TryGetProperty("doneCount", out var doneCountElement)
            || !TryReadNonNegativeInt64(doneCountElement, out var doneCount))
        {
            return null;
        }

        if (!ledger.TryGetProperty("patches", out var patchesElement)
            || patchesElement.ValueKind != JsonValueKind.Array
            || patchesElement.GetArrayLength() > int.MaxValue)
        {
            return null;
        }

        IReadOnlySet<int>? claimedGrades = null;
        if (ledger.TryGetProperty("gradeRecord", out var gradeRecordElement)
            && gradeRecordElement.ValueKind == JsonValueKind.Array)
        {
            var indexes = new HashSet<int>();
            var valid = true;
            foreach (var item in gradeRecordElement.EnumerateArray())
            {
                if (!TryReadNonNegativeInt32(item, out var index))
                {
                    valid = false;
                    break;
                }

                indexes.Add(index);
            }

            if (valid)
            {
                claimedGrades = indexes;
            }
        }

        SignLastSignTime? lastSign = null;
        if (ledger.TryGetProperty("lTime", out var lastSignElement) && !IsMissing(lastSignElement))
        {
            if (!TryReadLastSignUnixMilliseconds(lastSignElement, out var milliseconds))
            {
                return null;
            }

            lastSign = new SignLastSignTime.SignedAt(milliseconds);
        }

        return new SignLedgerSnapshot(checked(doneCount), patchesElement.GetArrayLength(), lastSign, claimedGrades);
    }

    private static bool TryTraverse(JsonElement root, string[] path, out JsonElement value)
    {
        var cursor = root;
        foreach (var segment in path)
        {
            if (cursor.ValueKind != JsonValueKind.Object || !cursor.TryGetProperty(segment, out cursor))
            {
                value = default;
                return false;
            }
        }

        value = cursor;
        return true;
    }

    private static bool IsMissing(JsonElement element) =>
        element.ValueKind == JsonValueKind.Null
        || (element.ValueKind == JsonValueKind.String && string.IsNullOrEmpty(element.GetString()));

    private static bool TryReadNonNegativeInt64(JsonElement element, out long value)
    {
        if (element.ValueKind == JsonValueKind.Number && element.TryGetInt64(out value) && value >= 0)
        {
            return true;
        }

        if (element.ValueKind == JsonValueKind.String
            && long.TryParse(element.GetString(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value)
            && value >= 0)
        {
            return true;
        }

        value = 0;
        return false;
    }

    private static bool TryReadNonNegativeInt32(JsonElement element, out int value)
    {
        value = 0;
        return TryReadNonNegativeInt64(element, out var wide) && wide <= int.MaxValue && (value = (int)wide) >= 0;
    }

    private static bool TryReadLastSignUnixMilliseconds(JsonElement element, out long milliseconds)
    {
        milliseconds = 0;
        if (element.ValueKind == JsonValueKind.Number)
        {
            if (!element.TryGetInt64(out var raw) || raw < 0)
            {
                return false;
            }

            // Legacy sync emitted seconds below this threshold and milliseconds otherwise.
            milliseconds = raw < 1_000_000_000_000 ? raw * 1000 : raw;
            return true;
        }

        if (element.ValueKind == JsonValueKind.String
            && DateTimeOffset.TryParse(
                element.GetString(),
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var parsed))
        {
            var raw = parsed.ToUnixTimeMilliseconds();
            if (raw >= 0)
            {
                milliseconds = raw;
                return true;
            }
        }

        return false;
    }
}
