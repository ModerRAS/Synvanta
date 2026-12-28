using System.Text;
using MyGardenWorld.Rules.CyclicStory;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Observation;

namespace MyGardenWorld.Game.CyclicStory;

/// <summary>
/// Normalizes a raw payload that is itself a canonical cyclic-story attempt ledger JSON document.
/// The payload is re-serialized through the strict codec, so non-canonical or structurally invalid
/// ledgers are rejected rather than silently normalized.
/// </summary>
public sealed class CyclicStoryObservationNormalizer : IObservationNormalizer
{
    public SourceId Source => CyclicStoryEvaluationContracts.Source;
    public NormalizerRef Normalizer => CyclicStoryEvaluationContracts.Normalizer;

    public NormalizedObservation Normalize(RawObservationEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.Source != Source) throw new NormalizationException("The cyclic-story normalizer does not handle this source.");
        if (envelope.ProtocolVersion is not null && envelope.ProtocolVersion != CyclicStoryEvaluationContracts.ProtocolVersion)
            throw new NormalizationException("Unsupported cyclic-story ledger payload version.");
        if (!string.Equals(envelope.Payload.ContentType, CyclicStoryEvaluationContracts.PayloadContentType, StringComparison.OrdinalIgnoreCase))
            throw new NormalizationException("Expected application/json raw cyclic-story ledger payload.");
        string json;
        try { json = new UTF8Encoding(false, true).GetString(envelope.Payload.Bytes); }
        catch (DecoderFallbackException ex) { throw new NormalizationException("Cyclic-story ledger payload is not valid UTF-8.", ex); }
        if (!CyclicStoryAttemptCodec.TryDeserialize(json, out var ledger, out _) || CyclicStoryAttemptCodec.Serialize(ledger) != json)
            throw new NormalizationException("Cyclic-story ledger payload is not a valid canonical ledger.");
        return new NormalizedObservation(CyclicStoryEvaluationContracts.StateSchema, envelope.RemotePosition,
            [new FullSnapshot(CyclicStoryEvaluationStateMapper.ToGameState(ledger!))], Normalizer);
    }
}