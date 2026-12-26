using System.Globalization;
using Microsoft.Extensions.Options;

namespace Synvanta.Automation.Runtime;

public sealed class ObservationPollingOptions
{
    public const string SectionName = "ObservationPolling";

    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(1);
}

public sealed class ObservationPollingOptionsValidator : IValidateOptions<ObservationPollingOptions>
{
    public static readonly TimeSpan MinPollInterval = TimeSpan.FromMilliseconds(100);
    public static readonly TimeSpan MaxPollInterval = TimeSpan.FromMinutes(5);

    public ValidateOptionsResult Validate(string? name, ObservationPollingOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.PollInterval < MinPollInterval || options.PollInterval > MaxPollInterval)
        {
            return ValidateOptionsResult.Fail(
                $"ObservationPolling.PollInterval must be between {MinPollInterval.ToString("c", CultureInfo.InvariantCulture)} and {MaxPollInterval.ToString("c", CultureInfo.InvariantCulture)}.");
        }

        return ValidateOptionsResult.Success;
    }
}
