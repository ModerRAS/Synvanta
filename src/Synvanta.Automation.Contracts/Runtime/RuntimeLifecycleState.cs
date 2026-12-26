namespace Synvanta.Automation.Contracts.Runtime;

public enum RuntimeLifecycleState
{
    Created = 0,
    Starting = 1,
    Recovering = 2,
    Ready = 3,
    Stopping = 4,
    Stopped = 5,
}
