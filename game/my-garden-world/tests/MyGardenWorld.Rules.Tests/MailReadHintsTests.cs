using System.Text.Json.Nodes;
using MyGardenWorld.Rules.Mail;

namespace MyGardenWorld.Rules.Tests;

public sealed class MailReadHintsTests
{
    private static JsonObject Parse(string json) => JsonNode.Parse(json)!.AsObject();

    private static MailTemplateConfig Config() => MailTemplateConfigReader.Create(
        [Parse("""{"id":10,"key":"$userRefund","hours":24}"""), Parse("""{"id":11,"key":"$normal","hours":48}""")],
        [
            Parse("""{"id":1,"mail":10,"items":[[2,25],[1,100]]}"""),
            Parse("""{"id":2,"mail":10,"items":[[2,5]]}"""),
            Parse("""{"id":3,"mail":11,"items":[[1,10]]}"""),
            Parse("""{"id":4,"items":[[2,999]]}"""),
        ]);

    [Fact]
    public void Reward_rows_are_grouped_by_mail_and_optional_absent_rows_are_ignored()
    {
        var config = Config();
        Assert.True(config.Available);
        Assert.Equal(2, config.TemplateCount);
        Assert.Equal(3, config.TemplateItems[10].Count);
        Assert.Equal([25d, 100d, 5d], config.TemplateItems[10].Select(static item => item.Count));
        Assert.Equal([2L, 1L, 2L], config.TemplateItems[10].Select(static item => item.ItemId));
        Assert.Equal([1L], config.TemplateItems[11].Select(static item => item.ItemId));
        Assert.False(config.TemplateItems.ContainsKey(999));

        var malformed = MailTemplateConfigReader.Create(
            [Parse("""{"id":10,"key":"$normal","hours":24}""")],
            [Parse("""{"mail":10,"items":[[2,1]]}"""), Parse("""{"mail":"bad","items":[[2,1]]}""")]);
        Assert.False(malformed.Available);
        Assert.Equal("mail-reward-config-row-invalid", malformed.Error);
        var negative = MailTemplateConfigReader.Create(
            [Parse("""{"id":10,"key":"$normal","hours":24}""")],
            [Parse("""{"mail":10,"items":[[2,-1]]}""")]);
        Assert.False(negative.Available);
        Assert.Equal("mail-reward-config-item-invalid", negative.Error);
    }

    [Fact]
    public void Expiry_prefers_valid_server_time_then_read_delete_then_template_hours()
    {
        var config = Config();
        var server = Parse("""{"eTime":"2027-01-01T00:00:00Z","cTime":1700000000,"tmpId":10,"isRead":true,"rTime":1700000000,"readDelHours":1}""");
        var resolved = MailExpiryResolver.Resolve(server, config);
        Assert.Equal(1798761600000L, resolved.ExpiresAtUnixMs);
        Assert.Equal(MailExpiryResolver.ServerTimeSource, resolved.Source);
        Assert.Null(resolved.Issue);

        var numeric = MailExpiryResolver.Resolve(Parse("""{"eTime":1800000000}"""), config);
        Assert.Equal(1800000000000L, numeric.ExpiresAtUnixMs);
        Assert.Equal(MailExpiryResolver.ServerTimeSource, numeric.Source);

        var read = MailExpiryResolver.Resolve(Parse("""{"cTime":1700000000,"tmpId":10,"isRead":true,"rTime":1700000000,"readDelHours":24}"""), config);
        Assert.Equal(1700000000000L + 86_400_000L, read.ExpiresAtUnixMs);
        Assert.Equal(MailExpiryResolver.ReadDeleteSource, read.Source);

        var fallback = MailExpiryResolver.Resolve(Parse("""{"cTime":1700000000,"tmpId":10}"""), config);
        Assert.Equal(1700000000000L + 86_400_000L, fallback.ExpiresAtUnixMs);
        Assert.Equal(MailExpiryResolver.TemplateHoursSource, fallback.Source);

        var unknown = MailExpiryResolver.Resolve(Parse("""{"cTime":1700000000,"tmpId":10}"""));
        Assert.False(unknown.Resolved);
        Assert.Equal("mail-expiry-unknown", unknown.Issue);

        var invalid = MailExpiryResolver.Resolve(Parse("""{"eTime":"not-a-date","cTime":1700000000,"tmpId":10,"isRead":true,"rTime":1700000000,"readDelHours":24}"""), config);
        Assert.False(invalid.Resolved);
        Assert.Equal("mail-expiry-server-time-invalid", invalid.Issue);
        Assert.Null(invalid.ExpiresAtUnixMs);
    }

    [Fact]
    public void Experience_estimate_uses_positive_item_two_from_mail_then_falls_back_to_c_rwd_groups()
    {
        var config = Config();
        var inline = Parse("""{"tmpId":10,"items":[[2,10],[1,100],[2,5.5],[2,-4],["bad",3]]}""");
        var estimated = MailExperienceEstimator.Estimate(inline, config);
        Assert.Equal(15.5, estimated.EstimatedExperience);
        Assert.Equal(MailExperienceEstimator.MailItemsSource, estimated.Source);

        var fallback = MailExperienceEstimator.Estimate(Parse("""{"tmpId":10,"items":[[1,100],[2,0],[2,-4]]}"""), config);
        Assert.Equal(30d, fallback.EstimatedExperience);
        Assert.Equal(MailExperienceEstimator.TemplateGroupsSource, fallback.Source);

        var none = MailExperienceEstimator.Estimate(Parse("""{"tmpId":11,"items":[[1,100]]}"""), config);
        Assert.Equal(0d, none.EstimatedExperience);
        Assert.Equal(MailExperienceEstimator.NoneSource, none.Source);

        var withoutConfig = MailExperienceEstimator.Estimate(Parse("""{"tmpId":10,"items":[[1,100]]}"""));
        Assert.Equal(0d, withoutConfig.EstimatedExperience);
        Assert.Equal(MailExperienceEstimator.NoneSource, withoutConfig.Source);
    }
}
