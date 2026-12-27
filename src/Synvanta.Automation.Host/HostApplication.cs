using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;
using Microsoft.Extensions.Options;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Adapters;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.Persistence;
using Synvanta.Automation.Contracts.Recovery;
using Synvanta.Automation.Contracts.Replay;
using Synvanta.Automation.Contracts.Scheduling;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Contracts.Verification;
using Synvanta.Automation.Core.Actions;
using Synvanta.Automation.Core.Decisions;
using Synvanta.Automation.Core.Observation;
using Synvanta.Automation.Core.Recovery;
using Synvanta.Automation.Core.Replay;
using Synvanta.Automation.Core.Scheduling;
using Synvanta.Automation.Core.State;
using Synvanta.Automation.Core.Verification;
using Synvanta.Automation.FakeAdapter;
using Synvanta.Automation.Persistence.Sqlite;
using Synvanta.Automation.Runtime;
using Synvanta.Automation.Simulation;

namespace Synvanta.Automation.Host;

/// <summary>Composition root for the Synvanta automation runtime.</summary>
public static class HostApplication
{
    private static readonly Dictionary<string, string> CommandLineSwitchMappings =
        new(StringComparer.Ordinal)
        {
            ["--instance-name"] = "Runtime:InstanceName",
            ["--run-for"] = "Runtime:RunDuration",
            ["--health-interval"] = "Runtime:HealthCheckInterval",
            ["--shutdown-timeout"] = "Runtime:ShutdownTimeout",
            ["--database"] = "Persistence:DatabasePath",
            ["--poll-interval"] = "ObservationPolling:PollInterval",
            ["--action-interval"] = "Actions:MaintenanceInterval",
            ["--strategy-interval"] = "Actions:StrategyInterval",
            ["--recovery-interval"] = "Recovery:RetryInterval",
            ["--scheduler-interval"] = "Scheduler:PollInterval",
        };

    /// <summary>Builds the default host, including the Fake demonstration world.</summary>
    public static IHost Build(string[] args, Action<HostApplicationBuilder>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(args);
        return BuildCore(args, static builder =>
        {
            ConfigureEngineServices(builder.Services);
            ConfigureFakeGameIntegration(builder);
        }, configure);
    }

