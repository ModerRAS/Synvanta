using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Observation;

namespace MyGardenWorld.Game.FlowerUpgrade;

/// <summary>Projects one complete JSON object sync into immutable canonical text for later guard evaluation. It does not grant authority or propose actions.</summary>
public sealed class FlowerUpgradeGuardObservationNormalizer : IObservationNormalizer
{
    public SourceId Source => FlowerUpgradeGuardGameContracts.Source;
    public NormalizerRef Normalizer => FlowerUpgradeGuardGameContracts.Normalizer;

    public NormalizedObservation Normalize(RawObservationEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.Source != Source) throw new NormalizationException("The flower-upgrade guard normalizer does not handle this source.");
        if (envelope.ProtocolVersion is not null && envelope.ProtocolVersion != FlowerUpgradeGuardGameContracts.ProtocolVersion)
            throw new NormalizationException("Unsupported flower-upgrade guard payload version.");
        if (!string.Equals(envelope.Payload.ContentType, FlowerUpgradeGuardGameContracts.PayloadContentType, StringComparison.OrdinalIgnoreCase))
            throw new NormalizationException("Expected application/json flower-upgrade guard payload.");
        try
        {
            using var document = JsonDocument.Parse(envelope.Payload.Bytes);
            if (document.RootElement.ValueKind != JsonValueKind.Object || HasDuplicateProperties(document.RootElement))
                throw new NormalizationException("Flower-upgrade guard sync must be one JSON object without duplicate property names.");
            var node = JsonNode.Parse(document.RootElement.GetRawText());
            if (!FlowerUpgradeGuardStateMapper.TryFromSync(node, out var projection) || projection is null)
                throw new NormalizationException("Flower-upgrade guard sync cannot be projected as a canonical object.");
            var state = FlowerUpgradeGuardStateMapper.ToGameState(projection);
            if (!new FlowerUpgradeGuardGameSchema().TryValidateSnapshot(state, out _))
                throw new NormalizationException("Flower-upgrade guard sync projection failed schema validation.");
            return new NormalizedObservation(FlowerUpgradeGuardGameContracts.StateSchema, envelope.RemotePosition, [new FullSnapshot(state)], Normalizer);
        }
        catch (JsonException ex) { throw new NormalizationException("Flower-upgrade guard payload is not valid JSON.", ex); }
        catch (ArgumentException ex) { throw new NormalizationException("Flower-upgrade guard payload cannot be canonicalized.", ex); }
    }

    private static bool HasDuplicateProperties(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
                if (!names.Add(property.Name) || HasDuplicateProperties(property.Value)) return true;
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
                if (HasDuplicateProperties(item)) return true;
        }
        return false;
    }
}
