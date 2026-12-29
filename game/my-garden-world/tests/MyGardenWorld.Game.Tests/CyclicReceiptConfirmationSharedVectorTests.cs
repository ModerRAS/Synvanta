using System.Collections.Immutable;
using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Rules.CyclicStory;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Observation;

namespace MyGardenWorld.Host.Tests;

/// <summary>
/// One shared legal/illegal transition vector exercised against both domains' single
/// <c>TryApplyReceiptConfirmation</c> entry point, plus the adoption integration proof:
/// the ledger adopted from an observation is exactly the transition state the shared
/// entry point computes for the same (current, receipt, key).
/// </summary>
public sealed class CyclicReceiptConfirmationSharedVectorTests
{
    private const long BatchId = 77;
    private const string PeriodKey = "period-1";
    private const long OrderIdx = 3;
    private const long TaskId = 9;
    private static readonly UtcInstant Now = new(DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_000_000L));
    private static readonly ActionId Action = ActionId.New();

    private static CyclicStoryAttemptLedger StoryLedger(CyclicStoryAttemptPhase phase) => new(ImmutableArray.Create(
        new CyclicStoryAttemptEntry(1, new CyclicStoryAttemptKey(BatchId, PeriodKey, OrderIdx), phase)));

    private static CyclicNoteAttemptLedger NoteLedger(CyclicNoteAttemptPhase phase) => new(ImmutableArray.Create(
        new CyclicNoteAttemptEntry(1, new CyclicNoteAttemptKey(BatchId, PeriodKey, TaskId), phase)));

    private static Observation ReceiptObservation(EventUpdate receipt) => new(ObservationId.New(), 1,
        CyclicStoryEvaluationContracts.Source, null, Action, Now, CyclicStoryEvaluationContracts.ProtocolVersion, null,
        new RawPayload(CyclicStoryEvaluationContracts.PayloadContentType, []), CyclicStoryEvaluationContracts.Normalizer,
        CyclicStoryEvaluationContracts.StateSchema, [receipt], ObservationProcessingStatus.Applied, null);

    [Theory]
    [InlineData(CyclicStoryAttemptPhase.InFlight)]
    [InlineData(CyclicStoryAttemptPhase.Unknown)]
    public void Story_legal_transitions_apply(CyclicStoryAttemptPhase from)
    {
        Assert.True(CyclicStoryAttemptRules.TryApplyReceiptConfirmation(StoryLedger(from), StoryLedger(CyclicStoryAttemptPhase.Confirmed),
            new CyclicStoryAttemptKey(BatchId, PeriodKey, OrderIdx), out var transition, out var alreadyAdopted));
        Assert.False(alreadyAdopted);
        Assert.Equal(StoryLedger(CyclicStoryAttemptPhase.Confirmed), transition.State);
    }

    [Theory]
    [InlineData(CyclicNoteAttemptPhase.InFlight)]
    [InlineData(CyclicNoteAttemptPhase.Unknown)]
    public void Note_legal_transitions_apply(CyclicNoteAttemptPhase from)
    {
        Assert.True(CyclicNoteAttemptRules.TryApplyReceiptConfirmation(NoteLedger(from), NoteLedger(CyclicNoteAttemptPhase.Confirmed),
            new CyclicNoteAttemptKey(BatchId, PeriodKey, TaskId), out var transition, out var alreadyAdopted));
        Assert.False(alreadyAdopted);
        Assert.Equal(NoteLedger(CyclicNoteAttemptPhase.Confirmed), transition.State);
    }

    [Theory]
    [InlineData(CyclicStoryAttemptPhase.Pending)]
    [InlineData(CyclicStoryAttemptPhase.BusinessRejected)]
    public void Story_illegal_transitions_reject(CyclicStoryAttemptPhase from)
    {
        Assert.False(CyclicStoryAttemptRules.TryApplyReceiptConfirmation(StoryLedger(from), StoryLedger(CyclicStoryAttemptPhase.Confirmed),
            new CyclicStoryAttemptKey(BatchId, PeriodKey, OrderIdx), out _, out _));
    }

    [Theory]
    [InlineData(CyclicNoteAttemptPhase.Pending)]
    [InlineData(CyclicNoteAttemptPhase.BusinessRejected)]
    public void Note_illegal_transitions_reject(CyclicNoteAttemptPhase from)
    {
        Assert.False(CyclicNoteAttemptRules.TryApplyReceiptConfirmation(NoteLedger(from), NoteLedger(CyclicNoteAttemptPhase.Confirmed),
            new CyclicNoteAttemptKey(BatchId, PeriodKey, TaskId), out _, out _));
    }

    [Fact]
    public void Receipt_equal_to_current_confirmed_reports_already_adopted_in_both_domains()
    {
        Assert.True(CyclicStoryAttemptRules.TryApplyReceiptConfirmation(StoryLedger(CyclicStoryAttemptPhase.Confirmed),
            StoryLedger(CyclicStoryAttemptPhase.Confirmed), new CyclicStoryAttemptKey(BatchId, PeriodKey, OrderIdx), out _, out var storyAdopted));
        Assert.True(storyAdopted);
        Assert.True(CyclicNoteAttemptRules.TryApplyReceiptConfirmation(NoteLedger(CyclicNoteAttemptPhase.Confirmed),
            NoteLedger(CyclicNoteAttemptPhase.Confirmed), new CyclicNoteAttemptKey(BatchId, PeriodKey, TaskId), out _, out var noteAdopted));
        Assert.True(noteAdopted);
    }

    [Fact]
    public void Receipt_with_unrelated_entry_change_is_rejected_in_both_domains()
    {
        var storyReceipt = new CyclicStoryAttemptLedger(ImmutableArray.Create(
            new CyclicStoryAttemptEntry(1, new CyclicStoryAttemptKey(BatchId, PeriodKey, OrderIdx), CyclicStoryAttemptPhase.Confirmed),
            new CyclicStoryAttemptEntry(2, new CyclicStoryAttemptKey(BatchId, PeriodKey, 4), CyclicStoryAttemptPhase.Pending)));
        Assert.False(CyclicStoryAttemptRules.TryApplyReceiptConfirmation(StoryLedger(CyclicStoryAttemptPhase.InFlight), storyReceipt,
            new CyclicStoryAttemptKey(BatchId, PeriodKey, OrderIdx), out _, out _));
        var noteReceipt = new CyclicNoteAttemptLedger(ImmutableArray.Create(
            new CyclicNoteAttemptEntry(1, new CyclicNoteAttemptKey(BatchId, PeriodKey, TaskId), CyclicNoteAttemptPhase.Confirmed),
            new CyclicNoteAttemptEntry(2, new CyclicNoteAttemptKey(BatchId, PeriodKey, 10), CyclicNoteAttemptPhase.Pending)));
        Assert.False(CyclicNoteAttemptRules.TryApplyReceiptConfirmation(NoteLedger(CyclicNoteAttemptPhase.InFlight), noteReceipt,
            new CyclicNoteAttemptKey(BatchId, PeriodKey, TaskId), out _, out _));
    }

    [Fact]
    public void Missing_target_key_is_rejected_in_both_domains()
    {
        Assert.False(CyclicStoryAttemptRules.TryApplyReceiptConfirmation(StoryLedger(CyclicStoryAttemptPhase.InFlight),
            StoryLedger(CyclicStoryAttemptPhase.Confirmed), new CyclicStoryAttemptKey(BatchId, PeriodKey, 99), out _, out _));
        Assert.False(CyclicNoteAttemptRules.TryApplyReceiptConfirmation(NoteLedger(CyclicNoteAttemptPhase.InFlight),
            NoteLedger(CyclicNoteAttemptPhase.Confirmed), new CyclicNoteAttemptKey(BatchId, PeriodKey, 99), out _, out _));
    }

    [Fact]
    public void Adopted_ledger_from_observation_equals_shared_entry_transition_state()
    {
        var current = StoryLedger(CyclicStoryAttemptPhase.InFlight);
        var confirmed = StoryLedger(CyclicStoryAttemptPhase.Confirmed);
        Assert.True(CyclicStoryAttemptRules.TryApplyReceiptConfirmation(current, confirmed,
            new CyclicStoryAttemptKey(BatchId, PeriodKey, OrderIdx), out var transition, out _));
        var receipt = CyclicStoryRewardReceipt.CreateEventUpdate(BatchId, PeriodKey, OrderIdx, "granted", "receipt-shared-1",
            CyclicStoryAttemptCodec.Serialize(confirmed));
        Assert.Equal(CyclicStoryReceiptConfirmation.AdoptionDecision.Adopt,
            CyclicStoryReceiptConfirmation.Evaluate(current, ReceiptObservation(receipt), Action, BatchId, PeriodKey, OrderIdx, out var adopted));
        Assert.Equal(transition.State, adopted);
    }
}
