using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Contracts.Verification;
using ObservationRecord = Synvanta.Automation.Contracts.Observation.Observation;

namespace Synvanta.Automation.Simulation;

/// <summary>Pure, replaceable verifier for the fictional BuyItem and GainExperience rules.</summary>
public sealed class FakeGameVerifier : IActionVerifier
{
    public static readonly PolicyRef PolicyRef = new("fake.verifier", 1);
    private static readonly DomainContractRef FakeEventContract = new("fake.event", 1);

    private static readonly StatePath BalancePath = StatePath.ForField(FakeWorldNames.AccountBalance);
    private static readonly StatePath ItemPath = StatePath.ForField(FakeWorldNames.ItemCount);
    private static readonly StatePath LevelPath = StatePath.ForField(FakeWorldNames.PlayerLevel);

    public PolicyRef Policy => PolicyRef;

    public IReadOnlyList<StatePath> DeclareAffectedPaths(ActionRecord action)
    {
        ArgumentNullException.ThrowIfNull(action);
        return action.ActionType.Value switch
        {
            FakeActionContracts.BuyItemAction => [BalancePath, ItemPath],
            FakeActionContracts.GainExperienceAction => [LevelPath],
            _ => [],
        };
    }

    public bool IsRelevant(ActionRecord action, ObservationRecord observation, StateProjection current)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentNullException.ThrowIfNull(current);
        if (observation.ActionId == action.Id)
        {
            return true;
        }

        var affected = DeclareAffectedPaths(action);
        foreach (var update in observation.NormalizedUpdates)
        {
            switch (update)
            {
                case FullSnapshot:
                    return true;
                case AbsoluteSet set when affected.Contains(set.Path):
                case RelativeDelta delta when affected.Contains(delta.Path):
                    return true;
                case EventUpdate eventUpdate
                    when eventUpdate.Contract == FakeEventContract
                        && Text(eventUpdate.Payload, "actionId") == action.Id.ToString():
                    return true;
            }
        }

