using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.Mail;
using MyGardenWorld.Host;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class MailAttemptHostCompositionTests
{
    [Fact]
    public void registers_only_configuration_and_store_singleton()
    {
        var services = new ServiceCollection();
        services.AddMyGardenWorldMailAttempt(new MailAttemptHostConfiguration(Path.Combine(Path.GetTempPath(), "mail-attempt.json")));
        using var provider = services.BuildServiceProvider();
        Assert.NotNull(provider.GetService<MailAttemptHostConfiguration>());
        Assert.NotNull(provider.GetService<MailAttemptFileStore>());
    }

    [Fact]
    public void blank_path_rejected() => Assert.Throws<ArgumentException>(() =>
        new ServiceCollection().AddMyGardenWorldMailAttempt(new MailAttemptHostConfiguration(" ")));
}