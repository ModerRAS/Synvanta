using Microsoft.Extensions.Hosting;

namespace Synvanta.Automation.Host;

/// <summary>Keeps the exclusive host lease alive exactly as long as the built host; disposal releases it after DI teardown.</summary>
internal sealed class LeasedHost : IHost
{
    private readonly IHost _inner;
    private readonly IDisposable _lease;
    private int _disposed;

    public LeasedHost(IHost inner, IDisposable lease)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _lease = lease ?? throw new ArgumentNullException(nameof(lease));
    }

    public IServiceProvider Services => _inner.Services;

    public Task StartAsync(CancellationToken cancellationToken = default) => _inner.StartAsync(cancellationToken);

    public Task StopAsync(CancellationToken cancellationToken = default) => _inner.StopAsync(cancellationToken);

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        try
        {
            _inner.Dispose();
        }
        finally
        {
            _lease.Dispose();
        }
    }
}
