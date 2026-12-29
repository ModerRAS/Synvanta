using System.Text.Json;
using System.Text.Json.Nodes;

namespace MyGardenWorld.Rules.ShareRewards;

/// <summary>Pure strict string codec for share attempt ledger states. It performs no file, database, clock, or dispatch work.</summary>
public static class ShareRewardAttemptCodec
{
    public static string Serialize(ShareRewardAttemptLedger state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!ShareRewardAttemptRules.IsValid(state)) throw new ArgumentException("Invalid share attempt ledger state.", nameof(state));
        var consumed = new JsonArray();
        foreach (var id in state.ConsumedTargetIds) consumed.Add(id);
        var value = new JsonObject
        {
            ["version"] = 1,
            ["kind"] = KindName(state.Kind),
            ["dayKey"] = state.DayKey,
            ["attemptsToday"] = state.AttemptsToday,
            ["consumedTargetIds"] = consumed,
            ["pendingTargetId"] = state.PendingTargetId is { } pending ? JsonValue.Create(pending) : null,
            ["pendingPhase"] = PhaseName(state.PendingPhase),
        };
        return value.ToJsonString();
    }

    public static bool TryDeserialize(string? json, out ShareRewardAttemptLedger? state, out string? error)
    {
        state = null; error = null;
        if (string.IsNullOrWhiteSpace(json)) { error = "share-attempt-json-empty"; return false; }
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow, MaxDepth = 8 });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return Fail(out error, "share-attempt-json-invalid");
            var fields = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var property in root.EnumerateObject())
                if (!fields.TryAdd(property.Name, property.Value)) return Fail(out error, "share-attempt-json-invalid");
            if (_required.Any(name => !fields.ContainsKey(name)) || fields.Any(pair => !_required.Contains(pair.Key)))
                return Fail(out error, "share-attempt-json-invalid");
            if (fields["version"].ValueKind != JsonValueKind.Number || !fields["version"].TryGetInt32(out var version) || version != 1)
                return Fail(out error, "share-attempt-version-invalid");
            if (!TryKind(fields["kind"], out var kind) || fields["dayKey"].ValueKind != JsonValueKind.String
                || fields["attemptsToday"].ValueKind != JsonValueKind.Number || !fields["attemptsToday"].TryGetInt32(out var attempts)) return Fail(out error, "share-attempt-json-invalid");
            if (fields["consumedTargetIds"].ValueKind != JsonValueKind.Array) return Fail(out error, "share-attempt-json-invalid");
            var consumed = new List<long>();
            foreach (var item in fields["consumedTargetIds"].EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Number || !item.TryGetInt64(out var id)) return Fail(out error, "share-attempt-json-invalid");
                consumed.Add(id);
            }
            long? pending = null;
            if (fields["pendingTargetId"].ValueKind != JsonValueKind.Null)
            {
                if (fields["pendingTargetId"].ValueKind != JsonValueKind.Number || !fields["pendingTargetId"].TryGetInt64(out var pendingId)) return Fail(out error, "share-attempt-json-invalid");
                pending = pendingId;
            }
            if (!TryPhase(fields["pendingPhase"], out var phase)) return Fail(out error, "share-attempt-json-invalid");
            var candidate = new ShareRewardAttemptLedger(kind, fields["dayKey"].GetString()!, attempts, consumed, pending, phase);
            if (!ShareRewardAttemptRules.IsValid(candidate)) return Fail(out error, "share-attempt-json-invalid");
            state = candidate; return true;
        }
        catch (JsonException) { return Fail(out error, "share-attempt-json-invalid"); }
    }

    private static readonly string[] _required = ["version", "kind", "dayKey", "attemptsToday", "consumedTargetIds", "pendingTargetId", "pendingPhase"];

    private static bool Fail(out string? error, string code) { error = code; return false; }

    private static string KindName(ShareRewardKind kind) => kind switch
    {
        ShareRewardKind.LevelUp => "levelUp", ShareRewardKind.FlowerArtFirst => "flowerArtFirst", ShareRewardKind.Cultivation => "cultivation",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    private static bool TryKind(JsonElement element, out ShareRewardKind kind)
    {
        kind = element.ValueKind == JsonValueKind.String ? element.GetString() switch
        {
            "levelUp" => ShareRewardKind.LevelUp, "flowerArtFirst" => ShareRewardKind.FlowerArtFirst, "cultivation" => ShareRewardKind.Cultivation,
            _ => (ShareRewardKind)(-1),
        } : (ShareRewardKind)(-1);
        return kind != (ShareRewardKind)(-1);
    }

    private static string PhaseName(ShareRewardAttemptPhase phase) => phase switch
    {
        ShareRewardAttemptPhase.Pending => "pending", ShareRewardAttemptPhase.InFlight => "inFlight", ShareRewardAttemptPhase.Confirmed => "confirmed",
        ShareRewardAttemptPhase.BusinessRejected => "businessRejected", ShareRewardAttemptPhase.Unknown => "unknown",
        _ => throw new ArgumentOutOfRangeException(nameof(phase)),
    };

    private static bool TryPhase(JsonElement element, out ShareRewardAttemptPhase phase)
    {
        phase = element.ValueKind == JsonValueKind.String ? element.GetString() switch
        {
            "pending" => ShareRewardAttemptPhase.Pending, "inFlight" => ShareRewardAttemptPhase.InFlight, "confirmed" => ShareRewardAttemptPhase.Confirmed,
            "businessRejected" => ShareRewardAttemptPhase.BusinessRejected, "unknown" => ShareRewardAttemptPhase.Unknown,
            _ => (ShareRewardAttemptPhase)(-1),
        } : (ShareRewardAttemptPhase)(-1);
        return phase != (ShareRewardAttemptPhase)(-1);
    }
}
