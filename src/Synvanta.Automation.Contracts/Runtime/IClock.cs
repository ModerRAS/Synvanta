namespace Synvanta.Automation.Contracts.Runtime;

/// <summary>The only time source for domain decisions, deadlines, and scheduling.</summary>
public interface IClock
{
    UtcInstant UtcNow { get; }

    Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default);
}
