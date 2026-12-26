namespace Synvanta.Automation.Contracts.Runtime;

/// <summary>Read-only readiness gate. Recovery keeps it closed until R7 succeeds; workers must not mutate until open.</summary>
public interface IRuntimeGate
{
    bool IsReady { get; }

    bool IsRecovering { get; }
}
