using System.Text.Json.Nodes;
using MyGardenWorld.Rules.BenefitBox;

namespace MyGardenWorld.Rules.Tests;

public sealed class BenefitBoxRulesTests
{
    private static BenefitBoxConfig Config() => BenefitBoxConfigReader.Create([
        new JsonObject { ["id"] = -1, ["$boxMax"] = 4, ["$boxCd"] = 60, ["$rwdType"] = new JsonArray(1, 2) },
        new JsonObject { ["id"] = 1, ["type"] = 1, ["items"] = new JsonArray(1, 12) },
    ]);

    private static JsonObject Sync(long drawCnt, JsonNode? reset) => new()
    {
        ["benefitBoxTot"] = new JsonObject
        {
            ["benefitBox"] = new JsonObject { ["drawCnt"] = drawCnt, ["resetCntTime"] = reset },
        },
    };

    [Fact]
    public void Config_uses_c_benefitBox_metadata_and_documented_defaults_when_missing_or_invalid()
    {
        var config = Config();
        Assert.True(config.Available);
        Assert.Equal(4, config.BoxMax);
        Assert.Equal(60, config.BoxCdSeconds);
        Assert.Equal([1d, 2d], config.RewardTypes);

        Assert.False(BenefitBoxConfigReader.Load(null).Available);
        Assert.Equal(8, BenefitBoxConfigReader.Load(null).BoxMax);
        Assert.Equal(3600, BenefitBoxConfigReader.Load(null).BoxCdSeconds);
        var fallback = BenefitBoxConfigReader.Create([
            new JsonObject { ["id"] = -1, ["$boxMax"] = 0, ["$boxCd"] = "bad", ["$rwdType"] = new JsonArray("x", 3) },
        ]);
        Assert.True(fallback.Available);
        Assert.Equal(8, fallback.BoxMax);
        Assert.Equal(3600, fallback.BoxCdSeconds);
        Assert.Equal([3d], fallback.RewardTypes);
        Assert.False(BenefitBoxConfigReader.Create([]).Available);
    }

    [Fact]
    public void Lazy_accumulation_reports_available_box_and_next_generation_without_mutating_sync()
    {
        const long resetMs = 1_700_000_000_000L;
        var now = resetMs + 150_000L;
        var sync = Sync(1, resetMs / 1000);
        var before = sync.ToJsonString();
        var status = BenefitBoxStatusReader.Read(sync, Config(), now);
        Assert.True(status.LedgerKnown);
        Assert.Equal(BenefitBoxStatusReader.PhaseKnown, status.Phase);
        Assert.Equal(1, status.DrawCnt);
        Assert.Equal(3, status.AvailableCount);
        Assert.Equal(resetMs + 120_000L, status.ResetAtUnixMs);
        Assert.Equal(resetMs + 180_000L, status.NextBoxAtUnixMs);
        Assert.Equal(30d, status.SecondsToNextBox);
        Assert.False(status.CappedAtMax);
        Assert.Equal(before, sync.ToJsonString());

        var capped = BenefitBoxStatusReader.Read(Sync(4, resetMs), Config(), now);
        Assert.True(capped.CappedAtMax);
        Assert.Equal(4, capped.AvailableCount);
        Assert.Null(capped.NextBoxAtUnixMs);
        Assert.Null(capped.SecondsToNextBox);

        var longElapsed = BenefitBoxStatusReader.Read(Sync(1, resetMs), Config(), resetMs + 1_000_000L);
        Assert.Equal(4, longElapsed.AvailableCount);
        Assert.True(longElapsed.CappedAtMax);
    }

    [Fact]
    public void Missing_or_malformed_ledger_fields_and_invalid_clock_are_unknown_with_no_writes()
    {
        const long resetMs = 1_700_000_000_000L;
        var invalidLedgers = new JsonNode?[]
        {
            null, new JsonArray(), new JsonObject(),
            Sync(-1, resetMs), Sync(1, null), Sync(1, "bad"),
            new JsonObject { ["benefitBoxTot"] = new JsonObject { ["benefitBox"] = new JsonObject { ["drawCnt"] = 1 } } },
            new JsonObject { ["benefitBoxTot"] = new JsonObject { ["benefitBox"] = new JsonObject { ["drawCnt"] = 1.5, ["resetCntTime"] = resetMs } } },
            new JsonObject { ["benefitBoxTot"] = new JsonObject { ["benefitBox"] = new JsonObject { ["drawCnt"] = "1", ["resetCntTime"] = resetMs } } },
        };
        foreach (var invalid in invalidLedgers)
        {
            var status = BenefitBoxStatusReader.Read(invalid, Config(), resetMs);
            Assert.False(status.LedgerKnown);
            Assert.Equal(BenefitBoxStatusReader.PhaseUnknown, status.Phase);
            Assert.NotNull(status.Reason);
            Assert.Equal(0, status.AvailableCount);
        }
        var invalidClock = BenefitBoxStatusReader.Read(Sync(1, resetMs), Config(), 0);
        Assert.Equal(BenefitBoxStatusReader.ReasonClockInvalid, invalidClock.Reason);
    }
}
