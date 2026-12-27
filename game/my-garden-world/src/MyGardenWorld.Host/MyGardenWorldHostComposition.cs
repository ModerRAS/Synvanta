using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MyGardenWorld.Game.SignIn;
using MyGardenWorld.Rules.SignIn;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.Runtime;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Contracts.Verification;
using Synvanta.Automation.Host;

namespace MyGardenWorld.Host;

/// <summary>Resolved sign settings for one host. Write enablement is always supplied explicitly by the caller.</summary>
public sealed record SignHostConfiguration(
    SignConfig Config,
    SignClaimSettings Settings,
    ISignBusinessCalendar Calendar,
    IClock Clock);

/// <summary>
/// Game composition entry points over Synvanta's generic BuildWithGame host. Transport observation
/// and action-execution ports are supplied by the caller until a real, authorized game session is wired.
/// </summary>
public static class MyGardenWorldHostComposition
{
    public static SignHostConfiguration CreateSignConfiguration(
        JsonNode? rawStaticConfig,
        SignClaimSettings settings,
        ISignBusinessCalendar calendar,
        IClock clock)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(calendar);
        ArgumentNullException.ThrowIfNull(clock);
        var parsed = SignStaticConfigReader.Read(rawStaticConfig);
        var config = parsed.ToPlannerConfig() ?? new SignConfig(Array.Empty<int>());
        return new SignHostConfiguration(config, settings, calendar, clock);
    }

    public static IServiceCollection AddMyGardenWorldSign(
        this IServiceCollection services,
        SignHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddSingleton(configuration);
        services.AddSingleton(configuration.Config);
        services.AddSingleton(configuration.Settings);
        services.AddSingleton(configuration.Calendar);
        services.AddSingleton(configuration.Clock);
        services.AddSingleton<IGameStateSchema, SignGameSchema>();
        services.AddSingleton<IObservationNormalizer, SignObservationNormalizer>();
        services.AddSingleton<IActionCatalog, SignActionCatalog>();
        services.AddSingleton<IPreconditionEvaluator, SignPreconditionEvaluator>();
        services.AddSingleton<IActionVerifier, SignVerifier>();
        services.AddSingleton<IStrategy, SignStrategy>();
        return services;
    }

    public static IHost BuildSignHost(
        string[] args,
        SignHostConfiguration configuration,
        Action<IServiceCollection> registerWorld)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(registerWorld);
        return HostApplication.BuildWithGame(args, builder =>
        {
            registerWorld(builder.Services);
            builder.Services.AddMyGardenWorldSign(configuration);
        });
    }
}
