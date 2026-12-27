using System.Text.Json;
using MyGardenWorld.Rules.SignIn;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Observation;

namespace MyGardenWorld.Game.SignIn;

/// <summary>Normalizes a whitelisted sign ledger payload to one full snapshot of the narrow sign schema.</summary>
public sealed class SignObservationNormalizer : IObservationNormalizer
{
    public SourceId Source => SignGameContracts.Source;

    public NormalizerRef Normalizer => SignGameContracts.Normalizer;

    public NormalizedObservation Normalize(RawObservationEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.Source != Source)
        {
            throw new NormalizationException($"The sign normalizer does not handle source '{envelope.Source.Value}'.");
        }

        if (envelope.ProtocolVersion is not null
            && !string.Equals(envelope.ProtocolVersion, SignGameContracts.ProtocolVersion, StringComparison.Ordinal))
        {
            throw new NormalizationException($"Unsupported sign payload version '{envelope.ProtocolVersion}'.");
        }

        if (!string.Equals(envelope.Payload.ContentType, SignGameContracts.PayloadContentType, StringComparison.OrdinalIgnoreCase))
        {
            throw new NormalizationException($"Expected application/json raw payload, got '{envelope.Payload.ContentType}'.");
        }

        SignLedgerSnapshot? ledger;
        try
        {
            using var document = JsonDocument.Parse(envelope.Payload.Bytes);
            ledger = SignLedgerJsonReader.ReadFromSync(document.RootElement);
        }
        catch (JsonException exception)
        {
            throw new NormalizationException("Sign payload is not valid JSON.", exception);
        }

        if (ledger is null)
        {
            throw new NormalizationException("Sign ledger is missing or malformed.");
        }

        var state = SignGameStateMapper.ToGameState(ledger);
        return new NormalizedObservation(
            SignGameContracts.StateSchema,
            envelope.RemotePosition,
            [new FullSnapshot(state)],
            Normalizer);
    }
}
