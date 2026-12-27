using System.Text.Json;
using System.Text.Json.Nodes;

namespace MyGardenWorld.Rules.Protocol;

/// <summary>One undecoded response payload (the JSON object after e=response) correlated by its key.</summary>
public sealed record GameWsResponsePayload(string Key, JsonObject Payload);

/// <summary>Parsed chunks plus counts for chunks that were invalid JSON or non-object JSON.</summary>
public sealed record GameWsIncomingBatch(
    IReadOnlyList<JsonObject> Messages,
    int MalformedChunks,
    int NonObjectChunks);

/// <summary>
/// Pure parser for the split-delimited text received from the game WebSocket. It only splits and
/// extracts response payloads; it does not open sockets, retain pending requests, or interpret game
/// outcomes. A later layer must wash/decode and decide whether an observation is authoritative.
/// </summary>
public static class GameWebSocketProtocol
{
    public const string MessageSplit = GameRequestSigner.MessageSplit;

    /// <summary>Parses a text frame into diagnostics and valid JSON object messages.</summary>
    public static GameWsIncomingBatch AnalyzeIncoming(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var body = text.StartsWith(MessageSplit, StringComparison.Ordinal)
            ? text[MessageSplit.Length..]
            : text;
        var messages = new List<JsonObject>();
        var malformed = 0;
        var nonObject = 0;
        foreach (var chunk in body.Split(MessageSplit, StringSplitOptions.None))
        {
            if (chunk.Length == 0)
            {
                continue;
            }

            try
            {
                if (JsonNode.Parse(chunk) is JsonObject message)
                {
                    messages.Add(message);
                }
                else
                {
                    nonObject++;
                }
            }
            catch (JsonException)
            {
                malformed++;
            }
        }

        return new GameWsIncomingBatch(messages, malformed, nonObject);
    }

    /// <summary>Returns valid JSON object messages, ignoring malformed/non-object chunks like legacy onMessage.</summary>
    public static IReadOnlyList<JsonObject> ParseIncomingMessages(string text)
    {
        return AnalyzeIncoming(text).Messages;
    }

    /// <summary>
    /// Extracts response payloads with a string correlation key. Legacy pending keys are strings;
    /// events with other e values, missing d/k, or numeric keys are left for other handlers/ignored.
    /// </summary>
    public static IReadOnlyList<GameWsResponsePayload> ExtractResponses(string text)
    {
        return ExtractResponses(ParseIncomingMessages(text));
    }

    internal static IReadOnlyList<GameWsResponsePayload> ExtractResponses(IEnumerable<JsonObject> messages)
    {
        var responses = new List<GameWsResponsePayload>();
        foreach (var message in messages)
        {
            if (TryReadString(message["e"]) != "response"
                || message["d"] is not JsonObject payload
                || TryReadString(payload["k"]) is not { } key)
            {
                continue;
            }

            responses.Add(new GameWsResponsePayload(key, (JsonObject)payload.DeepClone()));
        }

        return responses;
    }

    private static string? TryReadString(JsonNode? node)
    {
        return node is JsonValue value && value.GetValueKind() == JsonValueKind.String
            ? value.GetValue<string>()
            : null;
    }
}
