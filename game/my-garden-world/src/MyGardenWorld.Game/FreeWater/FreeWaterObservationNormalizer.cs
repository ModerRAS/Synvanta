using System.Text.Json;
using System.Text.Json.Nodes;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Observation;

namespace MyGardenWorld.Game.FreeWater;

/// <summary>Normalizes only canonical/consistent free-water ledger plus known authoritative water count.</summary>
public sealed class FreeWaterObservationNormalizer : IObservationNormalizer
{
    public SourceId Source => FreeWaterGameContracts.Source;
    public NormalizerRef Normalizer => FreeWaterGameContracts.Normalizer;
    public NormalizedObservation Normalize(RawObservationEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.Source != Source) throw new NormalizationException("The free-water normalizer does not handle this source.");
        if (envelope.ProtocolVersion is not null && envelope.ProtocolVersion != FreeWaterGameContracts.ProtocolVersion)
            throw new NormalizationException("Unsupported free-water payload version.");
        if (!string.Equals(envelope.Payload.ContentType, FreeWaterGameContracts.PayloadContentType, StringComparison.OrdinalIgnoreCase))
            throw new NormalizationException("Expected application/json raw free-water payload.");
        JsonNode? root;
        try { using var doc = JsonDocument.Parse(envelope.Payload.Bytes); root = JsonNode.Parse(doc.RootElement.GetRawText()); }
        catch (JsonException ex) { throw new NormalizationException("Free-water payload is not valid JSON.", ex); }
        if (!FreeWaterGameStateMapper.TryFromSync(root, out var snapshot))
            throw new NormalizationException("Free-water ledger or authoritative water balance is missing/invalid.");
        return new NormalizedObservation(FreeWaterGameContracts.StateSchema, envelope.RemotePosition,
            [new FullSnapshot(FreeWaterGameStateMapper.ToGameState(snapshot))], Normalizer);
    }
}
