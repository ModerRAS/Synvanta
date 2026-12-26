using Microsoft.Extensions.Options;

namespace Synvanta.Automation.Host;

public sealed class PersistenceOptions
{
    public const string SectionName = "Persistence";

    public string DatabasePath { get; set; } = "data/synvanta.db";
}

public sealed class PersistenceOptionsValidator : IValidateOptions<PersistenceOptions>
{
    public ValidateOptionsResult Validate(string? name, PersistenceOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (string.IsNullOrWhiteSpace(options.DatabasePath))
        {
            return ValidateOptionsResult.Fail("Persistence.DatabasePath must not be empty.");
        }

        if (string.Equals(options.DatabasePath.Trim(), ":memory:", StringComparison.OrdinalIgnoreCase))
        {
            return ValidateOptionsResult.Fail("Persistence.DatabasePath must be a real database file; ':memory:' is not supported.");
        }

        if (options.DatabasePath.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
        {
            return ValidateOptionsResult.Fail("Persistence.DatabasePath contains invalid path characters.");
        }

        return ValidateOptionsResult.Success;
    }
}
