using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace MyGardenWorld.Rules.PalaceOrders;

/// <summary>Strict v1 codec for the pure per-task round attempt ledger. Valid shape is not receipt evidence.</summary>
public static class MainTaskRewardAttemptCodec
{
    public static string Serialize(MainTaskRewardAttemptLedgerState? state)
    {
        if (!MainTaskRewardAttemptRules.IsValid(state)) throw new ArgumentException("Invalid main-task attempt ledger.", nameof(state));
        var builder = new StringBuilder(); builder.Append("{\"version\":1,\"entries\":[");
        for (int i = 0; i < state!.Entries.Length; i++)
        {
            if (i > 0) builder.Append(',');
            var e = state.Entries[i];
            builder.Append(CultureInfo.InvariantCulture, $"{{\"taskId\":{e.TaskId},\"phase\":{(int)e.Phase}}}");
        }
        return builder.Append("]}").ToString();
    }

    public static bool TryDeserialize(string? json, out MainTaskRewardAttemptLedgerState? state, out string? error)
    {
        state = null; error = null;
        if (string.IsNullOrWhiteSpace(json)) { error = "main-task-attempt-json-empty"; return false; }
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow, MaxDepth = 8 }); var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) { error = "main-task-attempt-schema-invalid"; return false; }
            var names = new HashSet<string>(StringComparer.Ordinal); int count = 0, version = 0; JsonElement entries = default;
            foreach (var p in root.EnumerateObject())
            {
                count++; if (!names.Add(p.Name)) return Schema(out error);
                switch (p.Name)
                {
                    case "version": if (!TryInt(p.Value, out version)) return Schema(out error); break;
                    case "entries": entries = p.Value; break;
                    default: return Schema(out error);
                }
            }
            if (count != 2 || entries.ValueKind != JsonValueKind.Array) return Schema(out error);
            if (version != 1) { error = "main-task-attempt-version-unsupported"; return false; }
            if (entries.GetArrayLength() > MainTaskRewardRoundRules.DefaultMaxClaimsPerRound) { error = "main-task-attempt-state-invalid"; return false; }
            var parsed = ImmutableArray.CreateBuilder<MainTaskAttemptEntry>();
            foreach (var item in entries.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) return Schema(out error);
                var itemNames = new HashSet<string>(StringComparer.Ordinal); int itemCount = 0; long? id = null; int? phase = null;
                foreach (var p in item.EnumerateObject())
                {
                    itemCount++; if (!itemNames.Add(p.Name)) return Schema(out error);
                    switch (p.Name)
                    {
                        case "taskId": if (!TryLong(p.Value, out id)) return Schema(out error); break;
                        case "phase": if (!TryInt(p.Value, out var ph)) return Schema(out error); phase = ph; break;
                        default: return Schema(out error);
                    }
                }
                if (itemCount != 2 || id is null || phase is null) return Schema(out error);
                parsed.Add(new(id.Value, (MainTaskAttemptPhase)phase.Value));
            }
            var candidate = new MainTaskRewardAttemptLedgerState(parsed.ToImmutable());
            if (!MainTaskRewardAttemptRules.IsValid(candidate)) { error = "main-task-attempt-state-invalid"; return false; }
            state = candidate; return true;
        }
        catch (JsonException) { error = "main-task-attempt-json-invalid"; return false; }
    }

    private static bool Schema(out string? error) { error = "main-task-attempt-schema-invalid"; return false; }
    private static bool TryInt(JsonElement e, out int value) { value = default; return e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out value); }
    private static bool TryLong(JsonElement e, out long? value) { value = null; if (e.ValueKind == JsonValueKind.Number && e.TryGetInt64(out var parsed)) { value = parsed; return true; } return false; }
}
