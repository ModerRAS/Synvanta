using System.Text.Json.Nodes;
using MyGardenWorld.Rules.Mail;

namespace MyGardenWorld.Rules.Tests;

public sealed class MailInventoryTests
{
    private static JsonObject Mail(long? msId = null, long? allId = null) 
    {
        var mail = new JsonObject { ["items"] = new JsonArray(new JsonArray(JsonValue.Create(1), JsonValue.Create(10))), ["tmpKey"] = "reward" };
        if (msId is { } id) mail["msId"] = id;
        if (allId is { } all) mail["allId"] = all;
        return mail;
    }

    private static JsonObject Sync(JsonNode tot) => new() { ["mailTot"] = tot };

    [Fact]
    public void Scan_extracts_list_mailall_map_dedups_action_identity_and_normalizes_allid()
    {
        var list = new JsonArray(
            Mail(msId: 101),
            Mail(msId: 101),
            Mail(msId: 10, allId: 5),
            Mail(msId: 102));
        var all = new JsonArray(Mail(msId: 101), Mail(msId: 103));
        var map = new JsonObject { ["one"] = Mail(msId: 104), ["dup"] = Mail(msId: 103) };
        var report = MailInventoryScanner.Scan(Sync(new JsonObject { ["list"] = list, ["mailAll"] = all, ["map"] = map }));

        Assert.True(report.ListKnown);
        Assert.True(report.ScanOnly);
        Assert.False(report.RequestAttempted);
        Assert.False(report.WritesSupported);
        Assert.False(report.ClaimEligibilitySupported);
        Assert.Equal("scan-observed", report.Phase);
        Assert.Empty(report.Reasons);
        Assert.Equal(["101:0", "0:5", "102:0", "103:0", "104:0"], report.Items.Select(static item => item.Identity.Key));
        Assert.Equal(["101:0", "0:5", "102:0", "103:0", "104:0"], report.LocallyNotExcludedIdentities.Select(static id => id.Key));
        Assert.All(report.Items, static item =>
        {
            Assert.True(item.IdentityValid);
            Assert.Equal("inspect-only", item.Decision);
            Assert.Null(item.ExclusionReason);
        });
    }

    [Fact]
    public void Scan_skips_local_exclusions_without_claiming_eligibility()
    {
        var deleted = Mail(msId: 201); deleted["isDel"] = true;
        var picked = Mail(msId: 202); picked["isPick"] = true;
        var noItems = Mail(msId: 203); noItems["items"] = new JsonArray();
        var payment = Mail(msId: 204); payment["price"] = 0;
        var refundKey = Mail(msId: 205); refundKey["tmpKey"] = "Mail_Refund_x";
        var negative = Mail(msId: 206); negative["items"] = new JsonArray(new JsonArray(JsonValue.Create(1), JsonValue.Create(-2)));
        var badItem = Mail(msId: 207); badItem["items"] = new JsonArray(new JsonArray(JsonValue.Create("x"), JsonValue.Create(1)));
        var badFlag = Mail(msId: 208); badFlag["isDel"] = "true";
        var good = Mail(msId: 209);
        var badIdentity = Mail();
        badIdentity["msId"] = 0; badIdentity["allId"] = 0;
        var report = MailInventoryScanner.Scan(Sync(new JsonArray(deleted, picked, noItems, payment, refundKey, negative, badItem, badFlag, good, badIdentity)));

        Assert.True(report.ListKnown);
        Assert.Equal(["mail-deleted", "mail-already-picked", "mail-no-attachment", "mail-requires-payment", "mail-refund-or-negative", "mail-refund-or-negative", "mail-item-invalid", "mail-flags-invalid", null, "mail-identity-invalid"], report.Items.Select(static item => item.ExclusionReason));
        Assert.Equal(["209:0"], report.LocallyNotExcludedIdentities.Select(static id => id.Key));
        Assert.False(report.WritesSupported);
        Assert.False(report.ClaimEligibilitySupported);
        Assert.Null(report.Items.Single(static item => item.Identity.Key == "209:0").ExclusionReason);
        Assert.False(report.Items[^1].IdentityValid);
        Assert.Equal("skip", report.Items[^1].Decision);
    }

    [Fact]
    public void Scan_accepts_alias_or_identical_roots_and_blocks_conflicts_or_malformed_sources()
    {
        var alias = MailInventoryScanner.Scan(new JsonObject { ["$mailTot"] = new JsonArray(Mail(msId: 301)) });
        Assert.True(alias.ListKnown);
        Assert.Equal(["301:0"], alias.LocallyNotExcludedIdentities.Select(static id => id.Key));

        var same = new JsonObject { ["mailTot"] = new JsonArray(Mail(msId: 302)) };
        var both = new JsonObject { ["mailTot"] = same["mailTot"]!.DeepClone(), ["$mailTot"] = same["mailTot"]!.DeepClone() };
        Assert.True(MailInventoryScanner.Scan(both).ListKnown);
        both["$mailTot"] = new JsonArray();
        var conflict = MailInventoryScanner.Scan(both);
        Assert.False(conflict.ListKnown);
        Assert.Equal("mail-tot-roots-conflict", Assert.Single(conflict.Reasons));

        Assert.Equal("mail-list-unavailable", Assert.Single(MailInventoryScanner.Scan(new JsonObject()).Reasons));
        Assert.Equal("mail-list-shape-invalid", Assert.Single(MailInventoryScanner.Scan(Sync(new JsonObject { ["list"] = "bad" })).Reasons));
        Assert.Equal("mail-list-unavailable", Assert.Single(MailInventoryScanner.Scan(Sync(new JsonObject())).Reasons));
        Assert.Equal("mail-entry-invalid", Assert.Single(MailInventoryScanner.Scan(Sync(new JsonArray(JsonValue.Create("bad")))).Reasons));
        var empty = MailInventoryScanner.Scan(Sync(new JsonArray()));
        Assert.True(empty.ListKnown);
        Assert.Empty(empty.Items);
    }
}
