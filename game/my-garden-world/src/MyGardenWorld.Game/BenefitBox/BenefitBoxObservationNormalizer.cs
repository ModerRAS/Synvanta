using System.Text.Json;
using System.Text.Json.Nodes;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Observation;

namespace MyGardenWorld.Game.BenefitBox;

public sealed class BenefitBoxObservationNormalizer : IObservationNormalizer
{
    public SourceId Source => BenefitBoxGameContracts.Source;
    public NormalizerRef Normalizer => BenefitBoxGameContracts.Normalizer;
    public NormalizedObservation Normalize(RawObservationEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.Source != Source) throw new NormalizationException("The benefit box normalizer does not handle this source.");
        if (envelope.ProtocolVersion is not null && envelope.ProtocolVersion != BenefitBoxGameContracts.ProtocolVersion)
            throw new NormalizationException("Unsupported benefit box payload version.");
        if (!string.Equals(envelope.Payload.ContentType, BenefitBoxGameContracts.PayloadContentType, StringComparison.OrdinalIgnoreCase))
            throw new NormalizationException("Expected application/json raw benefit box payload.");
        JsonNode? root;
        try { using var doc = JsonDocument.Parse(envelope.Payload.Bytes); root = JsonNode.Parse(doc.RootElement.GetRawText()); }
        catch (JsonException ex) { throw new NormalizationException("Benefit box payload is not valid JSON.", ex); }
        if (!BenefitBoxGameStateMapper.TryFromSync(root, out var snapshot))
            throw new NormalizationException("Benefit box ledger is missing or malformed.");
        return new NormalizedObservation(BenefitBoxGameContracts.StateSchema, envelope.RemotePosition,
            [new FullSnapshot(BenefitBoxGameStateMapper.ToGameState(snapshot))], Normalizer);
    }
}
