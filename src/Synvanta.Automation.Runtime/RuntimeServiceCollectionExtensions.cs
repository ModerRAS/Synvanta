using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Synvanta.Automation.Contracts.Runtime;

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
        services.AddHostedService<RuntimeSupervisor>();
        services.AddHostedService<RunDurationService>();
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
