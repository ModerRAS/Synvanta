using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace MyGardenWorld.Rules.WeeklyRewards;

/// <summary>Strict v1 canonical JSON for the pure weekly-reward claim attempt ledger. It proves structure only.</summary>
public static class WeeklyRewardClaimAttemptCodec
{
    public static string Serialize(WeeklyRewardClaimAttemptLedger? ledger)
    {
        if (!WeeklyRewardClaimAttemptRules.IsValid(ledger)) throw new ArgumentException("Invalid weekly-reward claim attempt ledger.", nameof(ledger));
        var sb = new StringBuilder("{\"version\":1,\"entries\":[");
        var first = true;
        foreach (var entry in ledger!.Entries)
        {
            if (!first) sb.Append(',');
            first = false;
            sb.Append("{\"attemptId\":").Append(entry.AttemptId.ToString(CultureInfo.InvariantCulture))
              .Append(",\"weekKey\":").Append(JsonSerializer.Serialize(entry.WeekKey))
              .Append(",\"family\":").Append(((int)entry.Family).ToString(CultureInfo.InvariantCulture))
              .Append(",\"claimKey\":").Append(JsonSerializer.Serialize(entry.ClaimKey))
              .Append(",\"sentUnixMs\":").Append(entry.SentUnixMs.ToString(CultureInfo.InvariantCulture))
              .Append(",\"phase\":").Append(((int)entry.Phase).ToString(CultureInfo.InvariantCulture))
              .Append(",\"rejection\":").Append(entry.Rejection.ToString(CultureInfo.InvariantCulture)).Append('}');
        }
        return sb.Append("]}").ToString();
    }

    public static bool TryDeserialize(string? json, out WeeklyRewardClaimAttemptLedger? ledger, out string? error)
    {
        ledger = null; error = null;
        if (string.IsNullOrWhiteSpace(json)) { error = "weekly-reward-claim-attempt-json-empty"; return false; }
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow, MaxDepth = 8 }); var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) { error = "weekly-reward-claim-attempt-schema-invalid"; return false; }
            var names = new HashSet<string>(StringComparer.Ordinal); int count = 0, version = 0; var items = new List<JsonElement>();
            foreach (var p in root.EnumerateObject())
            {
                count++; if (!names.Add(p.Name)) { error = "weekly-reward-claim-attempt-schema-invalid"; return false; }
                switch (p.Name)
                {
                    case "version": if (!TryInt(p.Value, out version)) { error = "weekly-reward-claim-attempt-schema-invalid"; return false; } break;
                    case "entries": if (p.Value.ValueKind != JsonValueKind.Array) { error = "weekly-reward-claim-attempt-schema-invalid"; return false; } foreach (var item in p.Value.EnumerateArray()) items.Add(item); break;
                    default: error = "weekly-reward-claim-attempt-schema-invalid"; return false;
                }
            }
            if (count != 2) { error = "weekly-reward-claim-attempt-schema-invalid"; return false; }
            if (version != 1) { error = "weekly-reward-claim-attempt-version-unsupported"; return false; }
            var builder = ImmutableArray.CreateBuilder<WeeklyRewardClaimAttemptEntry>();
            foreach (var item in items)
            {
                if (!TryEntry(item, out var entry)) { error = "weekly-reward-claim-attempt-schema-invalid"; return false; }
                builder.Add(entry!);
            }
            var candidate = new WeeklyRewardClaimAttemptLedger(builder.ToImmutable());
            if (!WeeklyRewardClaimAttemptRules.IsValid(candidate)) { error = "weekly-reward-claim-attempt-state-invalid"; return false; }
            ledger = candidate; return true;
        }
        catch (JsonException) { error = "weekly-reward-claim-attempt-json-invalid"; return false; }
    }

    private static bool TryEntry(JsonElement item, out WeeklyRewardClaimAttemptEntry? entry)
    {
        entry = null;
        if (item.ValueKind != JsonValueKind.Object) return false;
        var names = new HashSet<string>(StringComparer.Ordinal); int count = 0, family = 0, phase = 0, rejection = 0; long attemptId = 0, sentUnixMs = 0; string? weekKey = null, claimKey = null;
        foreach (var p in item.EnumerateObject())
        {
            count++; if (!names.Add(p.Name)) return false;
            switch (p.Name)
            {
                case "attemptId": if (!TryLong(p.Value, out attemptId)) return false; break;
                case "weekKey": if (p.Value.ValueKind != JsonValueKind.String) return false; weekKey = p.Value.GetString(); break;
                case "family": if (!TryInt(p.Value, out family)) return false; break;
                case "claimKey": if (p.Value.ValueKind != JsonValueKind.String) return false; claimKey = p.Value.GetString(); break;
                case "sentUnixMs": if (!TryLong(p.Value, out sentUnixMs)) return false; break;
                case "phase": if (!TryInt(p.Value, out phase)) return false; break;
                case "rejection": if (!TryInt(p.Value, out rejection)) return false; break;
                default: return false;
            }
        }
        if (count != 7 || weekKey is null || claimKey is null) return false;
        entry = new(attemptId, weekKey, (WeeklyRewardClaimFamily)family, claimKey, sentUnixMs, (WeeklyRewardClaimAttemptPhase)phase, rejection);
        return true;
    }

    private static bool TryInt(JsonElement e, out int value) { value = default; return e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out value); }
    private static bool TryLong(JsonElement e, out long value) { value = default; return e.ValueKind == JsonValueKind.Number && e.TryGetInt64(out value); }
}