using System.Text.Json;
using System.Text.Json.Nodes;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Observation;

namespace MyGardenWorld.Game.Pearl;

/// <summary>Normalizes canonical pearlTot.pearl.recvDailyDate; missing/malformed ledger never overwrites state.</summary>
public sealed class PearlDailyFreeObservationNormalizer : IObservationNormalizer
{
    public SourceId Source => PearlDailyFreeGameContracts.Source;
    public NormalizerRef Normalizer => PearlDailyFreeGameContracts.Normalizer;

    public NormalizedObservation Normalize(RawObservationEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.Source != Source)
            throw new NormalizationException("The pearl daily-free normalizer does not handle this source.");
        if (envelope.ProtocolVersion is not null && envelope.ProtocolVersion != PearlDailyFreeGameContracts.ProtocolVersion)
            throw new NormalizationException("Unsupported pearl daily-free payload version.");
        if (!string.Equals(envelope.Payload.ContentType, PearlDailyFreeGameContracts.PayloadContentType, StringComparison.OrdinalIgnoreCase))
            throw new NormalizationException("Expected application/json raw pearl payload.");
        JsonNode? root;
        try
        {
            using var document = JsonDocument.Parse(envelope.Payload.Bytes);
            root = JsonNode.Parse(document.RootElement.GetRawText());
        }
        catch (JsonException exception)
        {
            throw new NormalizationException("Pearl daily-free payload is not valid JSON.", exception);
        }
        if (!PearlDailyFreeGameStateMapper.TryFromSync(root, out var snapshot))
            throw new NormalizationException("Pearl daily-free ledger is missing or its date is not explicit valid.");
        return new NormalizedObservation(PearlDailyFreeGameContracts.StateSchema, envelope.RemotePosition,
            [new FullSnapshot(PearlDailyFreeGameStateMapper.ToGameState(snapshot.RecvDailyDateUnixMs))], Normalizer);
    }
}
