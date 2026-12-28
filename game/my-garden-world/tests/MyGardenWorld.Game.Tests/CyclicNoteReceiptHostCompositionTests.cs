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

public sealed class CyclicNoteReceiptHostCompositionTests
{
    private const long BatchId = 77;
    private const long TaskId = 101;
    private const string PeriodKey = "period-1";
    private static readonly UtcInstant Now = new(DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_000_000L));

    private static CyclicNoteAttemptLedger ChangedLedger() => new(ImmutableArray.Create(new CyclicNoteAttemptEntry(1,
        new CyclicNoteAttemptKey(BatchId, PeriodKey, TaskId), CyclicNoteAttemptPhase.Confirmed)));

    private static CyclicNoteAttemptLedger InFlightLedger() => new(ImmutableArray.Create(new CyclicNoteAttemptEntry(1,
        new CyclicNoteAttemptKey(BatchId, PeriodKey, TaskId), CyclicNoteAttemptPhase.InFlight)));

    private static StateProjection Projection(CyclicNoteAttemptLedger ledger) => new(new ProjectionRevision(2), null, null, null,
        ConsistencyStatus.Consistent, CyclicNoteEvaluationStateMapper.ToGameState(ledger), null);

    private static ActionRecord ActionFor() => new(ActionId.New(), DecisionId.New(), CyclicNoteEvaluationContracts.EvaluateAction,
        CyclicNoteEvaluationValues.CreateArguments(BatchId, PeriodKey, TaskId), ObservationId.New(), new ProjectionRevision(1),
        [new Precondition(CyclicNoteEvaluationContracts.PreconditionContract,
            CyclicNoteEvaluationValues.CreateArguments(BatchId, PeriodKey, TaskId))],
        CyclicNoteEvaluationValues.CreateExpectedEffects(CyclicNoteAttemptCodec.Serialize(InFlightLedger())),
        new ActionBaseline(new ProjectionRevision(1), null, null, null, CyclicNoteEvaluationStateMapper.ToGameState(InFlightLedger())),
        ActionStatus.AwaitingObservation, null, Now, Now, Now, new UtcInstant(Now.Value.AddSeconds(60)), 1, null, [], null, 1);

    [Fact]
    public void Registered_receipt_normalizer_feeds_resolved_verifier_confirmation()
    {
        var services = new ServiceCollection();
        services.AddMyGardenWorldCyclicNoteEvaluationAdapters(new CyclicNoteEvaluationHostConfiguration(
            new CyclicNoteRewardPolicy(true), new CyclicNoteRewardReadModel(true, 4002, 2, BatchId, true, true, true, true, true,
                ImmutableArray.Create(new CyclicNoteTaskSlot(TaskId, CyclicNoteFact.Yes, CyclicNoteFact.Yes, CyclicNoteFact.No))), PeriodKey));
        using var provider = services.BuildServiceProvider();
        var normalizers = provider.GetServices<IObservationNormalizer>().ToArray();
        Assert.Equal(2, normalizers.Length);
        var receiptNormalizer = Assert.Single(normalizers, n => n.Normalizer.Equals(CyclicNoteEvaluationContracts.ReceiptNormalizer));
        Assert.IsType<CyclicNoteReceiptNormalizer>(receiptNormalizer);
        var ledgerJson = CyclicNoteAttemptCodec.Serialize(ChangedLedger());
        var json = $"{{\"batchId\":{BatchId},\"periodKey\":\"{PeriodKey}\",\"taskId\":{TaskId},\"outcome\":\"granted\",\"receiptId\":\"receipt-host-1\",\"ledgerJson\":\"{ledgerJson.Replace("\\", "\\\\").Replace("\"", "\\\"")}\"}}";
        var normalized = receiptNormalizer.Normalize(new RawObservationEnvelope(CyclicNoteEvaluationContracts.Source,
            CyclicNoteEvaluationContracts.ProtocolVersion, null, null, null,
            new RawPayload(CyclicNoteEvaluationContracts.PayloadContentType, Encoding.UTF8.GetBytes(json))));
        var action = ActionFor();
        var observation = new ObservationRecord(ObservationId.New(), 1, CyclicNoteEvaluationContracts.Source, null, action.Id, Now,
            CyclicNoteEvaluationContracts.ProtocolVersion, null,
            new RawPayload(CyclicNoteEvaluationContracts.PayloadContentType, Encoding.UTF8.GetBytes(json)),
            CyclicNoteEvaluationContracts.ReceiptNormalizer, CyclicNoteEvaluationContracts.StateSchema, normalized.Updates,
            ObservationProcessingStatus.Applied, null);
        var result = provider.GetRequiredService<IActionVerifier>().Evaluate(new VerificationContext(action, action.Baseline,
            Projection(InFlightLedger()), [observation], [], Now, false));
        Assert.Equal(VerificationVerdict.Confirmed, result.Verdict);
        Assert.Equal(VerificationProofKind.AuthoritativeSuccess, Assert.Single(result.Proofs).Kind);
        Assert.Empty(provider.GetServices<IStrategy>());
    }
}
