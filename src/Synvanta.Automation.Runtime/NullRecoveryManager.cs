using Synvanta.Automation.Contracts.Recovery;

namespace Synvanta.Automation.Runtime;

internal sealed class NullRecoveryManager : IRecoveryManager
{
    public ValueTask<bool> TryRecoverAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(true);

    public ValueTask<RecoveryRun?> GetLatestRunAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult<RecoveryRun?>(null);
}
