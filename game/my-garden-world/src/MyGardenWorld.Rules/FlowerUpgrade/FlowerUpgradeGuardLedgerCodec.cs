using System.Text.Json;

namespace MyGardenWorld.Rules.FlowerUpgrade;

/// <summary>Strict JSON representation of the in-memory ledger state. Performs no file or database I/O itself.</summary>
public static class FlowerUpgradeGuardLedgerCodec
{
    public const int Version = 1;

    public static string Serialize(FlowerUpgradeGuardLedgerState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!FlowerUpgradeGuardLedgerRules.IsValidState(state)) throw new ArgumentException("Invalid flower-upgrade ledger state.", nameof(state));
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject(); writer.WriteNumber("version", Version); writer.WriteString("dayKey", state.DayKey);
            writer.WriteNumber("attemptsToday", state.AttemptsToday); writer.WriteNumber("goldSpentToday", state.GoldSpentToday);
            if (state.Pending is null) writer.WriteNull("pending");
            else
            {
                writer.WriteStartObject("pending"); writer.WriteNumber("flowerId", state.Pending.FlowerId); writer.WriteNumber("level", state.Pending.Level);
                writer.WriteNumber("goldCost", state.Pending.GoldCost); writer.WriteNumber("eliteItemId", state.Pending.EliteItemId); writer.WriteNumber("eliteCost", state.Pending.EliteCost);
                writer.WriteString("phase", PhaseText(state.Pending.Phase)); writer.WriteEndObject();
            }
            writer.WriteEndObject();
        }
        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }

    public static bool TryDeserialize(string? json, out FlowerUpgradeGuardLedgerState? state, out string? error)
    {
        state = null; error = null;
        if (string.IsNullOrWhiteSpace(json)) { error = "flower-upgrade-ledger-json-empty"; return false; }
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow, MaxDepth = 8 });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Count() != 5) return Fail(out error);
            if (!root.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var versionNumber)) return Fail(out error);
            if (versionNumber != Version) { error = "flower-upgrade-ledger-version-invalid"; return false; }
            if (!root.TryGetProperty("dayKey", out var dayNode) || dayNode.ValueKind != JsonValueKind.String) return Fail(out error);
            if (!root.TryGetProperty("attemptsToday", out var attemptsNode) || attemptsNode.ValueKind != JsonValueKind.Number || !attemptsNode.TryGetInt32(out var attempts)) return Fail(out error);
            if (!root.TryGetProperty("goldSpentToday", out var goldNode) || goldNode.ValueKind != JsonValueKind.Number || !goldNode.TryGetInt64(out var goldSpent)) return Fail(out error);
            if (!root.TryGetProperty("pending", out var pendingNode)) return Fail(out error);
            FlowerUpgradeLedgerPending? pending = null;
            if (pendingNode.ValueKind != JsonValueKind.Null)
            {
                if (pendingNode.ValueKind != JsonValueKind.Object || pendingNode.EnumerateObject().Count() != 6) return Fail(out error);
                if (!TryPositive(pendingNode, "flowerId", out var flowerId) || !pendingNode.TryGetProperty("level", out var levelNode)
                    || levelNode.ValueKind != JsonValueKind.Number || !levelNode.TryGetInt32(out var level) || level < 1
                    || !TryPositive(pendingNode, "goldCost", out var goldCost) || !TryPositive(pendingNode, "eliteItemId", out var eliteItemId)
                    || !TryPositive(pendingNode, "eliteCost", out var eliteCost)
                    || !pendingNode.TryGetProperty("phase", out var phaseNode) || phaseNode.ValueKind != JsonValueKind.String
                    || !TryPhase(phaseNode.GetString(), out var phase)) return Fail(out error);
                pending = new(flowerId, level, goldCost, eliteItemId, eliteCost, phase);
            }
            var candidate = new FlowerUpgradeGuardLedgerState(dayNode.GetString()!, attempts, goldSpent, pending);
            if (!FlowerUpgradeGuardLedgerRules.IsValidState(candidate)) return Fail(out error);
            state = candidate; return true;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException) { return Fail(out error); }
    }

    private static bool TryPositive(JsonElement parent, string name, out long value)
    {
        value = 0;
        return parent.TryGetProperty(name, out var node) && node.ValueKind == JsonValueKind.Number && node.TryGetInt64(out value) && value > 0;
    }
    private static string PhaseText(FlowerUpgradeLedgerPhase phase) => phase switch
    { FlowerUpgradeLedgerPhase.Pending => "pending", FlowerUpgradeLedgerPhase.InFlight => "inFlight", FlowerUpgradeLedgerPhase.Confirmed => "confirmed",
      FlowerUpgradeLedgerPhase.Failed => "failed", FlowerUpgradeLedgerPhase.Unknown => "unknown", _ => throw new ArgumentOutOfRangeException(nameof(phase)) };
    private static bool TryPhase(string? text, out FlowerUpgradeLedgerPhase phase)
    {
        phase = 0;
        switch (text)
        {
            case "pending": phase = FlowerUpgradeLedgerPhase.Pending; return true; case "inFlight": phase = FlowerUpgradeLedgerPhase.InFlight; return true;
            case "confirmed": phase = FlowerUpgradeLedgerPhase.Confirmed; return true; case "failed": phase = FlowerUpgradeLedgerPhase.Failed; return true;
            case "unknown": phase = FlowerUpgradeLedgerPhase.Unknown; return true; default: return false;
        }
    }
    private static bool Fail(out string? error) { error = "flower-upgrade-ledger-json-invalid"; return false; }
}
