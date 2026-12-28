using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Host;
using MyGardenWorld.Rules.MaterialShop;
using Synvanta.Automation.Contracts.Decisions;

namespace MyGardenWorld.Host.Tests;

public sealed class MaterialShopHostCompositionTests
{
    private static MaterialShopStaticConfig Config() => MaterialShopConfigReader.Create([
        JsonNode.Parse("""{"id":-1,"$frTimes":3,"$autoRefreshCd":9000}""")!.AsObject(),
        JsonNode.Parse("""{"id":10001,"items":[[1401,1]],"costs":[11,3200],"bLimit":["1"],"sort":1,"unlock_lvl":1}""")!.AsObject(),
    ]);

    [Fact]
    public void Registration_resolves_policy_without_strategy_and_disabled_policy_blocks_preflight()
    {
        var policy = new MaterialShopCyclePolicy(false, false, false, null);
        var services = new ServiceCollection();
        Assert.Same(services, services.AddMyGardenWorldMaterialShop(policy));
        using var provider = services.BuildServiceProvider();
        var resolved = provider.GetRequiredService<MaterialShopCyclePolicy>();
        Assert.Same(policy, resolved);
        Assert.Empty(provider.GetServices<IStrategy>());
        var report = MaterialShopCyclePlanner.Preflight(null, Config(), resolved, 1, TimeZoneInfo.Utc);
        Assert.True(report.PreflightOnly);
        Assert.False(report.WritesSupported);
        Assert.Equal(MaterialShopCyclePlanner.PhaseBlocked, report.Phase);
        Assert.Equal(["material-shop-disabled"], report.Reasons);
    }

    [Fact]
    public void Registration_rejects_null_arguments_without_adding_services()
    {
        var services = new ServiceCollection();
        Assert.Throws<ArgumentNullException>(() => MaterialShopHostComposition.AddMyGardenWorldMaterialShop(null!, new MaterialShopCyclePolicy(false, false, false, null)));
        Assert.Throws<ArgumentNullException>(() => services.AddMyGardenWorldMaterialShop(null!));
        Assert.Empty(services);
    }
}
