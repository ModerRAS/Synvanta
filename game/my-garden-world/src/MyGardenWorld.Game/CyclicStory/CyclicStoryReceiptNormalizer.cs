using System.Text;
using System.Text.Json;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Observation;

namespace MyGardenWorld.Game.CyclicStory;

/// <summary>
/// Normalizes a raw JSON reward receipt into a single strict <see cref="EventUpdate"/> evidence.
/// The receipt JSON object must contain exactly the six receipt fields with strict types;
/// values are re-validated through <see cref="CyclicStoryRewardReceipt.CreateEventUpdate"/>,
/// so non-canonical ledger JSON or a bad outcome is rejected, never repaired.
/// </summary>
public sealed class CyclicStoryReceiptNormalizer : IObservationNormalizer
{
    public SourceId Source => CyclicStoryEvaluationContracts.Source;
    public NormalizerRef Normalizer => CyclicStoryEvaluationContracts.ReceiptNormalizer;

    public NormalizedObservation Normalize(RawObservationEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.Source != Source) throw new NormalizationException("The cyclic-story receipt normalizer does not handle this source.");
        if (envelope.ProtocolVersion is not null && envelope.ProtocolVersion != CyclicStoryEvaluationContracts.ProtocolVersion)
            throw new NormalizationException("Unsupported cyclic-story receipt payload version.");
        if (!string.Equals(envelope.Payload.ContentType, CyclicStoryEvaluationContracts.PayloadContentType, StringComparison.OrdinalIgnoreCase))
            throw new NormalizationException("Expected application/json raw cyclic-story receipt payload.");
        string json;
        try { json = new UTF8Encoding(false, true).GetString(envelope.Payload.Bytes); }
        catch (DecoderFallbackException ex) { throw new NormalizationException("Cyclic-story receipt payload is not valid UTF-8.", ex); }
        JsonDocument document;
        try { document = JsonDocument.Parse(json); }
        catch (JsonException ex) { throw new NormalizationException("Cyclic-story receipt payload is not valid JSON.", ex); }
        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new NormalizationException("Cyclic-story receipt payload must be a JSON object.");
            var properties = root.EnumerateObject().ToArray();
            if (properties.Length != 6 || properties.Select(p => p.Name).Distinct(StringComparer.Ordinal).Count() != 6)
                throw new NormalizationException("Cyclic-story receipt payload must contain exactly six unique fields.");
            var batchId = ReadInteger(properties, "batchId");
            var periodKey = ReadString(properties, "periodKey");
            var orderIdx = ReadInteger(properties, "orderIdx");
            var outcome = ReadString(properties, "outcome");
            var receiptId = ReadString(properties, "receiptId");
            var ledgerJson = ReadString(properties, "ledgerJson");
            EventUpdate update;
            try { update = CyclicStoryRewardReceipt.CreateEventUpdate(batchId, periodKey, orderIdx, outcome, receiptId, ledgerJson); }
            catch (ArgumentException ex) { throw new NormalizationException("Cyclic-story receipt payload failed strict receipt validation.", ex); }
            return new NormalizedObservation(CyclicStoryEvaluationContracts.StateSchema, envelope.RemotePosition, [update], Normalizer);
        }
    }

    private static JsonProperty Find(JsonProperty[] properties, string name)
        => properties.FirstOrDefault(p => p.Name == name) is { } property && property.Name == name
            ? property
            : throw new NormalizationException($"Cyclic-story receipt payload is missing '{name}'.");

    private static long ReadInteger(JsonProperty[] properties, string name)
    {
        var value = Find(properties, name).Value;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out var integer))
            throw new NormalizationException($"Cyclic-story receipt field '{name}' must be an integer.");
        return integer;
    }

    private static string ReadString(JsonProperty[] properties, string name)
    {
        var value = Find(properties, name).Value;
        if (value.ValueKind != JsonValueKind.String)
            throw new NormalizationException($"Cyclic-story receipt field '{name}' must be a string.");
        return value.GetString()!;
    }
}
