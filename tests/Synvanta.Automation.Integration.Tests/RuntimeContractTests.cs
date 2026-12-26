using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Runtime;

namespace Synvanta.Automation.Integration.Tests;

public sealed class RuntimeContractTests
{
    private static readonly UtcInstant Now = new(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));

    [Fact]
    public void Ready_report_with_all_checks_ready_is_live_and_ready()
    {
        var report = RuntimeHealthReport.Create(
            "instance",
            RuntimeLifecycleState.Ready,
            RuntimeHealthStatus.Healthy,
            Now,
            [new RuntimeReadinessCheck("host.lifecycle", true)],
            "ready");

        Assert.True(report.IsLive);
        Assert.True(report.IsReady);
        Assert.Equal(RuntimeHealthStatus.Healthy, report.Status);
    }

    [Fact]
    public void Unready_check_prevents_readiness_without_hiding_liveness()
    {
        var report = RuntimeHealthReport.Create(
            "instance",
            RuntimeLifecycleState.Ready,
            RuntimeHealthStatus.Healthy,
            Now,
            [new RuntimeReadinessCheck("host.lifecycle", false, "still checking")],
            "degraded");

        Assert.True(report.IsLive);
        Assert.False(report.IsReady);
    }

    [Theory]
    [InlineData(RuntimeLifecycleState.Created, false, false)]
    [InlineData(RuntimeLifecycleState.Starting, true, false)]
    [InlineData(RuntimeLifecycleState.Recovering, true, false)]
    [InlineData(RuntimeLifecycleState.Stopping, true, false)]
    [InlineData(RuntimeLifecycleState.Stopped, false, false)]
    public void Non_ready_states_are_never_reported_as_ready(
        RuntimeLifecycleState state,
        bool expectedLive,
        bool expectedReady)
    {
        var report = RuntimeHealthReport.Create(
            "instance",
            state,
            RuntimeHealthStatus.Healthy,
            Now,
            [new RuntimeReadinessCheck("host.lifecycle", true)],
            null);

        Assert.Equal(expectedLive, report.IsLive);
        Assert.Equal(expectedReady, report.IsReady);
    }

    [Fact]
    public void Checks_are_copied_when_the_report_is_created()
    {
        var checks = new List<RuntimeReadinessCheck> { new("host.lifecycle", true) };
        var report = RuntimeHealthReport.Create(
            "instance",
            RuntimeLifecycleState.Ready,
            RuntimeHealthStatus.Healthy,
            Now,
            checks,
            null);

        checks.Clear();

        Assert.Single(report.Checks);
        Assert.True(report.IsReady);
    }

    [Fact]
    public void UtcInstant_normalizes_offsets_and_truncates_to_microseconds()
    {
        var local = new DateTimeOffset(2026, 1, 1, 8, 0, 0, TimeSpan.FromHours(8)).AddTicks(19);
        var instant = new UtcInstant(local);

        Assert.Equal(TimeSpan.Zero, instant.Value.Offset);
        Assert.Equal(0, instant.Value.Ticks % 10);
        Assert.Equal(local.UtcDateTime.AddTicks(-(local.UtcDateTime.Ticks % 10)), instant.Value.UtcDateTime);
    }

    [Fact]
    public void UtcInstant_FromUtc_requires_utc_kind()
    {
        Assert.Throws<ArgumentException>(() => UtcInstant.FromUtc(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Local)));
        Assert.Equal(TimeSpan.Zero, UtcInstant.FromUtc(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)).Value.Offset);
    }
}
