using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Adapters;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.Persistence;
using Synvanta.Automation.Contracts.Runtime;
using Synvanta.Automation.Contracts.State;

namespace Synvanta.Automation.Runtime;

/// <summary>Fetches a fresh snapshot when needed, then drains source changes through the observation pipeline.</summary>
internal sealed partial class ObservationPollingService : BackgroundService
{
    private readonly IObservationSource _source;
    private readonly IObservationPipeline _pipeline;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IClock _clock;
    private readonly ObservationPollingOptions _options;
    private readonly IRuntimeGate _gate;
    private readonly ILogger<ObservationPollingService> _logger;

    public ObservationPollingService(
        IObservationSource source,
        IObservationPipeline pipeline,
        IUnitOfWork unitOfWork,
        IClock clock,
        IOptions<ObservationPollingOptions> options,
        IRuntimeGate gate,
        ILogger<ObservationPollingService> logger)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(pipeline);
        ArgumentNullException.ThrowIfNull(unitOfWork);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(gate);
        ArgumentNullException.ThrowIfNull(logger);

        _source = source;
        _pipeline = pipeline;
        _unitOfWork = unitOfWork;
        _clock = clock;
        _options = options.Value;
        _gate = gate;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (_gate.IsReady)
                {
                    await RunCycleAsync(stoppingToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                LogCycleFailed(_logger, exception);
            }

            try
            {
                await _clock.DelayAsync(_options.PollInterval, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    private async Task RunCycleAsync(CancellationToken cancellationToken)
    {
        var projection = await _unitOfWork.ReadAsync(
            static (context, token) => context.States.GetCurrentAsync(token),
            cancellationToken).ConfigureAwait(false);

        if (projection is null || projection.Consistency == ConsistencyStatus.RecalibrationRequired)
        {
            var snapshot = await _source.FetchSnapshotAsync(cancellationToken).ConfigureAwait(false);
            var snapshotResult = await _pipeline.IngestAsync(snapshot, cancellationToken).ConfigureAwait(false);
            LogSnapshotIngested(
                _logger,
                snapshotResult.Observation.Status,
                snapshotResult.Observation.IngestSequence,
                snapshotResult.Projection?.Revision.Value ?? 0,
                snapshotResult.Projection?.Consistency ?? ConsistencyStatus.Uninitialized);
            if (snapshotResult.Projection is null || snapshotResult.Projection.Consistency != ConsistencyStatus.Consistent)
            {
                return;
            }

            projection = snapshotResult.Projection;
        }

        var changes = await _source.PullChangesAsync(projection.RemotePosition, cancellationToken).ConfigureAwait(false);
        foreach (var raw in changes)
        {
            var result = await _pipeline.IngestAsync(raw, cancellationToken).ConfigureAwait(false);
            LogObservationIngested(
                _logger,
                result.Observation.Status,
                result.Observation.IngestSequence,
                result.Projection?.Revision.Value ?? 0,
                result.Projection?.Consistency ?? ConsistencyStatus.Uninitialized);
        }
    }

    [LoggerMessage(
        EventId = 2000,
        EventName = "SnapshotIngested",
        Level = LogLevel.Information,
        Message = "event=observation.snapshot status={Status} sequence={Sequence} revision={Revision} consistency={Consistency}")]
    private static partial void LogSnapshotIngested(
        ILogger logger, ObservationProcessingStatus status, long sequence, long revision, ConsistencyStatus consistency);

    [LoggerMessage(
        EventId = 2001,
        EventName = "ObservationIngested",
        Level = LogLevel.Information,
        Message = "event=observation.ingested status={Status} sequence={Sequence} revision={Revision} consistency={Consistency}")]
    private static partial void LogObservationIngested(
        ILogger logger, ObservationProcessingStatus status, long sequence, long revision, ConsistencyStatus consistency);

    [LoggerMessage(
        EventId = 2002,
        EventName = "ObservationPollFailed",
        Level = LogLevel.Warning,
        Message = "event=observation.poll-failed")]
    private static partial void LogCycleFailed(ILogger logger, Exception exception);
}