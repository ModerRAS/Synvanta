using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Runtime;

namespace Synvanta.Automation.Runtime;

internal sealed class SystemClock : IClock
{
    public UtcInstant UtcNow => new(DateTimeOffset.UtcNow);

    public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default)
    {
        return Task.Delay(delay, cancellationToken);
    }
}
