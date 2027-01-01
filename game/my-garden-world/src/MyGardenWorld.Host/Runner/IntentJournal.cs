using System.Text.Json;
using System.Text.Json.Nodes;

namespace MyGardenWorld.Host;

public enum IntentState
{
    Prepared = 0,
    Sent = 1,
    Unknown = 2,
    Confirmed = 3,
    Rejected = 4,
}

public sealed record WriteIntent(string Id, string ProfileId, string Iface, IntentState State, string? Fingerprint);

/// <summary>Durable write-intent journal. Phase 1 is read-only, so no intents are created by
/// sync; the journal exists so startup recovery can report (and block on) any Unknown intent
/// left by a future write phase, and so run never resends an unknown request.</summary>
public sealed class IntentJournal
{
    private readonly string _path;
    private readonly object _gate = new();

    public IntentJournal(string stateDirectory)
    {
        Directory.CreateDirectory(stateDirectory);
        _path = Path.Combine(stateDirectory, "intents.json");
    }

    public IReadOnlyList<WriteIntent> Load()
    {
        lock (_gate)
        {
            if (!File.Exists(_path)) return Array.Empty<WriteIntent>();
            JsonNode? root;
            try { root = JsonNode.Parse(File.ReadAllText(_path, System.Text.Encoding.UTF8)); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
            { throw new InvalidDataException($"Intent journal '{_path}' cannot be read.", exception); }
            if (root is not JsonArray array) throw new InvalidDataException("Intent journal root must be an array.");
            var intents = new List<WriteIntent>();
            foreach (var node in array)
            {
                if (node is not JsonObject obj
                    || obj["id"] is not JsonValue idValue || !idValue.TryGetValue<string>(out var id)
                    || obj["profileId"] is not JsonValue profileValue || !profileValue.TryGetValue<string>(out var profileId)
                    || obj["iface"] is not JsonValue ifaceValue || !ifaceValue.TryGetValue<string>(out var iface)
                    || obj["state"] is not JsonValue stateValue || !stateValue.TryGetValue<string>(out var stateText)
                    || !Enum.TryParse(stateText, ignoreCase: false, out IntentState state))
                    throw new InvalidDataException("Intent journal entry is malformed.");
                string? fingerprint = obj["fingerprint"] is JsonValue fp && fp.TryGetValue<string>(out var fpText) ? fpText : null;
                intents.Add(new WriteIntent(id, profileId, iface, state, fingerprint));
            }
            return intents;
        }
    }

    public int CountUnknown(string profileId)
    {
        var count = 0;
        foreach (var intent in Load())
            if (intent.ProfileId == profileId && intent.State == IntentState.Unknown) count++;
        return count;
    }

    public void Append(WriteIntent intent)
    {
        ArgumentNullException.ThrowIfNull(intent);
        lock (_gate)
        {
            var current = Load().ToList();
            current.Add(intent);
            WriteAll(current);
        }
    }

    public void UpdateState(string id, IntentState state)
    {
        lock (_gate)
        {
            var current = Load().ToList();
            var index = current.FindIndex(intent => intent.Id == id);
            if (index < 0) throw new KeyNotFoundException($"Intent '{id}' not found.");
            current[index] = current[index] with { State = state };
            WriteAll(current);
        }
    }

    private void WriteAll(List<WriteIntent> intents)
    {
        var array = new JsonArray();
        foreach (var intent in intents)
        {
            var obj = new JsonObject
            {
                ["id"] = intent.Id,
                ["profileId"] = intent.ProfileId,
                ["iface"] = intent.Iface,
                ["state"] = intent.State.ToString(),
            };
            if (intent.Fingerprint is not null) obj["fingerprint"] = intent.Fingerprint;
            array.Add(obj);
        }
        var tempPath = _path + ".tmp";
        File.WriteAllText(tempPath, array.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), System.Text.Encoding.UTF8);
        File.Move(tempPath, _path, overwrite: true);
    }
}
