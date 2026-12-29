using System.Text.Json;

namespace MyGardenWorld.Game.Persistence;

/// <summary>Shared strict JSON parse limits for ledger/cooldown file stores.
/// <para>Depth is counted with the root value as depth 1 (the <see cref="System.Text.Json.JsonDocumentOptions.MaxDepth"/>
/// semantics): a document nested to depth 8 parses, depth 9 throws <see cref="JsonException"/>.</para>
/// <para>Trailing commas and comments are disallowed, matching the strict v1 codecs.</para>
/// <para>The options are a struct passed by value to <see cref="JsonDocument.Parse(string, JsonDocumentOptions)"/>,
/// so callers cannot mutate the shared value; treat <see cref="DocumentOptions"/> as read-only.</para></summary>
public static class StrictJsonDocumentOptions
{
    /// <summary>Maximum JSON nesting depth accepted by ledger/cooldown parsers using this option set.</summary>
    public const int MaxDepth = 8;

    public static readonly JsonDocumentOptions DocumentOptions = new()
    {
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Disallow,
        MaxDepth = MaxDepth,
    };
}
