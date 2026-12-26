using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Synvanta.Automation.Contracts.Runtime;

namespace Synvanta.Automation.Runtime;

internal sealed partial class RunDurationService : BackgroundService
{
    private readonly RuntimeOptions _options;
    private readonly IClock _clock;
    private readonly IHostApplicationLifetime _lifetime;
    private readonly ILogger<RunDurationService> _logger;

    public RunDurationService(
        IOptions<RuntimeOptions> options,
        IClock clock,
        IHostApplicationLifetime lifetime,
        ILogger<RunDurationService> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(lifetime);
        ArgumentNullException.ThrowIfNull(logger);

        _options = options.Value;
        _clock = clock;
        _lifetime = lifetime;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_options.RunDuration is not { } runDuration)
        {
            return;
        }

        try
        {
            await _clock.DelayAsync(runDuration, stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return;
        }

        LogAutoStopRequested(_logger, _options.InstanceName, runDuration.TotalMilliseconds);
        _lifetime.StopApplication();
    }

    [LoggerMessage(
        EventId = 1004,
        EventName = "RuntimeAutoStopRequested",
        Level = LogLevel.Information,
        Message = "event=runtime.auto-stop instance={InstanceName} runDurationMs={RunDurationMs}")]
    private static partial void LogAutoStopRequested(ILogger logger, string instanceName, double runDurationMs);
}
