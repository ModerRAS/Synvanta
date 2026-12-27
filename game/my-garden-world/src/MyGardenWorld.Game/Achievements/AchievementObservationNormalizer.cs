using System.Text.Json;
using System.Text.Json.Nodes;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Observation;

namespace MyGardenWorld.Game.Achievements;

/// <summary>Projects only a complete, well-formed taskTot.ach map pair into engine state.</summary>
public sealed class AchievementObservationNormalizer : IObservationNormalizer
{
    public SourceId Source => AchievementGameContracts.Source;

    public NormalizerRef Normalizer => AchievementGameContracts.Normalizer;

    public NormalizedObservation Normalize(RawObservationEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.Source != Source)
        {
            throw new NormalizationException($"The achievement normalizer does not handle source '{envelope.Source.Value}'.");
        }

        if (envelope.ProtocolVersion is not null
            && !string.Equals(envelope.ProtocolVersion, AchievementGameContracts.ProtocolVersion, StringComparison.Ordinal))
        {
            throw new NormalizationException($"Unsupported achievement payload version '{envelope.ProtocolVersion}'.");
        }

        if (!string.Equals(envelope.Payload.ContentType, AchievementGameContracts.PayloadContentType, StringComparison.OrdinalIgnoreCase))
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
            throw new NormalizationException("Achievement payload is not valid JSON.", exception);
        }

        if (!AchievementGameStateMapper.TryFromSync(root, out var snapshot))
        {
            throw new NormalizationException("Achievement maps are missing or malformed.");
        }

        return new NormalizedObservation(
            AchievementGameContracts.StateSchema,
            envelope.RemotePosition,
            [new FullSnapshot(AchievementGameStateMapper.ToGameState(snapshot))],
            Normalizer);
    }
}
