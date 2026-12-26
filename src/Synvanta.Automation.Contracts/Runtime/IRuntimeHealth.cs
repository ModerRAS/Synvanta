namespace Synvanta.Automation.Contracts.Runtime;

/// <summary>Read-only runtime health surface. Updates are immutable snapshots.</summary>
public interface IRuntimeHealth
{
    RuntimeHealthReport Current { get; }

    event EventHandler<RuntimeHealthReport>? Updated;
}