        return false;
    }

    public VerificationResult Evaluate(VerificationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var action = context.Action;
        var reasons = new List<DecisionReason>();
        var proofs = new List<VerificationProof>();
        var unexpected = context.UnexpectedlyChangedPaths.Distinct().ToArray();
        var supporting = context.Observations.Select(static observation => observation.Id).Distinct().ToArray();
        if (!TryReadExpectation(action, out var expectedKind, out var expectedAmount, out var parseError))
        {
            reasons.Add(new DecisionReason(ActionReasonCodes.InvalidExpectedEffects, parseError));
            return Result(VerificationVerdict.Indeterminate, EffectObservation.Unknown, CausalityAssessment.NotAssessed, reasons, unexpected, supporting, proofs);
        }

        if (context.Current.Consistency != ConsistencyStatus.Consistent
            || context.Baseline.GameState is null
            || context.Current.GameState is null)
        {
            reasons.Add(new DecisionReason(ActionReasonCodes.ProjectionNotConsistent, "Verification requires a consistent projection with an observed game state."));
            return Result(context.DeadlineReached ? VerificationVerdict.Indeterminate : VerificationVerdict.NeedMoreEvidence,
                EffectObservation.Unknown, CausalityAssessment.Unproven, reasons, unexpected, supporting, proofs);
        }

        var successEvents = new List<(ObservationRecord Observation, EventUpdate Update)>();
        var rejectionEvents = new List<(ObservationRecord Observation, EventUpdate Update)>();
        foreach (var observation in context.Observations)
        {
            if (observation.ActionId != action.Id)
            {
                continue;
            }

            foreach (var eventUpdate in observation.NormalizedUpdates.OfType<EventUpdate>())
            {
                if (eventUpdate.Contract != FakeEventContract
                    || Text(eventUpdate.Payload, "actionId") != action.Id.ToString()
                    || Text(eventUpdate.Payload, "operation") != action.ActionType.Value
                    || Bool(eventUpdate.Payload, "success") is not { } success)
                {
                    continue;
                }

                if (success)
                {
                    successEvents.Add((observation, eventUpdate));
                }
                else
                {
                    rejectionEvents.Add((observation, eventUpdate));
                }
            }
        }

        if (rejectionEvents.Count > 0)
        {
            var evidenceIds = rejectionEvents.Select(static item => item.Observation.Id).Distinct().ToArray();
            reasons.Add(new DecisionReason("RemoteRejected", "An authoritative action result explicitly reports that the remote system rejected the action."));
            proofs.Add(new VerificationProof(
                VerificationProofKind.AuthoritativeRejection,
                "Authoritative rejection result for this action id.",
                evidenceIds));
            return Result(VerificationVerdict.Failed, EffectObservation.NotObserved, CausalityAssessment.ProvenByAuthoritativeLink, reasons, unexpected, supporting, proofs);
        }

        var baseline = ReadWorld(context.Baseline.GameState);
        var current = ReadWorld(context.Current.GameState);
        if (baseline is null || current is null)
        {
            reasons.Add(new DecisionReason(ActionReasonCodes.ProjectionNotConsistent, "Fake world fields are missing from the baseline or current projection."));
            return Result(VerificationVerdict.Indeterminate, EffectObservation.Unknown, CausalityAssessment.Unproven, reasons, unexpected, supporting, proofs);
        }

        EffectObservation effect;
        var explainedDeviations = new List<ExplainedDeviation>();
        var unexplainedSurplus = false;
        if (expectedKind == FakeActionContracts.BuyItemEffectKind)
        {
            var cost = checked(expectedAmount * FakeActionContracts.BuyItemUnitPrice);
            var balanceDelta = checked(current.Value.AccountBalance - baseline.Value.AccountBalance);
            var itemDelta = checked(current.Value.ItemCount - baseline.Value.ItemCount);
            var balanceOk = balanceDelta == -cost;
            var extraItems = itemDelta > expectedAmount ? itemDelta - expectedAmount : 0;
            var bonusClaims = successEvents
                .Select(static item => (Item: item, Bonus: Integer(item.Update.Payload, "bonusItems")))
                .Where(static item => item.Bonus is > 0)
                .ToArray();

            if (balanceOk && itemDelta >= expectedAmount)
            {
                if (extraItems == 0 && bonusClaims.Length == 0)
                {
                    effect = EffectObservation.ExpectedStateObserved;
                }
                else if (extraItems > 0 && bonusClaims.Length > 0)
                {
                    var claim = bonusClaims[0];
                    var promotionId = Text(claim.Item.Update.Payload, "promotionId");
                    if (claim.Bonus == extraItems && !string.IsNullOrWhiteSpace(promotionId))
                    {
                        effect = EffectObservation.ExpectedStateObserved;
                        var details = Payload("fake.explained-deviation",
                            ("actionId", new TextValue(action.Id.ToString())),
                            ("promotionId", new TextValue(promotionId!)),
                            ("expectedItemsDelta", new IntegerValue(expectedAmount)),
                            ("actualItemsDelta", new IntegerValue(itemDelta)),
                            ("bonusItems", new IntegerValue(extraItems)),
                            ("expectedCost", new IntegerValue(cost)),
                            ("actualBalanceDelta", new IntegerValue(balanceDelta)));
                        explainedDeviations.Add(new ExplainedDeviation(
                            promotionId!,
                            ActionReasonCodes.ExplainedDeviation,
                            $"Authoritative promotion receipt '{promotionId}' explains {extraItems} bonus item(s) beyond the nominal expectation.",
                            details));
                    }
                    else
                    {
                        effect = EffectObservation.PartiallyObserved;
                        unexplainedSurplus = true;
                    }
                }
                else
                {
                    // The state shows more items than expected (or a bonus is claimed but not reflected yet).
                    // Never claim nominal success until the authoritative explanation matches the observed delta.
                    effect = itemDelta == expectedAmount ? EffectObservation.PartiallyObserved : EffectObservation.PartiallyObserved;
                    unexplainedSurplus = extraItems > 0 || bonusClaims.Length > 0;
                }
            }
            else
            {
                effect = balanceDelta == 0 && itemDelta == 0
                    ? EffectObservation.NotObserved
                    : EffectObservation.PartiallyObserved;
            }
        }
        else
        {
            var levelDelta = checked(current.Value.PlayerLevel - baseline.Value.PlayerLevel);
            effect = levelDelta == expectedAmount
                ? EffectObservation.ExpectedStateObserved
                : levelDelta == 0
                    ? EffectObservation.NotObserved
                    : EffectObservation.PartiallyObserved;
        }

        var authoritative = successEvents.Count > 0;
        var causality = authoritative ? CausalityAssessment.ProvenByAuthoritativeLink : CausalityAssessment.Unproven;
        if (effect == EffectObservation.ExpectedStateObserved && unexpected.Length == 0 && authoritative && !unexplainedSurplus)
        {
            var evidenceIds = successEvents.Select(static item => item.Observation.Id).Distinct().ToArray();
            reasons.Add(new DecisionReason("ExpectedStateObserved", "Projection changes match the declared expected effects relative to the action baseline."));
            reasons.Add(new DecisionReason("AuthoritativeLink", "An authoritative result ties this action id to the observed effect."));
            foreach (var deviation in explainedDeviations)
            {
                reasons.Add(new DecisionReason(deviation.ReasonCode, deviation.Description));
            }

            proofs.Add(new VerificationProof(
                VerificationProofKind.AuthoritativeSuccess,
                "Authoritative success result for this action id.",
                evidenceIds));
            var confirmed = Result(VerificationVerdict.Confirmed, effect, causality, reasons, [], supporting, proofs);
            return explainedDeviations.Count == 0
                ? confirmed
                : confirmed with { ExplainedDeviations = explainedDeviations.ToArray() };
        }

        if (unexplainedSurplus)
        {
            reasons.Add(new DecisionReason(ActionReasonCodes.UnexplainedDeviation, "The observed effect differs from the nominal expectation and no matching authoritative promotion explanation was found."));
            return Result(VerificationVerdict.Indeterminate, effect, causality, reasons, unexpected, supporting, proofs);
        }

        if (unexpected.Length > 0)
        {
            reasons.Add(new DecisionReason(ActionReasonCodes.UnexpectedStateChange, "Paths outside the verifier-declared scope changed while the action was pending."));
            return Result(VerificationVerdict.Indeterminate, effect, causality, reasons, unexpected, supporting, proofs);
        }

        if (effect == EffectObservation.ExpectedStateObserved)
        {
            reasons.Add(new DecisionReason("CausalLinkUnproven", "The expected state was observed, but no authoritative link proves this action caused it."));
            return Result(VerificationVerdict.Indeterminate, effect, CausalityAssessment.Unproven, reasons, [], supporting, proofs);
        }

        if (context.DeadlineReached)
        {
            reasons.Add(new DecisionReason("ExpectedStateNotObserved", "The expected effect was not observed before the verification deadline."));
            reasons.Add(new DecisionReason(ActionReasonCodes.VerificationDeadlineReached, "Missing evidence is never treated as definite failure."));
            return Result(VerificationVerdict.Indeterminate, effect, causality, reasons, [], supporting, proofs);
        }

        reasons.Add(new DecisionReason("ExpectedStateNotYetObserved", "The expected effect has not been observed yet; more evidence may arrive before the deadline."));
        return Result(VerificationVerdict.NeedMoreEvidence, effect, causality, reasons, [], supporting, proofs);
    }

    private static bool TryReadExpectation(ActionRecord action, out string kind, out long amount, out string error)
    {
        kind = string.Empty;
        amount = 0;
        error = string.Empty;
        var expectedEffects = action.ExpectedEffects;
        if (expectedEffects.Contract != FakeActionContracts.ExpectedEffectsRef || expectedEffects.Effects.Count != 1)
        {
            error = "The fake verifier requires exactly one expected effect under the fake.effects v1 contract.";
            return false;
        }

        var effect = expectedEffects.Effects[0];
        string parameterName;
        switch (action.ActionType.Value)
        {
            case FakeActionContracts.BuyItemAction:
                kind = FakeActionContracts.BuyItemEffectKind;
                parameterName = "quantity";
                break;
            case FakeActionContracts.GainExperienceAction:
                kind = FakeActionContracts.GainExperienceEffectKind;
                parameterName = "amount";
                break;
            default:
                error = $"No fake verification rule exists for action type '{action.ActionType.Value}'.";
                return false;
        }

        if (effect.Kind != kind
            || effect.Arguments.Contract != FakeActionContracts.EffectArgumentsRef
            || Integer(effect.Arguments, parameterName) is not { } expectedAmount
            || expectedAmount <= 0
            || action.Parameters.Contract != (kind == FakeActionContracts.BuyItemEffectKind ? FakeActionContracts.BuyItemParametersRef : FakeActionContracts.GainExperienceParametersRef)
            || Integer(action.Parameters, parameterName) != expectedAmount)
        {
            error = "Expected effects must match the action type and its validated parameters.";
            return false;
        }

        amount = expectedAmount;
        return true;
    }

    private static WorldValues? ReadWorld(GameState state)
    {
        var balance = Field(state.Root, FakeWorldNames.AccountBalance) is IntegerValue b ? b.Value : (long?)null;
        var items = Field(state.Root, FakeWorldNames.ItemCount) is IntegerValue i ? i.Value : (long?)null;
        var level = Field(state.Root, FakeWorldNames.PlayerLevel) is IntegerValue l ? l.Value : (long?)null;
        return balance is null || items is null || level is null ? null : new WorldValues(balance.Value, items.Value, level.Value);
    }

    private static DomainValue? Field(DomainObject value, string name) =>
        value.Values.Fields.FirstOrDefault(field => string.Equals(field.Name, name, StringComparison.Ordinal))?.Value;

    private static DomainValue? Field(ObjectValue value, string name) =>
        value.Fields.FirstOrDefault(field => string.Equals(field.Name, name, StringComparison.Ordinal))?.Value;

    private static string? Text(DomainObject value, string name) => Field(value, name) is TextValue text ? text.Value : null;

    private static long? Integer(DomainObject value, string name) => Field(value, name) is IntegerValue integer ? integer.Value : null;

    private static bool? Bool(DomainObject value, string name) => Field(value, name) is BoolValue boolean ? boolean.Value : null;

    private static DomainObject Payload(string contract, params (string Name, DomainValue Value)[] fields)
    {
        var list = new List<DomainField>(fields.Length);
        foreach (var (name, value) in fields)
        {
            list.Add(new DomainField(name, value));
        }

        return new DomainObject(new DomainContractRef(contract, 1), new ObjectValue(list));
    }

    private static VerificationResult Result(
        VerificationVerdict verdict,
        EffectObservation effect,
        CausalityAssessment causality,
        List<DecisionReason> reasons,
        IReadOnlyList<StatePath> unexpected,
        IReadOnlyList<ObservationId> supporting,
        List<VerificationProof> proofs) =>
        new(verdict, effect, causality, reasons.ToArray(), unexpected.ToArray(), supporting.ToArray(), proofs.ToArray());

    private readonly record struct WorldValues(long AccountBalance, long ItemCount, long PlayerLevel);
}