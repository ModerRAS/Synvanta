using System.Text.Json;

namespace MyGardenWorld.Game.CyclicStory;

/// <summary>Strict local parser for the inert documented reward argument shape only. It never accepts authority or sends.</summary>
public static class CyclicStoryRewardClaimArgumentCodec
{
    public const int MaxDocumentedArgumentJsonLength = 4096;
    public const int MaxDocumentedArgumentJsonDepth = 4;

    public static string SerializeDocumentedArgumentJson(CyclicStoryRewardClaimArgument argument)
    {
        ArgumentNullException.ThrowIfNull(argument);
        return JsonSerializer.Serialize(new { batchId = argument.BatchId, orderIdx = argument.OrderIdx });
    }

    /// <summary>Parses a bounded documented argument then emits its canonical inert JSON, or returns the parse error.</summary>
    public static bool TryNormalizeDocumentedArgumentJson(string? json, out string? normalized, out string? error)
    {
        normalized = null;
        if (!TryParseDocumentedArgumentJson(json, out var argument, out error)) return false;
        normalized = SerializeDocumentedArgumentJson(argument!);
        return true;
    }

    public static bool TryParseDocumentedArgumentJson(string? json, out CyclicStoryRewardClaimArgument? argument, out string? error)
    {
        argument = null;
        if (json is not null && json.Length > MaxDocumentedArgumentJsonLength) { error = "cyclic-story-argument-json-too-long"; return false; }
        if (string.IsNullOrWhiteSpace(json)) { error = "cyclic-story-argument-json-empty"; return false; }
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow, MaxDepth = MaxDocumentedArgumentJsonDepth });
            if (document.RootElement.ValueKind != JsonValueKind.Object) { error = "cyclic-story-argument-json-object-required"; return false; }
            long? batch = null; long? order = null;
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (property.NameEquals("batchId"))
                {
                    if (batch is not null || property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt64(out var b)) { error = "cyclic-story-argument-json-batch-invalid"; return false; }
                    batch = b;
                }
                else if (property.NameEquals("orderIdx"))
                {
                    if (order is not null || property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt64(out var o)) { error = "cyclic-story-argument-json-order-invalid"; return false; }
                    order = o;
                }
                else { error = "cyclic-story-argument-json-unexpected-field"; return false; }
            }
            if (batch is null || order is null) { error = "cyclic-story-argument-json-field-missing"; return false; }
            if (batch <= 0) { error = "cyclic-story-argument-json-batch-invalid"; return false; }
            if (order < 0) { error = "cyclic-story-argument-json-order-invalid"; return false; }
            argument = new(batch.Value, order.Value); error = null; return true;
        }
        catch (JsonException) { error = "cyclic-story-argument-json-invalid"; return false; }
    }
}