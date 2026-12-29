using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.Mail;

namespace MyGardenWorld.Host;

/// <summary>Explicit caller-supplied inputs for the local-only mail attempt ledger.</summary>
public sealed record MailAttemptHostConfiguration(string AttemptStorePath);

public static class MailAttemptHostComposition
{
    /// <summary>
    /// Registers only the local attempt file store and configuration. Deliberately does not register IStrategy,
    /// an executor, transport or receipt sender: reservation, pending, confirmation, unknown lock and rejection
    /// stay local and no mail request is ever dispatched.
    /// </summary>
    public static IServiceCollection AddMyGardenWorldMailAttempt(this IServiceCollection services,
        MailAttemptHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.AttemptStorePath))
            throw new ArgumentException("Attempt store path must not be empty.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(storage => new MailAttemptFileStore(configuration.AttemptStorePath, storage), configuration.AttemptStorePath);
        return services;
    }
}