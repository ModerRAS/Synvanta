namespace Synvanta.Automation.Contracts;

public readonly record struct ObservationId(Guid Value)
{
    public static ObservationId New() => new(Guid.CreateVersion7());
    public override string ToString() => Value.ToString("D");
}

public readonly record struct DecisionId(Guid Value)
{
    public static DecisionId New() => new(Guid.CreateVersion7());
    public override string ToString() => Value.ToString("D");
}

public readonly record struct ActionId(Guid Value)
{
    public static ActionId New() => new(Guid.CreateVersion7());
    public override string ToString() => Value.ToString("D");
}

public readonly record struct CheckpointId(Guid Value)
{
    public static CheckpointId New() => new(Guid.CreateVersion7());
    public override string ToString() => Value.ToString("D");
}

public readonly record struct VerificationId(Guid Value)
{
    public static VerificationId New() => new(Guid.CreateVersion7());
    public override string ToString() => Value.ToString("D");
}

public readonly record struct DispatchReceiptId(Guid Value)
{
    public static DispatchReceiptId New() => new(Guid.CreateVersion7());
    public override string ToString() => Value.ToString("D");
}

public readonly record struct InboundObservationId(Guid Value)
{
    public static InboundObservationId New() => new(Guid.CreateVersion7());
    public override string ToString() => Value.ToString("D");
}

public readonly record struct RecoveryRunId(Guid Value)
{
    public static RecoveryRunId New() => new(Guid.CreateVersion7());
    public override string ToString() => Value.ToString("D");
}

public readonly record struct AuditSequence(long Value);

public readonly record struct ProjectionRevision(long Value);

public readonly record struct SourceId(string Value);

public readonly record struct StateSchemaId(string Value);
