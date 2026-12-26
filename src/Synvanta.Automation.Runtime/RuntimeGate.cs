using Synvanta.Automation.Contracts.Runtime;

namespace Synvanta.Automation.Runtime;

internal sealed class RuntimeGate : IRuntimeGate
{
    private int _ready;
    private int _recovering;

    public bool IsReady => Volatile.Read(ref _ready) == 1;

    public bool IsRecovering => Volatile.Read(ref _recovering) == 1;

    public void BeginRecovery()
    {
        Volatile.Write(ref _ready, 0);
        Volatile.Write(ref _recovering, 1);
    }

    public void MarkRecovering()
    {
        Volatile.Write(ref _ready, 0);
        Volatile.Write(ref _recovering, 1);
    }

    public void MarkReady()
    {
        Volatile.Write(ref _recovering, 0);
        Volatile.Write(ref _ready, 1);
    }
}
