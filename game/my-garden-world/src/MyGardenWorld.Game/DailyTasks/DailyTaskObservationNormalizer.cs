using System.Text.Json;
using System.Text.Json.Nodes;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Observation;

namespace MyGardenWorld.Game.DailyTasks;

/// <summary>Projects canonical taskTot.dly into a full snapshot; malformed per-task entries are simply absent from state.</summary>
public sealed class DailyTaskObservationNormalizer : IObservationNormalizer
{
    public SourceId Source => DailyTaskGameContracts.Source;

    public NormalizerRef Normalizer => DailyTaskGameContracts.Normalizer;

    public NormalizedObservation Normalize(RawObservationEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.Source != Source)
        {
            throw new NormalizationException($"The daily task normalizer does not handle source '{envelope.Source.Value}'.");
        }

        if (envelope.ProtocolVersion is not null
            && !string.Equals(envelope.ProtocolVersion, DailyTaskGameContracts.ProtocolVersion, StringComparison.Ordinal))
        {
            throw new NormalizationException($"Unsupported daily task payload version '{envelope.ProtocolVersion}'.");
        }

        if (!string.Equals(envelope.Payload.ContentType, DailyTaskGameContracts.PayloadContentType, StringComparison.OrdinalIgnoreCase))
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
            throw new NormalizationException("Daily task payload is not valid JSON.", exception);
        }

        if (!DailyTaskGameStateMapper.TryFromSync(root, out var snapshot))
        {
            throw new NormalizationException("Daily task ledger is missing or malformed.");
        }

        return new NormalizedObservation(
            DailyTaskGameContracts.StateSchema,
            envelope.RemotePosition,
            [new FullSnapshot(DailyTaskGameStateMapper.ToGameState(snapshot))],
            Normalizer);
    }
}
