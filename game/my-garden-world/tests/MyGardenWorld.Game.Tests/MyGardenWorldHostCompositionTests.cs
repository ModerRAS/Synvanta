using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.SignIn;
using MyGardenWorld.Host;
using MyGardenWorld.Rules.SignIn;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.Runtime;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Contracts.Verification;

namespace MyGardenWorld.Game.Tests;

public sealed class MyGardenWorldHostCompositionTests
{
    private static readonly SignClaimSettings Enabled = new(EnableDailySign: true, EnableGradeRewards: true);

    private sealed class FixedClock : IClock
    {
        public UtcInstant UtcNow { get; } = new(new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero));

        public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default) => Task.Delay(delay, cancellationToken);
    }

    [Fact]
    public void CreateSignConfiguration_uses_readable_static_grades_and_fails_closed_for_missing_or_invalid_tables()
    {
        var clock = new FixedClock();
        var calendar = new FixedOffsetSignBusinessCalendar(TimeSpan.Zero);

        var valid = MyGardenWorldHostComposition.CreateSignConfiguration(SignTestStaticConfig.ValidNode(), Enabled, calendar, clock);
        var missing = MyGardenWorldHostComposition.CreateSignConfiguration(new System.Text.Json.Nodes.JsonObject(), Enabled, calendar, clock);
        var invalid = MyGardenWorldHostComposition.CreateSignConfiguration(SignTestStaticConfig.InvalidGradesNode(), Enabled, calendar, clock);

        Assert.True(valid.Config.IsValid);
        Assert.Equal([7, 14, 28], valid.Config.GradeDays);
        Assert.Same(Enabled, valid.Settings);
        Assert.Same(calendar, valid.Calendar);
        Assert.Same(clock, valid.Clock);
        Assert.False(missing.Config.IsValid);
        Assert.Empty(missing.Config.GradeDays);
        Assert.False(invalid.Config.IsValid);
    }

    [Fact]
    public void AddMyGardenWorldSign_registers_only_sign_ports_and_selected_dependencies()
    {
        var clock = new FixedClock();
        var calendar = new FixedOffsetSignBusinessCalendar(TimeSpan.Zero);
        var configuration = MyGardenWorldHostComposition.CreateSignConfiguration(SignTestStaticConfig.ValidNode(), Enabled, calendar, clock);
        var services = new ServiceCollection();

        services.AddMyGardenWorldSign(configuration);
        using var provider = services.BuildServiceProvider();

        Assert.Same(configuration, provider.GetRequiredService<SignHostConfiguration>());
        Assert.Same(configuration.Config, provider.GetRequiredService<SignConfig>());
        Assert.Same(configuration.Settings, provider.GetRequiredService<SignClaimSettings>());
        Assert.Same(configuration.Calendar, provider.GetRequiredService<ISignBusinessCalendar>());
        Assert.Same(configuration.Clock, provider.GetRequiredService<IClock>());
        Assert.IsType<SignGameSchema>(provider.GetRequiredService<IGameStateSchema>());
        Assert.IsType<SignObservationNormalizer>(provider.GetRequiredService<IObservationNormalizer>());
        Assert.IsType<SignActionCatalog>(provider.GetRequiredService<IActionCatalog>());
        Assert.IsType<SignPreconditionEvaluator>(provider.GetRequiredService<IPreconditionEvaluator>());
        Assert.IsType<SignVerifier>(provider.GetRequiredService<IActionVerifier>());
        Assert.IsType<SignStrategy>(provider.GetRequiredService<IStrategy>());
    }
}
