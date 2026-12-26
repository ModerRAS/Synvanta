using System.Globalization;
using Microsoft.Extensions.Options;

namespace Synvanta.Automation.Runtime;

public sealed class ActionMaintenanceOptions
{
    public const string SectionName = "Actions";

    public TimeSpan MaintenanceInterval { get; set; } = TimeSpan.FromSeconds(1);

    public TimeSpan StrategyInterval { get; set; } = TimeSpan.FromSeconds(1);
}

public sealed class ActionMaintenanceOptionsValidator : IValidateOptions<ActionMaintenanceOptions>
{
    public static readonly TimeSpan MinInterval = TimeSpan.FromMilliseconds(50);
    public static readonly TimeSpan MaxInterval = TimeSpan.FromMinutes(1);

    public ValidateOptionsResult Validate(string? name, ActionMaintenanceOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.MaintenanceInterval < MinInterval || options.MaintenanceInterval > MaxInterval)
        {
            return ValidateOptionsResult.Fail($"Actions.MaintenanceInterval must be between {MinInterval.ToString("c", CultureInfo.InvariantCulture)} and {MaxInterval.ToString("c", CultureInfo.InvariantCulture)}.");
        }

        if (options.StrategyInterval < MinInterval || options.StrategyInterval > MaxInterval)
        {
            return ValidateOptionsResult.Fail($"Actions.StrategyInterval must be between {MinInterval.ToString("c", CultureInfo.InvariantCulture)} and {MaxInterval.ToString("c", CultureInfo.InvariantCulture)}.");
        }

        return ValidateOptionsResult.Success;
    }
}
