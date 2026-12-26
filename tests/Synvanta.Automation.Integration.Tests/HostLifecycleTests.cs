using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Runtime;
using Synvanta.Automation.Host;
using Synvanta.Automation.Runtime;
using Synvanta.Automation.TestSupport;

namespace Synvanta.Automation.Integration.Tests;

public sealed class HostLifecycleTests
{
    [Fact]
    public void Colon_style_command_line_configuration_binds_to_runtime_options()
    {
        using var database = new TemporaryDatabase();
        using var host = HostApplication.Build(
        [
            "--Runtime:InstanceName=colon-test",
            "--Runtime:RunDuration=00:00:00.250",
            "--Runtime:HealthCheckInterval=00:00:00.100",
            "--database", database.Path,
        ]);

        var options = host.Services.GetRequiredService<IOptions<RuntimeOptions>>().Value;
        Assert.Equal("colon-test", options.InstanceName);
        Assert.Equal(TimeSpan.FromMilliseconds(250), options.RunDuration);
        Assert.Equal(TimeSpan.FromMilliseconds(100), options.HealthCheckInterval);
    }

    [Fact]
    public async Task Host_builds_then_runs_through_graceful_stop_with_consistent_health()
    {
        using var database = new TemporaryDatabase();
        using var host = HostApplication.Build(["--instance-name", "lifecycle-test", "--health-interval", "00:00:00.100", "--database", database.Path]);
        var health = host.Services.GetRequiredService<IRuntimeHealth>();
        var observed = new List<RuntimeHealthReport>();
        var gate = new object();
        EventHandler<RuntimeHealthReport> handler = (_, report) =>
        {
            lock (gate)
            {
                observed.Add(report);
            }
        };
        health.Updated += handler;

        try
        {
            var created = health.Current;
            Assert.Equal(RuntimeLifecycleState.Created, created.State);
            Assert.Equal(RuntimeHealthStatus.Unknown, created.Status);
            Assert.False(created.IsLive);
            Assert.False(created.IsReady);
            Assert.Equal("lifecycle-test", created.InstanceName);
            Assert.False(Assert.Single(created.Checks).IsReady);

            using (var startTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5)))
            {
                await host.StartAsync(startTimeout.Token);
            }

            var ready = health.Current;
            Assert.Equal(RuntimeLifecycleState.Ready, ready.State);
            Assert.Equal(RuntimeHealthStatus.Healthy, ready.Status);
            Assert.True(ready.IsLive);
            Assert.True(ready.IsReady);
            Assert.All(ready.Checks, static check => Assert.True(check.IsReady));

            using (var stopTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5)))
            {
                await host.StopAsync(stopTimeout.Token);
            }

            var stopped = health.Current;
            Assert.Equal(RuntimeLifecycleState.Stopped, stopped.State);
            Assert.Equal(RuntimeHealthStatus.Unhealthy, stopped.Status);
            Assert.False(stopped.IsLive);
            Assert.False(stopped.IsReady);

            RuntimeLifecycleState[] states;
            int countAfterStop;
            lock (gate)
            {
                states = observed.Select(static report => report.State).ToArray();
                countAfterStop = observed.Count;
            }

            var startingIndex = Array.IndexOf(states, RuntimeLifecycleState.Starting);
            var readyIndex = Array.IndexOf(states, RuntimeLifecycleState.Ready);
            var stoppingIndex = Array.IndexOf(states, RuntimeLifecycleState.Stopping);
            var stoppedIndex = Array.IndexOf(states, RuntimeLifecycleState.Stopped);
            Assert.True(
                startingIndex >= 0 && readyIndex > startingIndex && stoppingIndex > readyIndex && stoppedIndex > stoppingIndex,
                $"Unexpected lifecycle order: {string.Join(", ", states)}.");

            await Task.Delay(TimeSpan.FromMilliseconds(300), TestContext.Current.CancellationToken);
            int countLater;
            lock (gate)
            {
                countLater = observed.Count;
            }

            Assert.Equal(countAfterStop, countLater);
        }
        finally
        {
            health.Updated -= handler;
        }
    }

    [Fact]
    public async Task Host_with_run_duration_stops_automatically()
    {
        using var database = new TemporaryDatabase();
        using var host = HostApplication.Build(
        [
            "--instance-name", "auto-stop-test",
            "--health-interval", "00:00:00.100",
            "--run-for", "00:00:00.250",
            "--database", database.Path,
        ]);
        var health = host.Services.GetRequiredService<IRuntimeHealth>();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        await host.RunAsync(timeout.Token);

        Assert.False(timeout.IsCancellationRequested);
        Assert.Equal(RuntimeLifecycleState.Stopped, health.Current.State);
        Assert.False(health.Current.IsLive);
        Assert.False(health.Current.IsReady);
    }

    [Fact]
    public void Invalid_health_interval_is_rejected_before_the_host_starts()
    {
        var exception = Assert.Throws<OptionsValidationException>(() => HostApplication.Build(["--health-interval", "00:00:00.050"]));
        Assert.Contains(exception.Failures, failure => failure.Contains("Runtime.HealthCheckInterval", StringComparison.Ordinal));
    }

    [Fact]
    public void Invalid_instance_name_is_rejected_before_the_host_starts()
    {
        var exception = Assert.Throws<OptionsValidationException>(() => HostApplication.Build(["--instance-name", "   "]));
        Assert.Contains(exception.Failures, failure => failure.Contains("Runtime.InstanceName", StringComparison.Ordinal));
    }

    [Fact]
    public void Malformed_duration_is_reported_as_a_configuration_failure()
    {
        var exception = Assert.Throws<OptionsValidationException>(() => HostApplication.Build(["--run-for", "not-a-duration"]));
        Assert.Contains(exception.Failures, failure => failure.Contains("RunDuration", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Background_heartbeat_uses_injected_clock_and_stops_on_cancellation()
    {
        var start = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
        var clock = new ManualClock(start);
        using var database = new TemporaryDatabase();
        using var host = HostApplication.Build(
            ["--instance-name", "clock-test", "--health-interval", "00:00:10", "--database", database.Path],
            builder => builder.Services.AddSingleton<IClock>(clock));
        var health = host.Services.GetRequiredService<IRuntimeHealth>();
        var heartbeat = new TaskCompletionSource<RuntimeHealthReport>(TaskCreationOptions.RunContinuationsAsynchronously);
        EventHandler<RuntimeHealthReport> handler = (_, report) =>
        {
            if (report.ObservedAt.Value > start)
            {
                heartbeat.TrySetResult(report);
            }
        };
        health.Updated += handler;

        try
        {
            await host.StartAsync(TestContext.Current.CancellationToken);
            Assert.Equal(RuntimeLifecycleState.Ready, health.Current.State);
            Assert.Equal(new UtcInstant(start), health.Current.ObservedAt);

            await clock.WaitForWaiterAsync(TimeSpan.FromSeconds(3));
            clock.Advance(TimeSpan.FromSeconds(10));
            var report = await heartbeat.Task.WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);

            Assert.Equal(RuntimeLifecycleState.Ready, report.State);
            Assert.Equal(new UtcInstant(start.AddSeconds(10)), report.ObservedAt);
            Assert.True(report.IsReady);
            Assert.Equal(report.ObservedAt, health.Current.ObservedAt);

            await host.StopAsync(TestContext.Current.CancellationToken);
            Assert.Equal(RuntimeLifecycleState.Stopped, health.Current.State);
            Assert.False(health.Current.IsLive);
        }
        finally
        {
            health.Updated -= handler;
        }
    }
}
