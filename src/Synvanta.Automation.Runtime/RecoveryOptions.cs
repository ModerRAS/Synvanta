using System.Globalization;
using Microsoft.Extensions.Options;

namespace Synvanta.Automation.Runtime;

public sealed class RecoveryOptions
{
    public const string SectionName = "Recovery";

    public TimeSpan RetryInterval { get; set; } = TimeSpan.FromSeconds(1);
}

public sealed class RecoveryOptionsValidator : IValidateOptions<RecoveryOptions>
{
    public static readonly TimeSpan MinRetryInterval = TimeSpan.FromMilliseconds(100);
    public static readonly TimeSpan MaxRetryInterval = TimeSpan.FromMinutes(1);

    public ValidateOptionsResult Validate(string? name, RecoveryOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.RetryInterval < MinRetryInterval || options.RetryInterval > MaxRetryInterval)
        {
            return ValidateOptionsResult.Fail($"Recovery.RetryInterval must be between {MinRetryInterval.ToString("c", CultureInfo.InvariantCulture)} and {MaxRetryInterval.ToString("c", CultureInfo.InvariantCulture)}.");
        }

        return ValidateOptionsResult.Success;
    }
}
