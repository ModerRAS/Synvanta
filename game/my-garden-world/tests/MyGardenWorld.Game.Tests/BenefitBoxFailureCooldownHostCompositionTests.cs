using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.BenefitBox;
using MyGardenWorld.Host;
using Synvanta.Automation.Contracts.Decisions;

namespace MyGardenWorld.Host.Tests;

public sealed class BenefitBoxFailureCooldownHostCompositionTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mgw-benefit-box-host-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Registration_resolves_store_without_strategy()
    {
        var path = Path.Combine(_directory, "cooldown.json");
        var configuration = new BenefitBoxFailureCooldownHostConfiguration(path);
        var services = new ServiceCollection();
        Assert.Same(services, services.AddMyGardenWorldBenefitBoxFailureCooldown(configuration));
        using var provider = services.BuildServiceProvider();
        Assert.Same(configuration, provider.GetRequiredService<BenefitBoxFailureCooldownHostConfiguration>());
        var store = provider.GetRequiredService<BenefitBoxFailureCooldownStore>();
        Assert.Equal(Path.GetFullPath(path), store.FullPath);
        Assert.Equal(BenefitBoxFailureCooldownFileStatus.Missing, store.Read().Status);
        Assert.Empty(provider.GetServices<IStrategy>());
    }

    [Fact]
    public void Registration_rejects_null_or_blank_paths_without_adding_services()
    {
        var services = new ServiceCollection();
        Assert.Throws<ArgumentNullException>(() => BenefitBoxFailureCooldownHostComposition.AddMyGardenWorldBenefitBoxFailureCooldown(null!, new BenefitBoxFailureCooldownHostConfiguration("a")));
        Assert.Throws<ArgumentNullException>(() => services.AddMyGardenWorldBenefitBoxFailureCooldown(null!));
        Assert.Throws<ArgumentException>(() => services.AddMyGardenWorldBenefitBoxFailureCooldown(new BenefitBoxFailureCooldownHostConfiguration("  ")));
        Assert.Empty(services);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
