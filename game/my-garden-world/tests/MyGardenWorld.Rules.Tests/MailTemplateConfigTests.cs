using System.Text.Json.Nodes;
using MyGardenWorld.Rules.Mail;

namespace MyGardenWorld.Rules.Tests;

public sealed class MailTemplateConfigTests
{
    private static JsonObject Row(long id, string key, double hours = 168) => new()
    {
        ["id"] = id,
        ["key"] = key,
        ["hours"] = hours,
    };

    private static MailTemplateConfig Config() => MailTemplateConfigReader.Create([
        new JsonObject { ["id"] = -1 },
        Row(10, "$userRefund", 24),
        Row(11, "$normal", 48),
        new JsonObject { ["id"] = 12, ["key"] = "$noHours" },
    ]);

    private static JsonObject Mail(long tmpId, string tmpKey = "$normal", long msId = 501) => new()
    {
        ["msId"] = msId,
        ["tmpId"] = tmpId,
        ["tmpKey"] = tmpKey,
        ["items"] = new JsonArray(new JsonArray(JsonValue.Create(1), JsonValue.Create(5))),
    };

    [Fact]
    public void Config_reads_template_count_hours_and_refund_ids_strictly()
    {
        var config = Config();
        Assert.True(config.Available);
        Assert.Equal(3, config.TemplateCount);
        Assert.Equal([10L], config.RefundTemplateIds);
        Assert.Equal(24d, config.HoursByTemplate[10]);
        Assert.Equal(48d, config.HoursByTemplate[11]);
        Assert.Equal(0d, config.HoursByTemplate[12]);

        Assert.False(MailTemplateConfigReader.Load(null).Available);
        Assert.Equal("mail-config-table-missing", MailTemplateConfigReader.Load(null).Error);
        Assert.False(MailTemplateConfigReader.Create([]).Available);
        Assert.False(MailTemplateConfigReader.Create([Row(10, "a"), Row(10, "b")]).Available);
        Assert.False(MailTemplateConfigReader.Create([new JsonObject { ["id"] = -2, ["key"] = "bad", ["hours"] = 1 }]).Available);
        Assert.False(MailTemplateConfigReader.Create([new JsonObject { ["id"] = "10", ["key"] = "bad", ["hours"] = 1 }]).Available);
    }

    [Fact]
    public void Inventory_uses_refund_templates_only_when_available_and_reports_unknown_template_without_claiming()
    {
        var config = Config();
        var sync = new JsonObject
        {
            ["mailTot"] = new JsonArray(
                Mail(10, msId: 501),
                Mail(11, msId: 502),
                new JsonObject
                {
                    ["msId"] = 503,
                    ["items"] = new JsonArray(new JsonArray(JsonValue.Create(1), JsonValue.Create(5))),
                }),
        };

        var scanned = MailInventoryScanner.Scan(sync, config);
        Assert.True(scanned.ListKnown);
        Assert.True(scanned.TemplateRefundCheckApplied);
        Assert.False(scanned.ClaimEligibilitySupported);
        Assert.Equal("mail-refund-or-negative", scanned.Items.Single(static item => item.Identity.Key == "501:0").ExclusionReason);
        Assert.Null(scanned.Items.Single(static item => item.Identity.Key == "502:0").ExclusionReason);
        Assert.Equal("mail-template-unknown", scanned.Items.Single(static item => item.Identity.Key == "503:0").ExclusionReason);
        Assert.Equal(["502:0"], scanned.LocallyNotExcludedIdentities.Select(static id => id.Key));

        var noConfig = MailInventoryScanner.Scan(sync);
        Assert.False(noConfig.TemplateRefundCheckApplied);
        Assert.Equal(3, noConfig.Items.Count);
        Assert.All(noConfig.Items, static item => Assert.Null(item.ExclusionReason));
    }
}
