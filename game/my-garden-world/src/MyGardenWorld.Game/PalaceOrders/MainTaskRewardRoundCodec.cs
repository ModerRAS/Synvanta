using System.Text.Json;
using System.Text.Json.Nodes;
using MyGardenWorld.Rules.PalaceOrders;

namespace MyGardenWorld.Game.PalaceOrders;

/// <summary>Strict version-1 canonical JSON codec for one main-task reward round budget state.</summary>
public static class MainTaskRewardRoundCodec
{
    public static string Serialize(MainTaskRewardRoundState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!MainTaskRewardRoundRules.IsValid(state))
            throw new ArgumentException("Invalid main-task reward round state.", nameof(state));
        var obj = new JsonObject
        {
            ["version"] = 1L,
            ["attemptsStarted"] = state.AttemptsStarted,
            ["activeTaskId"] = state.ActiveTaskId is { } taskId ? JsonValue.Create(taskId) : null,
            ["phase"] = (int)state.Phase,
        };
        return obj.ToJsonString();
    }

    public static bool TryDeserialize(string? json, out MainTaskRewardRoundState? state, out string? error)
    {
        state = null; error = null;
        if (string.IsNullOrWhiteSpace(json)) { error = "main-task-round-json-empty"; return false; }
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow, MaxDepth = 8 }); var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) { error = "main-task-round-schema-invalid"; return false; }
            var names = new HashSet<string>(StringComparer.Ordinal); int count = 0, version = 0, attemptsStarted = 0, phase = 0; long? activeTaskId = null;
            foreach (var property in root.EnumerateObject())
            {
                count++;
                if (!names.Add(property.Name)) { error = "main-task-round-schema-invalid"; return false; }
                switch (property.Name)
                {
                    case "version":
                        if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt32(out version))
                        { error = "main-task-round-schema-invalid"; return false; }
                        break;
                    case "attemptsStarted":
                        if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt32(out attemptsStarted))
                        { error = "main-task-round-schema-invalid"; return false; }
                        break;
                    case "activeTaskId":
                        if (property.Value.ValueKind == JsonValueKind.Null) { activeTaskId = null; }
                        else if (property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetInt64(out var taskId)) { activeTaskId = taskId; }
                        else { error = "main-task-round-schema-invalid"; return false; }
                        break;
                    case "phase":
                        if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt32(out phase))
                        { error = "main-task-round-schema-invalid"; return false; }
                        break;
                    default: error = "main-task-round-schema-invalid"; return false;
                }
            }
            if (count != 4) { error = "main-task-round-schema-invalid"; return false; }
            if (version != 1) { error = "main-task-round-version-unsupported"; return false; }
            var candidate = new MainTaskRewardRoundState(attemptsStarted, activeTaskId, (MainTaskRewardRoundPhase)phase);
            if (!MainTaskRewardRoundRules.IsValid(candidate)) { error = "main-task-round-state-invalid"; return false; }
            state = candidate;
            return true;
        }
        catch (JsonException) { error = "main-task-round-json-invalid"; return false; }
    }
}