    /// <summary>
    /// Builds a host with the generic engine services and exactly the game integration registered by
    /// <paramref name="configureGame"/>. No Fake adapter, schema, normalizer, catalog, verifier,
    /// strategy, condition evaluator or derived-state projector is registered by this entry point.
    /// </summary>
    public static IHost BuildWithGame(string[] args, Action<HostApplicationBuilder> configureGame)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(configureGame);
        return BuildCore(args, builder =>
        {
            ConfigureEngineServices(builder.Services);
            configureGame(builder);
        }, configure: null);
    }

    private static LeasedHost BuildCore(
        string[] args,
        Action<HostApplicationBuilder> registerGameIntegration,
        Action<HostApplicationBuilder>? configure)
    {
        var builder = global::Microsoft.Extensions.Hosting.Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            Args = args,
            ContentRootPath = AppContext.BaseDirectory,
        });

        builder.Configuration.AddCommandLine(args, CommandLineSwitchMappings);
        ConfigureLogging(builder);
        ConfigureRuntime(builder);
        registerGameIntegration(builder);
        configure?.Invoke(builder);

        var startupRuntimeOptions = BindStartupRuntimeOptions(builder.Configuration);
        builder.Services.AddOptions<HostOptions>()
            .Configure(options => options.ShutdownTimeout = startupRuntimeOptions.ShutdownTimeout);

        var host = builder.Build();
        SqliteHostLease? lease = null;
        try
        {
            // Force binding and validation before any hosted service or game-facing module can start.
            _ = host.Services.GetRequiredService<IOptions<RuntimeOptions>>().Value;
            var persistenceOptions = host.Services.GetRequiredService<IOptions<PersistenceOptions>>().Value;
            _ = host.Services.GetRequiredService<IOptions<ObservationPollingOptions>>().Value;
            _ = host.Services.GetRequiredService<IOptions<ActionMaintenanceOptions>>().Value;
            _ = host.Services.GetRequiredService<IOptions<RecoveryOptions>>().Value;
            _ = host.Services.GetRequiredService<IOptions<SchedulerOptions>>().Value;
            lease = SqliteHostLease.Acquire(persistenceOptions.DatabasePath);
            var database = new SqliteDatabase(persistenceOptions.DatabasePath);
            database.EnsureCreated();
            return new LeasedHost(host, lease);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            host.Dispose();
            lease?.Dispose();
            if (exception is OptionsValidationException)
            {
                throw;
            }

            if (exception is InvalidOperationException)
            {
                throw new OptionsValidationException(
                    PersistenceOptions.SectionName,
                    typeof(PersistenceOptions),
                    [exception.Message]);
            }

            throw;
        }
    }

    private static void ConfigureLogging(HostApplicationBuilder builder)
    {
        builder.Logging.ClearProviders();
        builder.Logging.AddConfiguration(builder.Configuration.GetSection("Logging"));
        builder.Logging.AddSimpleConsole(static options =>
        {
            options.SingleLine = true;
            options.ColorBehavior = LoggerColorBehavior.Disabled;
            options.TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fff ";
            options.UseUtcTimestamp = true;
        });
    }

    private static void ConfigureRuntime(HostApplicationBuilder builder)
    {
        var services = builder.Services;
        services.AddSingleton<IValidateOptions<RuntimeOptions>, RuntimeOptionsValidator>();
        services.AddOptions<RuntimeOptions>()
            .BindConfiguration(RuntimeOptions.SectionName)
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<PersistenceOptions>, PersistenceOptionsValidator>();
        services.AddOptions<PersistenceOptions>()
            .BindConfiguration(PersistenceOptions.SectionName)
            .ValidateOnStart();
        services.AddOptions<ObservationPollingOptions>()
            .BindConfiguration(ObservationPollingOptions.SectionName)
            .ValidateOnStart();
        services.AddOptions<ActionMaintenanceOptions>()
            .BindConfiguration(ActionMaintenanceOptions.SectionName)
            .ValidateOnStart();
        services.AddOptions<RecoveryOptions>()
            .BindConfiguration(RecoveryOptions.SectionName)
            .ValidateOnStart();
        services.AddOptions<SchedulerOptions>()
            .BindConfiguration(SchedulerOptions.SectionName)
            .ValidateOnStart();

        services.AddSingleton(static provider =>
        {
            var options = provider.GetRequiredService<IOptions<PersistenceOptions>>().Value;
            return new SqliteDatabase(options.DatabasePath);
        });
        services.AddSingleton(static provider => new SqliteUnitOfWork(provider.GetRequiredService<SqliteDatabase>()));
        services.AddSingleton<IUnitOfWork>(static provider => provider.GetRequiredService<SqliteUnitOfWork>());

        services.AddObservationPolling();
        services.AddActionWorkers();
        services.AddRuntimeCore();
    }

    private static void ConfigureEngineServices(IServiceCollection services)
    {
        services.AddSingleton<StateProjector>();
        services.AddSingleton<IStateProjector>(static provider => provider.GetRequiredService<StateProjector>());
        services.AddSingleton<IObservationPipeline, ObservationPipeline>();
        services.AddSingleton<IDecisionPipeline, DecisionPipeline>();
        services.AddSingleton<ActionDispatcher>();
        services.AddSingleton<IActionDispatcher>(static provider => provider.GetRequiredService<ActionDispatcher>());
        services.AddSingleton<VerificationCoordinator>();
        services.AddSingleton<IVerificationCoordinator>(static provider => provider.GetRequiredService<VerificationCoordinator>());
        services.AddSingleton<IObservationCommittedHandler>(static provider => provider.GetRequiredService<VerificationCoordinator>());
        services.AddSingleton<SchedulerCore>();
        services.AddSingleton<IScheduler>(static provider => provider.GetRequiredService<SchedulerCore>());
        services.AddSingleton<RecoveryManager>();
        services.AddSingleton<IRecoveryManager>(static provider => provider.GetRequiredService<RecoveryManager>());
    }

    private static void ConfigureFakeGameIntegration(HostApplicationBuilder builder)
    {
        var services = builder.Services;
        services.AddSingleton<FakeExternalSystem>();
        services.AddSingleton<IObservationSource>(static provider => provider.GetRequiredService<FakeExternalSystem>());
        services.AddSingleton<IActionExecutor>(static provider => provider.GetRequiredService<FakeExternalSystem>());
        services.AddSingleton<FakeWorldSchema>();
        services.AddSingleton<IGameStateSchema>(static provider => provider.GetRequiredService<FakeWorldSchema>());
        services.AddSingleton<PortfolioScoreProjector>();
        services.AddSingleton<IDerivedStateProjector>(static provider => provider.GetRequiredService<PortfolioScoreProjector>());
        services.AddSingleton<IObservationNormalizer, FakeWorldNormalizer>();
        services.AddSingleton<IActionCatalog>(static _ => new FakeActionCatalog(TimeSpan.FromSeconds(3)));
        services.AddSingleton<IPreconditionEvaluator, FakeBalanceAtLeastEvaluator>();
        services.AddSingleton<IActionVerifier, FakeGameVerifier>();
        services.AddSingleton<IStrategy, FakeGameStrategy>();
        services.AddSingleton<ITriggerConditionEvaluator, FakeWorldConditionEvaluator>();
    }

    private static RuntimeOptions BindStartupRuntimeOptions(ConfigurationManager configuration)
    {
        RuntimeOptions runtimeOptions;
        try
        {
            runtimeOptions = configuration
                .GetSection(RuntimeOptions.SectionName)
                .Get<RuntimeOptions>() ?? new RuntimeOptions();
        }
        catch (InvalidOperationException exception)
        {
            throw new OptionsValidationException(
                RuntimeOptions.SectionName,
                typeof(RuntimeOptions),
                [exception.Message]);
        }

        var validation = new RuntimeOptionsValidator().Validate(Options.DefaultName, runtimeOptions);
        if (validation.Failed)
        {
            throw new OptionsValidationException(
                RuntimeOptions.SectionName,
                typeof(RuntimeOptions),
                validation.Failures ?? Array.Empty<string>());
        }

        return runtimeOptions;
    }
}