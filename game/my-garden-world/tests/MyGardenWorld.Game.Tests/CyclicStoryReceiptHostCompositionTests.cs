using System.Collections.Immutable;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Host;
using MyGardenWorld.Rules.CyclicStory;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Contracts.Verification;
using ObservationRecord = Synvanta.Automation.Contracts.Observation.Observation;

namespace MyGardenWorld.Host.Tests;

public sealed class CyclicStoryReceiptHostCompositionTests
{
    private const long BatchId = 77;
    private const string PeriodKey = "period-1";
    private static readonly UtcInstant Now = new(DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_000_000L));

    private static CyclicStoryAttemptLedger ChangedLedger() => new(ImmutableArray.Create(new CyclicStoryAttemptEntry(1,
        new CyclicStoryAttemptKey(BatchId, PeriodKey, 3), CyclicStoryAttemptPhase.Confirmed)));

    private static CyclicStoryAttemptLedger InFlightLedger() => new(ImmutableArray.Create(new CyclicStoryAttemptEntry(1,
        new CyclicStoryAttemptKey(BatchId, PeriodKey, 3), CyclicStoryAttemptPhase.InFlight)));

    private static StateProjection Projection(CyclicStoryAttemptLedger ledger) => new(new ProjectionRevision(2), null, null, null,
        ConsistencyStatus.Consistent, CyclicStoryEvaluationStateMapper.ToGameState(ledger), null);

    private static ActionRecord ActionFor() => new(ActionId.New(), DecisionId.New(), CyclicStoryEvaluationContracts.EvaluateAction,
        CyclicStoryEvaluationValues.CreateArguments(BatchId, PeriodKey, 3), ObservationId.New(), new ProjectionRevision(1),
        [new Precondition(CyclicStoryEvaluationContracts.PreconditionContract,
            CyclicStoryEvaluationValues.CreateArguments(BatchId, PeriodKey, 3))],
        CyclicStoryEvaluationValues.CreateExpectedEffects(CyclicStoryAttemptCodec.Serialize(InFlightLedger())),
        new ActionBaseline(new ProjectionRevision(1), null, null, null, CyclicStoryEvaluationStateMapper.ToGameState(InFlightLedger())),
        ActionStatus.AwaitingObservation, null, Now, Now, Now, new UtcInstant(Now.Value.AddSeconds(60)), 1, null, [], null, 1);

    [Fact]
    public void Registered_receipt_normalizer_feeds_resolved_verifier_confirmation()
    {
        var services = new ServiceCollection();
        services.AddMyGardenWorldCyclicStoryEvaluationAdapters(new CyclicStoryEvaluationHostConfiguration(
            new CyclicStoryOrderPolicy(true), new CyclicStoryOrderReadModel(true, 4003, 2, BatchId, true, true, true, 0, 5,
                ImmutableArray.Create(new CyclicStoryOrderSnapshot(3, CyclicStoryFact.Yes, CyclicStoryFact.No, 0, 10, false))), PeriodKey));
        using var provider = services.BuildServiceProvider();
        var normalizers = provider.GetServices<IObservationNormalizer>().ToArray();
        Assert.Equal(2, normalizers.Length);
        var receiptNormalizer = Assert.Single(normalizers, n => n.Normalizer.Equals(CyclicStoryEvaluationContracts.ReceiptNormalizer));
        Assert.IsType<CyclicStoryReceiptNormalizer>(receiptNormalizer);
        var ledgerJson = CyclicStoryAttemptCodec.Serialize(ChangedLedger());
        var json = $"{{\"batchId\":{BatchId},\"periodKey\":\"{PeriodKey}\",\"orderIdx\":3,\"outcome\":\"granted\",\"receiptId\":\"receipt-host-1\",\"ledgerJson\":\"{ledgerJson.Replace("\\", "\\\\").Replace("\"", "\\\"")}\"}}";
        var normalized = receiptNormalizer.Normalize(new RawObservationEnvelope(CyclicStoryEvaluationContracts.Source,
            CyclicStoryEvaluationContracts.ProtocolVersion, null, null, null,
            new RawPayload(CyclicStoryEvaluationContracts.PayloadContentType, Encoding.UTF8.GetBytes(json))));
        var action = ActionFor();
        var observation = new ObservationRecord(ObservationId.New(), 1, CyclicStoryEvaluationContracts.Source, null, action.Id, Now,
            CyclicStoryEvaluationContracts.ProtocolVersion, null,
            new RawPayload(CyclicStoryEvaluationContracts.PayloadContentType, Encoding.UTF8.GetBytes(json)),
            CyclicStoryEvaluationContracts.ReceiptNormalizer, CyclicStoryEvaluationContracts.StateSchema, normalized.Updates,
            ObservationProcessingStatus.Applied, null);
        var result = provider.GetRequiredService<IActionVerifier>().Evaluate(new VerificationContext(action, action.Baseline,
            Projection(InFlightLedger()), [observation], [], Now, false));
        Assert.Equal(VerificationVerdict.Confirmed, result.Verdict);
        Assert.Equal(VerificationProofKind.AuthoritativeSuccess, Assert.Single(result.Proofs).Kind);
        Assert.Empty(provider.GetServices<IStrategy>());
    }
}
