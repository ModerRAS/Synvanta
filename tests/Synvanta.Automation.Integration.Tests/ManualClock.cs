using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Runtime;

namespace Synvanta.Automation.Integration.Tests;

internal sealed class ManualClock(DateTimeOffset start) : IClock
{
    private readonly object _gate = new();
    private readonly List<Waiter> _waiters = [];
    private DateTimeOffset _now = start.ToUniversalTime();

    public UtcInstant UtcNow
    {
        get
        {
            lock (_gate)
            {
                return new UtcInstant(_now);
            }
        }
    }

    public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(delay, TimeSpan.Zero);

        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled(cancellationToken);
        }

        if (delay == TimeSpan.Zero)
        {
            return Task.CompletedTask;
        }

        Waiter waiter;
        lock (_gate)
        {
            waiter = new Waiter(_now + delay);
            _waiters.Add(waiter);
        }

        waiter.Registration = cancellationToken.Register(static state =>
        {
            var (clock, pending) = ((ManualClock, Waiter))state!;
            lock (clock._gate)
            {
                clock._waiters.Remove(pending);
            }

            pending.Completion.TrySetCanceled();
        }, (this, waiter));
        return waiter.Completion.Task;
    }

    public async Task WaitForWaiterAsync(TimeSpan timeout)
    {
        using var timeoutSource = new CancellationTokenSource(timeout);
        while (true)
        {
            lock (_gate)
            {
                if (_waiters.Count > 0)
                {
                    return;
                }
            }

            await Task.Delay(TimeSpan.FromMilliseconds(10), timeoutSource.Token).ConfigureAwait(false);
        }
    }

    public void Advance(TimeSpan by)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(by, TimeSpan.Zero);

        List<Waiter> completed = [];
        lock (_gate)
        {
            _now += by;
            for (var index = _waiters.Count - 1; index >= 0; index--)
            {
                if (_waiters[index].Due <= _now)
                {
                    completed.Add(_waiters[index]);
                    _waiters.RemoveAt(index);
                }
            }
        }

        foreach (var waiter in completed)
        {
            waiter.Completion.TrySetResult();
            waiter.Registration.Dispose();
        }
    }

    private sealed class Waiter(DateTimeOffset due)
    {
        public DateTimeOffset Due { get; } = due;

        public TaskCompletionSource Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public CancellationTokenRegistration Registration { get; set; }
    }
}
