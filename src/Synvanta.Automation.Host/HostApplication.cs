using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;
using Microsoft.Extensions.Options;
using Synvanta.Automation.Runtime;

namespace Synvanta.Automation.Host;

/// <summary>Composition root for the Synvanta automation runtime.</summary>
public static class HostApplication
{
    private static readonly Dictionary<string, string> CommandLineSwitchMappings =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["--instance-name"] = "Runtime:InstanceName",
            ["--run-for"] = "Runtime:RunDuration",
            ["--health-interval"] = "Runtime:HealthCheckInterval",
            ["--shutdown-timeout"] = "Runtime:ShutdownTimeout",
        };

    public static IHost Build(string[] args, Action<HostApplicationBuilder>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(args);

        var builder = global::Microsoft.Extensions.Hosting.Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            Args = args,
            ContentRootPath = AppContext.BaseDirectory,
        });

        builder.Configuration.AddCommandLine(args, CommandLineSwitchMappings);

        builder.Logging.ClearProviders();
        builder.Logging.AddConfiguration(builder.Configuration.GetSection("Logging"));
        builder.Logging.AddSimpleConsole(static options =>
        {
            options.SingleLine = true;
            options.ColorBehavior = LoggerColorBehavior.Disabled;
            options.TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fff ";
            options.UseUtcTimestamp = true;
        });

        builder.Services.AddSingleton<IValidateOptions<RuntimeOptions>, RuntimeOptionsValidator>();
        builder.Services.AddOptions<RuntimeOptions>()
            .BindConfiguration(RuntimeOptions.SectionName)
            .ValidateOnStart();
        builder.Services.AddRuntimeCore();
        configure?.Invoke(builder);

        // Resolve the shutdown timeout before Build so malformed configuration is reported as a validation error
        // and never escapes later from HostOptions construction.
        _ = BindStartupRuntimeOptions(builder.Configuration);
        builder.Services.AddOptions<HostOptions>()
            .Configure<IOptions<RuntimeOptions>>(static (options, runtime) =>
                options.ShutdownTimeout = runtime.Value.ShutdownTimeout);

        var host = builder.Build();
        try
        {
            // Force binding and validation before any hosted service or game-facing module can start.
            _ = host.Services.GetRequiredService<IOptions<RuntimeOptions>>().Value;
            return host;
        }
        catch (OptionsValidationException)
        {
            host.Dispose();
            throw;
        }
        catch (InvalidOperationException exception)
        {
            host.Dispose();
            throw new OptionsValidationException(
                RuntimeOptions.SectionName,
                typeof(RuntimeOptions),
                [exception.Message]);
        }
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
