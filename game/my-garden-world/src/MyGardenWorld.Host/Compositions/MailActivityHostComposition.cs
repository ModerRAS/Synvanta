using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.Mail;
using MyGardenWorld.Rules.Mail;

namespace MyGardenWorld.Host;

/// <summary>Explicit caller-supplied inputs for the local-only mail claim.</summary>
public sealed record MailActivityHostConfiguration(MailClaimPreflightPolicy Policy, string AttemptStorePath);

public static class MailActivityHostComposition
{
    /// <summary>
    /// Registers only the local attempt file store and policy. Deliberately does not register IStrategy,
    /// an executor, transport or receipt sender: preflight and receipt evaluation stay read-only and the
    /// claim is never dispatched.
    /// </summary>
    public static IServiceCollection AddMyGardenWorldMailActivity(this IServiceCollection services,
        MailActivityHostConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(configuration.Policy);
        if (string.IsNullOrWhiteSpace(configuration.AttemptStorePath))
            throw new ArgumentException("Attempt store path must not be empty.", nameof(configuration));
        services.AddSingleton(configuration);
        services.RegisterFileStoreOnce(storage => new MailAttemptFileStore(configuration.AttemptStorePath, storage), configuration.AttemptStorePath);
        return services;
    }
}