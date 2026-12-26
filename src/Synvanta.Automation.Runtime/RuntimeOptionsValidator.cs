using System.Globalization;
using Microsoft.Extensions.Options;

namespace Synvanta.Automation.Runtime;

public sealed class RuntimeOptionsValidator : IValidateOptions<RuntimeOptions>
{
    public const int MaxInstanceNameLength = 64;
    public static readonly TimeSpan MinShutdownTimeout = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan MaxShutdownTimeout = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan MinHealthCheckInterval = TimeSpan.FromMilliseconds(100);
    public static readonly TimeSpan MaxHealthCheckInterval = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan MinRunDuration = TimeSpan.FromMilliseconds(100);
    public static readonly TimeSpan MaxRunDuration = TimeSpan.FromHours(24);

    public ValidateOptionsResult Validate(string? name, RuntimeOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();
        ValidateInstanceName(options.InstanceName, failures);
        ValidateRange("ShutdownTimeout", options.ShutdownTimeout, MinShutdownTimeout, MaxShutdownTimeout, required: true, failures);
        ValidateRange("HealthCheckInterval", options.HealthCheckInterval, MinHealthCheckInterval, MaxHealthCheckInterval, required: true, failures);
        ValidateRange("RunDuration", options.RunDuration, MinRunDuration, MaxRunDuration, required: false, failures);

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }

    private static void ValidateInstanceName(string? instanceName, List<string> failures)
    {
        const string key = "Runtime.InstanceName";
        if (string.IsNullOrWhiteSpace(instanceName))
        {
            failures.Add($"{key} must not be empty.");
            return;
        }

        if (instanceName.Length > MaxInstanceNameLength)
        {
            failures.Add($"{key} must be at most {MaxInstanceNameLength} characters long.");
        }

        if (!string.Equals(instanceName, instanceName.Trim(), StringComparison.Ordinal))
        {
            failures.Add($"{key} must not have leading or trailing whitespace.");
        }

        if (instanceName.Any(char.IsControl))
        {
            failures.Add($"{key} must not contain control characters.");
        }
    }

    private static void ValidateRange(
        string propertyName,
        TimeSpan? value,
        TimeSpan minimum,
        TimeSpan maximum,
        bool required,
        List<string> failures)
    {
        if (value is null)
        {
            if (required)
            {
                failures.Add(RangeMessage(propertyName, minimum, maximum));
            }

            return;
        }

        if (value < minimum || value > maximum)
        {
            failures.Add(RangeMessage(propertyName, minimum, maximum));
        }
    }

    private static string RangeMessage(string propertyName, TimeSpan minimum, TimeSpan maximum)
    {
        return $"Runtime.{propertyName} must be between {minimum.ToString("c", CultureInfo.InvariantCulture)} and {maximum.ToString("c", CultureInfo.InvariantCulture)}.";
    }
}
