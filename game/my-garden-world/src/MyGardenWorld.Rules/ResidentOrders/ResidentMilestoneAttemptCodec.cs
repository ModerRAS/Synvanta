using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace MyGardenWorld.Rules.ResidentOrders;

/// <summary>Strict v1 canonical JSON for the pure resident milestone attempt ledger. It proves structure only.</summary>
public static class ResidentMilestoneAttemptCodec
{
    public static string Serialize(ResidentMilestoneAttemptLedger? ledger)
    {
        if (!ResidentMilestoneAttemptRules.IsValid(ledger)) throw new ArgumentException("Invalid resident milestone attempt ledger.", nameof(ledger));
        var sb = new StringBuilder("{\"version\":1,\"entries\":[");
        var first = true;
        foreach (var entry in ledger!.Entries)
        {
            if (!first) sb.Append(',');
            first = false;
            sb.Append("{\"attemptId\":").Append(entry.AttemptId.ToString(CultureInfo.InvariantCulture))
              .Append(",\"target\":").Append(entry.Target.ToString(CultureInfo.InvariantCulture))
              .Append(",\"phase\":").Append(((int)entry.Phase).ToString(CultureInfo.InvariantCulture)).Append('}');
        }
        return sb.Append("]}").ToString();
    }

    public static bool TryDeserialize(string? json, out ResidentMilestoneAttemptLedger? ledger, out string? error)
    {
        ledger = null; error = null;
        if (string.IsNullOrWhiteSpace(json)) { error = "resident-milestone-attempt-empty"; return false; }
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) { error = "resident-milestone-attempt-root"; return false; }
            if (!root.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number
                || !version.TryGetInt32(out var v) || v != 1) { error = "resident-milestone-attempt-version"; return false; }
            if (!root.TryGetProperty("entries", out var entries) || entries.ValueKind != JsonValueKind.Array) { error = "resident-milestone-attempt-entries"; return false; }
            var list = new List<ResidentMilestoneAttemptEntry>();
            foreach (var item in entries.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) { error = "resident-milestone-attempt-entry"; return false; }
                if (!item.TryGetProperty("attemptId", out var aid) || aid.ValueKind != JsonValueKind.Number || !aid.TryGetInt64(out var attemptId)) { error = "resident-milestone-attempt-attempt-id"; return false; }
                if (!item.TryGetProperty("target", out var tgt) || tgt.ValueKind != JsonValueKind.Number || !tgt.TryGetInt32(out var target)) { error = "resident-milestone-attempt-target"; return false; }
                if (!item.TryGetProperty("phase", out var ph) || ph.ValueKind != JsonValueKind.Number || !ph.TryGetInt32(out var phase)) { error = "resident-milestone-attempt-phase"; return false; }
                if (phase is < 0 or > 2) { error = "resident-milestone-attempt-phase-range"; return false; }
                list.Add(new(attemptId, target, (ResidentMilestoneAttemptPhase)phase));
            }
            var parsed = new ResidentMilestoneAttemptLedger(list.ToImmutableArray());
            if (!ResidentMilestoneAttemptRules.IsValid(parsed)) { error = "resident-milestone-attempt-invalid"; return false; }
            ledger = parsed; return true;
        }
        catch (JsonException) { error = "resident-milestone-attempt-json"; return false; }
    }
}