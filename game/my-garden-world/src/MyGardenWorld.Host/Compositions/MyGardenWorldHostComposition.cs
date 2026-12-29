using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MyGardenWorld.Game.Achievements;
using MyGardenWorld.Game.BenefitBox;
using MyGardenWorld.Game.Collection;
using MyGardenWorld.Game.DailyTasks;
using MyGardenWorld.Game.FreeWater;
using MyGardenWorld.Game.Pearl;
using MyGardenWorld.Game.SignIn;
using MyGardenWorld.Rules.Achievements;
using MyGardenWorld.Rules.BenefitBox;
using MyGardenWorld.Rules.Collection;
using MyGardenWorld.Rules.DailyTasks;
using MyGardenWorld.Rules.GardenWater;
using MyGardenWorld.Rules.Pearl;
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

/// <summary>Static achievement catalog plus an explicit, disabled-by-default claim policy.</summary>
public sealed record AchievementHostConfiguration(
    AchievementScanConfig Config,
    AchievementClaimPolicy Policy);

/// <summary>Static c_flowerCollect catalog plus an explicit, disabled-by-default collection claim policy.</summary>
public sealed record CollectionHostConfiguration(
    CollectionStaticConfig Config,
    CollectionClaimPolicy Policy);

/// <summary>Daily task static catalog/policy plus injected clock and explicit business-day timezone.</summary>
public sealed record DailyTaskHostConfiguration(
    DailyTaskStaticConfig Config,
    DailyTaskClaimPolicy Policy,
    TimeZoneInfo TimeZone,
    IClock Clock);

/// <summary>Pearl daily-free only: explicit disabled-by-default policy, timezone, and injected clock.</summary>
public sealed record PearlDailyFreeHostConfiguration(
    PearlDailyFreePolicy Policy,
    TimeZoneInfo TimeZone,
    IClock Clock);

/// <summary>Free-water only: explicit disabled-by-default policy, injected timezone and clock.</summary>
public sealed record FreeWaterHostConfiguration(FreeWaterGamePolicy Policy, TimeZoneInfo TimeZone, IClock Clock, FreeWaterStaticConfig? StaticConfig = null);

