using System.Text.Json;
using System.Text.Json.Nodes;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Observation;

namespace MyGardenWorld.Game.Collection;

/// <summary>Projects only a complete trusted three-line rwdMap into the narrow collection schema.</summary>
public sealed class CollectionObservationNormalizer : IObservationNormalizer
{
    public SourceId Source => CollectionGameContracts.Source;

    public NormalizerRef Normalizer => CollectionGameContracts.Normalizer;

    public NormalizedObservation Normalize(RawObservationEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.Source != Source)
        {
            throw new NormalizationException($"The collection normalizer does not handle source '{envelope.Source.Value}'.");
        }

        if (envelope.ProtocolVersion is not null
            && !string.Equals(envelope.ProtocolVersion, CollectionGameContracts.ProtocolVersion, StringComparison.Ordinal))
        {
            throw new NormalizationException($"Unsupported collection payload version '{envelope.ProtocolVersion}'.");
        }

        if (!string.Equals(envelope.Payload.ContentType, CollectionGameContracts.PayloadContentType, StringComparison.OrdinalIgnoreCase))
        {
            throw new NormalizationException($"Expected application/json raw payload, got '{envelope.Payload.ContentType}'.");
        }

        JsonNode? root;
        try
        {
            using var document = JsonDocument.Parse(envelope.Payload.Bytes);
            root = JsonNode.Parse(document.RootElement.GetRawText());
        }
        catch (JsonException exception)
        {
            throw new NormalizationException("Collection payload is not valid JSON.", exception);
        }

        if (!CollectionGameStateMapper.TryFromSync(root, out var snapshot))
        {
            throw new NormalizationException("Collection rwdMap is missing, conflicting or malformed.");
        }

        return new NormalizedObservation(
            CollectionGameContracts.StateSchema,
            envelope.RemotePosition,
            [new FullSnapshot(CollectionGameStateMapper.ToGameState(snapshot))],
            Normalizer);
    }
}
