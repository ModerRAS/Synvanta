using System.Text;
using MyGardenWorld.Rules.CyclicStory;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Observation;

namespace MyGardenWorld.Game.CyclicStory;

/// <summary>
/// Normalizes a raw payload that is itself a canonical cyclic-note attempt ledger JSON document.
/// The payload is re-serialized through the strict codec, so non-canonical or structurally invalid
/// ledgers are rejected rather than silently normalized.
/// </summary>
public sealed class CyclicNoteObservationNormalizer : IObservationNormalizer
{
    public SourceId Source => CyclicNoteEvaluationContracts.Source;
    public NormalizerRef Normalizer => CyclicNoteEvaluationContracts.Normalizer;

    public NormalizedObservation Normalize(RawObservationEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.Source != Source) throw new NormalizationException("The cyclic-note normalizer does not handle this source.");
        if (envelope.ProtocolVersion is not null && envelope.ProtocolVersion != CyclicNoteEvaluationContracts.ProtocolVersion)
            throw new NormalizationException("Unsupported cyclic-note ledger payload version.");
        if (!string.Equals(envelope.Payload.ContentType, CyclicNoteEvaluationContracts.PayloadContentType, StringComparison.OrdinalIgnoreCase))
            throw new NormalizationException("Expected application/json raw cyclic-note ledger payload.");
        string json;
        try { json = new UTF8Encoding(false, true).GetString(envelope.Payload.Bytes); }
        catch (DecoderFallbackException ex) { throw new NormalizationException("Cyclic-note ledger payload is not valid UTF-8.", ex); }
        if (!CyclicNoteAttemptCodec.TryDeserialize(json, out var ledger, out _) || CyclicNoteAttemptCodec.Serialize(ledger) != json)
            throw new NormalizationException("Cyclic-note ledger payload is not a valid canonical ledger.");
        return new NormalizedObservation(CyclicNoteEvaluationContracts.StateSchema, envelope.RemotePosition,
            [new FullSnapshot(CyclicNoteEvaluationStateMapper.ToGameState(ledger!))], Normalizer);
    }
}
