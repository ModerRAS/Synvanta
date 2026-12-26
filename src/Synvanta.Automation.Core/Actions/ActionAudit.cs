using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Audit;
using Synvanta.Automation.Contracts.Persistence;

namespace Synvanta.Automation.Core.Actions;

internal static class ActionAudit
{

    public static DomainObject Payload(string contract, params (string Name, DomainValue Value)[] fields)
    {
        var list = new List<DomainField>(fields.Length);
        foreach (var (name, value) in fields)
        {
            list.Add(new DomainField(name, value));
        }

        return new DomainObject(new DomainContractRef(contract, 1), new ObjectValue(list));
    }

    public static DomainValue S(string? value) => value is null ? new NullValue() : new TextValue(value);

    public static DomainValue I(long value) => new IntegerValue(value);

    public static DomainValue B(bool value) => new BoolValue(value);

    public static DomainValue Strings(params string[] values) => new ListValue(values.Select(static value => (DomainValue)new TextValue(value)).ToArray());

    public static DomainObject EmptyEvidence() => Payload("action.evidence.none");

    public static async ValueTask AppendAsync(
        IUnitOfWorkContext context,
        string eventType,
        string actor,
        UtcInstant occurredAt,
        ActionId? actionId,
        DecisionId? decisionId,
        ObservationId? observationId,
        DomainObject payload,
        CancellationToken cancellationToken)
    {
        await context.Audit.AppendAsync(
            new AuditEventDraft(
                occurredAt,
                eventType,
                actor,
                actionId?.ToString() ?? decisionId?.ToString(),
                observationId,
                decisionId,
                actionId,
                payload),
            cancellationToken);
    }

    public static async ValueTask AppendTransitionAsync(
        IUnitOfWorkContext context,
        ActionTransition transition,
        DecisionId decisionId,
        CancellationToken cancellationToken)
    {
        var payload = Payload(
            "action.transitioned",
            ("sequence", I(transition.Sequence)),
            ("from", S(transition.From.ToString())),
            ("to", S(transition.To.ToString())),
            ("reasonCode", S(transition.ReasonCode)));
        await AppendAsync(
            context,
            AuditEventTypes.ActionTransitioned,
            "action-runtime",
            transition.OccurredAt,
            transition.ActionId,
            decisionId,
            null,
            payload,
            cancellationToken);
    }
}
