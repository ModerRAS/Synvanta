using System.Globalization;
using Microsoft.Extensions.Options;

namespace Synvanta.Automation.Runtime;

public sealed class SchedulerOptions
{
    public const string SectionName = "Scheduler";

    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(1);
}

public sealed class SchedulerOptionsValidator : IValidateOptions<SchedulerOptions>
{
    public static readonly TimeSpan MinPollInterval = TimeSpan.FromMilliseconds(50);
    public static readonly TimeSpan MaxPollInterval = TimeSpan.FromMinutes(1);

    public ValidateOptionsResult Validate(string? name, SchedulerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.PollInterval < MinPollInterval || options.PollInterval > MaxPollInterval)
        {
            return ValidateOptionsResult.Fail($"Scheduler.PollInterval must be between {MinPollInterval.ToString("c", CultureInfo.InvariantCulture)} and {MaxPollInterval.ToString("c", CultureInfo.InvariantCulture)}.");
        }

        return ValidateOptionsResult.Success;
    }
}
