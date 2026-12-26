using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Synvanta.Automation.Contracts.Recovery;
using Synvanta.Automation.Contracts.Runtime;
using Synvanta.Automation.Contracts.Scheduling;

namespace Synvanta.Automation.Runtime;

public static class RuntimeServiceCollectionExtensions
{
    /// <summary>Registers clock, health monitor, lifecycle supervisor, and run-duration service.</summary>
    public static IServiceCollection AddRuntimeCore(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton<IClock>(static _ => new SystemClock());
        services.TryAddSingleton<RuntimeHealthMonitor>();
        services.TryAddSingleton<IRuntimeHealth>(static provider => provider.GetRequiredService<RuntimeHealthMonitor>());
        services.TryAddSingleton<RuntimeGate>();
        services.TryAddSingleton<IRuntimeGate>(static provider => provider.GetRequiredService<RuntimeGate>());
        services.TryAddSingleton<IRecoveryManager, NullRecoveryManager>();
        services.AddSingleton<IValidateOptions<RecoveryOptions>, RecoveryOptionsValidator>();
        services.AddOptions<RecoveryOptions>();
        services.AddHostedService<RuntimeSupervisor>();
        services.AddHostedService<RunDurationService>();
        return services;
    }

    /// <summary>Registers action maintenance and pure-strategy workers. Register after game services and before <see cref="AddRuntimeCore"/>.</summary>
    public static IServiceCollection AddActionWorkers(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<IValidateOptions<ActionMaintenanceOptions>, ActionMaintenanceOptionsValidator>();
        services.AddSingleton<IValidateOptions<SchedulerOptions>, SchedulerOptionsValidator>();
        services.AddOptions<SchedulerOptions>();
        services.AddHostedService<ActionMaintenanceService>();
        services.AddHostedService<StrategyLoopService>();
        services.AddHostedService<SchedulerLoopService>();
        return services;
    }

    /// <summary>Registers the generic observation poller. Register this before <see cref="AddRuntimeCore"/> so it starts first.</summary>
    public static IServiceCollection AddObservationPolling(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<IValidateOptions<ObservationPollingOptions>, ObservationPollingOptionsValidator>();
        services.AddHostedService<ObservationPollingService>();
        return services;
    }
}