/// <summary>Benefit box config/policy plus injected clock. Only the box draw slice is registered, not giftbags.</summary>
public sealed record BenefitBoxHostConfiguration(
    BenefitBoxConfig Config,
    BenefitBoxClaimPolicy Policy,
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

    public static AchievementHostConfiguration CreateAchievementConfiguration(
        JsonNode? rawStaticConfig,
        AchievementClaimPolicy? policy = null)
    {
        return new AchievementHostConfiguration(
            AchievementScanConfigReader.Load(rawStaticConfig),
            policy ?? AchievementClaimPolicy.Disabled);
    }

    public static CollectionHostConfiguration CreateCollectionConfiguration(
        JsonNode? rawStaticConfig,
        CollectionClaimPolicy? policy = null)
    {
        return new CollectionHostConfiguration(
            CollectionStaticConfigReader.Load(rawStaticConfig),
            policy ?? CollectionClaimPolicy.Disabled);
    }

    public static DailyTaskHostConfiguration CreateDailyTaskConfiguration(
        JsonNode? rawStaticConfig,
        DailyTaskClaimPolicy? policy,
        TimeZoneInfo timeZone,
        IClock clock)
    {
        ArgumentNullException.ThrowIfNull(timeZone);
        ArgumentNullException.ThrowIfNull(clock);
        return new DailyTaskHostConfiguration(
            DailyTaskStaticConfigReader.Load(rawStaticConfig),
            policy ?? DailyTaskClaimPolicy.Disabled,
            timeZone,
            clock);
    }

    public static PearlDailyFreeHostConfiguration CreatePearlDailyFreeConfiguration(
        PearlDailyFreePolicy? policy,
        TimeZoneInfo timeZone,
        IClock clock)
    {
        ArgumentNullException.ThrowIfNull(timeZone);
        ArgumentNullException.ThrowIfNull(clock);
        return new PearlDailyFreeHostConfiguration(policy ?? new PearlDailyFreePolicy(false), timeZone, clock);
    }

    public static FreeWaterHostConfiguration CreateFreeWaterConfiguration(FreeWaterGamePolicy? policy, TimeZoneInfo timeZone, IClock clock)
    {
        ArgumentNullException.ThrowIfNull(timeZone);
        ArgumentNullException.ThrowIfNull(clock);
        return new FreeWaterHostConfiguration(policy ?? new FreeWaterGamePolicy(false), timeZone, clock);
    }

    /// <summary>Loads c_gameCfg and enables only an explicitly requested, available strict configuration.</summary>
    public static FreeWaterHostConfiguration CreateFreeWaterConfiguration(JsonNode? rawStaticConfig, bool enabled,
        TimeZoneInfo timeZone, IClock clock, int threshold = FreeWaterEligibilityPlanner.DefaultThreshold) =>
        CreateFreeWaterConfiguration(FreeWaterConfigReader.Load(rawStaticConfig), enabled, timeZone, clock, threshold);

    /// <summary>Uses only the validated schedule; invalid config stays disabled with a non-accepting window set.</summary>
    public static FreeWaterHostConfiguration CreateFreeWaterConfiguration(FreeWaterStaticConfig staticConfig, bool enabled,
        TimeZoneInfo timeZone, IClock clock, int threshold = FreeWaterEligibilityPlanner.DefaultThreshold)
    {
        ArgumentNullException.ThrowIfNull(staticConfig);
        ArgumentNullException.ThrowIfNull(timeZone);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentOutOfRangeException.ThrowIfNegative(threshold);
        IReadOnlyList<FreeWaterWindow> windows = staticConfig.Available ? staticConfig.Windows : Array.Empty<FreeWaterWindow>();
        var policy = new FreeWaterGamePolicy(enabled && staticConfig.Available, threshold, windows);
        return new FreeWaterHostConfiguration(policy, timeZone, clock, staticConfig);
    }

    public static BenefitBoxHostConfiguration CreateBenefitBoxConfiguration(
        JsonNode? rawStaticConfig,
        BenefitBoxClaimPolicy? policy,
        IClock clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        return new BenefitBoxHostConfiguration(BenefitBoxConfigReader.Load(rawStaticConfig),
            policy ?? new BenefitBoxClaimPolicy(false), clock);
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

    public static IServiceCollection AddMyGardenWorldAchievements(
        this IServiceCollection services,
        AchievementHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddSingleton(configuration);
        services.AddSingleton(configuration.Config);
        services.AddSingleton(configuration.Policy);
        services.AddSingleton<IGameStateSchema, AchievementGameSchema>();
        services.AddSingleton<IObservationNormalizer, AchievementObservationNormalizer>();
        services.AddSingleton<IActionCatalog, AchievementActionCatalog>();
        services.AddSingleton<IPreconditionEvaluator, AchievementPreconditionEvaluator>();
        services.AddSingleton<IActionVerifier, AchievementVerifier>();
        services.AddSingleton<IStrategy, AchievementStrategy>();
        return services;
    }

    public static IServiceCollection AddMyGardenWorldCollection(
        this IServiceCollection services,
        CollectionHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddSingleton(configuration);
        services.AddSingleton(configuration.Config);
        services.AddSingleton(configuration.Policy);
        services.AddSingleton<IGameStateSchema, CollectionGameSchema>();
        services.AddSingleton<IObservationNormalizer, CollectionObservationNormalizer>();
        services.AddSingleton<IActionCatalog, CollectionActionCatalog>();
        services.AddSingleton<IPreconditionEvaluator, CollectionPreconditionEvaluator>();
        services.AddSingleton<IActionVerifier, CollectionVerifier>();
        services.AddSingleton<IStrategy, CollectionStrategy>();
        return services;
    }

    public static IServiceCollection AddMyGardenWorldDailyTasks(
        this IServiceCollection services,
        DailyTaskHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddSingleton(configuration);
        services.AddSingleton(configuration.Config);
        services.AddSingleton(configuration.Policy);
        services.AddSingleton(configuration.TimeZone);
        services.AddSingleton(configuration.Clock);
        services.AddSingleton<IGameStateSchema, DailyTaskGameSchema>();
        services.AddSingleton<IObservationNormalizer, DailyTaskObservationNormalizer>();
        services.AddSingleton<IActionCatalog, DailyTaskActionCatalog>();
        services.AddSingleton<IPreconditionEvaluator, DailyTaskPreconditionEvaluator>();
        services.AddSingleton<IActionVerifier, DailyTaskVerifier>();
        services.AddSingleton<IStrategy, DailyTaskStrategy>();
        return services;
    }

    public static IServiceCollection AddMyGardenWorldPearlDailyFree(
        this IServiceCollection services,
        PearlDailyFreeHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddSingleton(configuration);
        services.AddSingleton(configuration.Policy);
        services.AddSingleton(configuration.TimeZone);
        services.AddSingleton(configuration.Clock);
        services.AddSingleton<IGameStateSchema, PearlDailyFreeGameSchema>();
        services.AddSingleton<IObservationNormalizer, PearlDailyFreeObservationNormalizer>();
        services.AddSingleton<IActionCatalog, PearlDailyFreeActionCatalog>();
        services.AddSingleton<IPreconditionEvaluator, PearlDailyFreePreconditionEvaluator>();
        services.AddSingleton<IActionVerifier, PearlDailyFreeVerifier>();
        services.AddSingleton<IStrategy, PearlDailyFreeStrategy>();
        return services;
    }

    public static IHost BuildPearlDailyFreeHost(
        string[] args,
        PearlDailyFreeHostConfiguration configuration,
        Action<IServiceCollection> registerWorld)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(registerWorld);
        return HostApplication.BuildWithGame(args, builder =>
        {
            registerWorld(builder.Services);
            builder.Services.AddMyGardenWorldPearlDailyFree(configuration);
        });
    }

    public static IServiceCollection AddMyGardenWorldFreeWater(
        this IServiceCollection services,
        FreeWaterHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddSingleton(configuration);
        services.AddSingleton(configuration.Policy);
        services.AddSingleton(configuration.TimeZone);
        services.AddSingleton(configuration.Clock);
        services.AddSingleton<IGameStateSchema, FreeWaterGameSchema>();
        services.AddSingleton<IObservationNormalizer, FreeWaterObservationNormalizer>();
        services.AddSingleton<IActionCatalog, FreeWaterActionCatalog>();
        services.AddSingleton<IPreconditionEvaluator, FreeWaterPreconditionEvaluator>();
        services.AddSingleton<IActionVerifier, FreeWaterVerifier>();
        services.AddSingleton<IStrategy, FreeWaterStrategy>();
        return services;
    }

    public static IHost BuildFreeWaterHost(
        string[] args,
        FreeWaterHostConfiguration configuration,
        Action<IServiceCollection> registerWorld)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(registerWorld);
        return HostApplication.BuildWithGame(args, builder =>
        {
            registerWorld(builder.Services);
            builder.Services.AddMyGardenWorldFreeWater(configuration);
        });
    }

    public static IServiceCollection AddMyGardenWorldBenefitBox(
        this IServiceCollection services,
        BenefitBoxHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddSingleton(configuration);
        services.AddSingleton(configuration.Config);
        services.AddSingleton(configuration.Policy);
        services.AddSingleton(configuration.Clock);
        services.AddSingleton<IGameStateSchema, BenefitBoxGameSchema>();
        services.AddSingleton<IObservationNormalizer, BenefitBoxObservationNormalizer>();
        services.AddSingleton<IActionCatalog, BenefitBoxActionCatalog>();
        services.AddSingleton<IPreconditionEvaluator, BenefitBoxPreconditionEvaluator>();
        services.AddSingleton<IActionVerifier, BenefitBoxVerifier>();
        services.AddSingleton<IStrategy, BenefitBoxStrategy>();
        return services;
    }

    public static IHost BuildBenefitBoxHost(
        string[] args,
        BenefitBoxHostConfiguration configuration,
        Action<IServiceCollection> registerWorld)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(registerWorld);
        return HostApplication.BuildWithGame(args, builder =>
        {
            registerWorld(builder.Services);
            builder.Services.AddMyGardenWorldBenefitBox(configuration);
        });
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

    public static IHost BuildAchievementHost(
        string[] args,
        AchievementHostConfiguration configuration,
        Action<IServiceCollection> registerWorld)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(registerWorld);
        return HostApplication.BuildWithGame(args, builder =>
        {
            registerWorld(builder.Services);
            builder.Services.AddMyGardenWorldAchievements(configuration);
        });
    }

    public static IHost BuildCollectionHost(
        string[] args,
        CollectionHostConfiguration configuration,
        Action<IServiceCollection> registerWorld)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(registerWorld);
        return HostApplication.BuildWithGame(args, builder =>
        {
            registerWorld(builder.Services);
            builder.Services.AddMyGardenWorldCollection(configuration);
        });
    }

    public static IHost BuildDailyTaskHost(
        string[] args,
        DailyTaskHostConfiguration configuration,
        Action<IServiceCollection> registerWorld)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(registerWorld);
        return HostApplication.BuildWithGame(args, builder =>
        {
            registerWorld(builder.Services);
            builder.Services.AddMyGardenWorldDailyTasks(configuration);
        });
    }
}
