using FsCheck;
using FsCheck.Xunit;
using Synvanta.Automation.Runtime;

namespace Synvanta.Automation.Integration.Tests;

public sealed class RuntimeOptionsValidatorTests
{
    private readonly RuntimeOptionsValidator _validator = new();

    [Fact]
    public void Defaults_are_valid()
    {
        Assert.True(_validator.Validate(null, new RuntimeOptions()).Succeeded);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Blank_instance_name_is_rejected(string instanceName)
    {
        var result = Validate(options => options.InstanceName = instanceName);
        Assert.False(result.Succeeded);
        AssertFailureContains(result, "Runtime.InstanceName");
    }

    [Fact]
    public void Overlong_instance_name_is_rejected()
    {
        var result = Validate(options => options.InstanceName = new string('a', RuntimeOptionsValidator.MaxInstanceNameLength + 1));
        Assert.False(result.Succeeded);
        AssertFailureContains(result, "Runtime.InstanceName");
    }

    [Theory]
    [InlineData(" padded ")]
    [InlineData("line\nbreak")]
    public void Unclean_instance_name_is_rejected(string instanceName)
    {
        var result = Validate(options => options.InstanceName = instanceName);
        Assert.False(result.Succeeded);
        AssertFailureContains(result, "Runtime.InstanceName");
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(999)]
    [InlineData(300001)]
    public void Shutdown_timeout_outside_bounds_is_rejected(int milliseconds)
    {
        var result = Validate(options => options.ShutdownTimeout = TimeSpan.FromMilliseconds(milliseconds));
        Assert.False(result.Succeeded);
        AssertFailureContains(result, "Runtime.ShutdownTimeout");
    }

    [Theory]
    [InlineData(1000)]
    [InlineData(15000)]
    [InlineData(300000)]
    public void Shutdown_timeout_inside_bounds_is_accepted(int milliseconds)
    {
        var result = Validate(options => options.ShutdownTimeout = TimeSpan.FromMilliseconds(milliseconds));
        Assert.True(result.Succeeded);
    }

    [Theory]
    [InlineData(99)]
    [InlineData(300001)]
    public void Health_check_interval_outside_bounds_is_rejected(int milliseconds)
    {
        var result = Validate(options => options.HealthCheckInterval = TimeSpan.FromMilliseconds(milliseconds));
        Assert.False(result.Succeeded);
        AssertFailureContains(result, "Runtime.HealthCheckInterval");
    }

    [Theory]
    [InlineData(100)]
    [InlineData(300000)]
    public void Health_check_interval_inside_bounds_is_accepted(int milliseconds)
    {
        var result = Validate(options => options.HealthCheckInterval = TimeSpan.FromMilliseconds(milliseconds));
        Assert.True(result.Succeeded);
    }

    [Theory]
    [InlineData(99)]
    [InlineData(86400001)]
    public void Run_duration_outside_bounds_is_rejected(int milliseconds)
    {
        var result = Validate(options => options.RunDuration = TimeSpan.FromMilliseconds(milliseconds));
        Assert.False(result.Succeeded);
        AssertFailureContains(result, "Runtime.RunDuration");
    }

    [Theory]
    [InlineData(100)]
    [InlineData(86400000)]
    public void Run_duration_inside_bounds_is_accepted(int milliseconds)
    {
        var result = Validate(options => options.RunDuration = TimeSpan.FromMilliseconds(milliseconds));
        Assert.True(result.Succeeded);
    }

    [Fact]
    public void Unset_run_duration_is_accepted()
    {
        Assert.True(Validate(options => options.RunDuration = null).Succeeded);
    }

    [Property(MaxTest = 200, QuietOnSuccess = true)]
    public bool Shutdown_timeouts_in_valid_whole_second_range_are_accepted(int seconds)
    {
        if (seconds is < 1 or > 300)
        {
            return true;
        }

        var result = _validator.Validate(null, new RuntimeOptions { ShutdownTimeout = TimeSpan.FromSeconds(seconds) });
        return result.Succeeded;
    }

    [Fact]
    public void Multiple_invalid_values_are_all_reported()
    {
        var result = Validate(options =>
        {
            options.InstanceName = " ";
            options.ShutdownTimeout = TimeSpan.Zero;
            options.HealthCheckInterval = TimeSpan.Zero;
            options.RunDuration = TimeSpan.Zero;
        });
        Assert.False(result.Succeeded);
        AssertFailureContains(result, "Runtime.InstanceName");
        AssertFailureContains(result, "Runtime.ShutdownTimeout");
        AssertFailureContains(result, "Runtime.HealthCheckInterval");
        AssertFailureContains(result, "Runtime.RunDuration");
    }

    private Microsoft.Extensions.Options.ValidateOptionsResult Validate(Action<RuntimeOptions> mutate)
    {
        var options = new RuntimeOptions();
        mutate(options);
        return _validator.Validate(null, options);
    }

    private static void AssertFailureContains(Microsoft.Extensions.Options.ValidateOptionsResult result, string expected)
    {
        Assert.Contains(result.Failures ?? [], failure => failure.Contains(expected, StringComparison.Ordinal));
    }
}
