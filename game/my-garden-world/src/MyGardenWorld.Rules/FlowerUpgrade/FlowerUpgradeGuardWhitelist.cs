using System.Globalization;

namespace MyGardenWorld.Rules.FlowerUpgrade;

/// <summary>Explicit comma-separated positive flower IDs. Null/blank is a valid empty deny-all allowlist.</summary>
public sealed record FlowerUpgradeGuardWhitelist(bool IsValid, IReadOnlyList<long> FlowerIds, string? Error)
{
    public bool Contains(long flowerId) => IsValid && FlowerIds.Contains(flowerId);
}

public static class FlowerUpgradeGuardWhitelistParser
{
    public static FlowerUpgradeGuardWhitelist Parse(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return new(true, Array.Empty<long>(), null);
        var ids = new List<long>();
        var seen = new HashSet<long>();
        foreach (var part in raw.Split(','))
        {
            var token = part.Trim();
            if (token.Length == 0 || token[0] == '0' || token.Any(static c => c < '0' || c > '9')
                || !long.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                || id <= 0)
                return Invalid();
            if (seen.Add(id)) ids.Add(id);
        }
        return new(true, ids.AsReadOnly(), null);
    }

    private static FlowerUpgradeGuardWhitelist Invalid() =>
        new(false, Array.Empty<long>(), "flower-upgrade-whitelist-invalid");
}
