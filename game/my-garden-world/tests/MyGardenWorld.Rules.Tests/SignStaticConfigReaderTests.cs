using System.Text.Json.Nodes;
using MyGardenWorld.Rules.SignIn;

namespace MyGardenWorld.Rules.Tests;

public sealed class SignStaticConfigReaderTests
{
    private const string RawFixture = """
        {
          "c_sign": {
            "colMap": {
              "id": "id",
              "rewards": "rewards",
              "rewards_seven": "rewards_seven",
              "$grade": "$grade",
              "$gradeReward": "$gradeReward",
              "$circleDays": "$circleDays",
              "$newEndDay": "$newEndDay",
              "$circleEndDay": "$circleEndDay",
              "$": "id"
            },
            "list": [{
              "v": {
                "2": {"id": 2, "rewards": [[1, 20]]},
                "1": {"id": 1, "rewards": [[7, 30], [1002, 2]], "rewards_seven": [[7, 10]]},
                "7": {"id": 7, "rewards": []},
                "3": {"id": 3, "rewards": [11, 5]},
                "1.5": {"id": 1.5, "rewards": [[7, 1]]},
                "bad": {"id": "bad", "rewards": [[7, 1]]},
                "-1": {
                  "id": -1,
                  "$grade": [7, 14, 21, 28],
                  "$gradeReward": [[7, 60], [[1002, 100], [1, 5]], [1001, 100], [1, 100]],
                  "$circleDays": 30,
                  "$newEndDay": 30,
                  "$circleEndDay": 60
                }
              }
            }]
          }
        }
        """;

    private static SignStaticConfig ReadFixture() => SignStaticConfigReader.Read(JsonNode.Parse(RawFixture));

    private static JsonObject ConfigWithGrade(JsonNode? grade, JsonNode? gradeReward = null, bool includeGrade = true)
    {
        var meta = new JsonObject { ["id"] = -1 };
        if (includeGrade && grade is not null)
        {
            meta["$grade"] = grade.DeepClone();
        }

        if (gradeReward is not null)
        {
            meta["$gradeReward"] = gradeReward.DeepClone();
        }

        var table = new JsonObject
        {
            ["colMap"] = new JsonObject
            {
                ["id"] = "id",
                ["rewards"] = "rewards",
                ["$grade"] = "$grade",
                ["$gradeReward"] = "$gradeReward",
                ["$"] = "id",
            },
            ["list"] = new JsonArray(new JsonObject
            {
                ["v"] = new JsonObject
                {
                    ["1"] = new JsonObject { ["id"] = 1, ["rewards"] = new JsonArray(new JsonArray(7, 30)) },
                    ["-1"] = meta,
                },
            }),
        };
        return new JsonObject { ["c_sign"] = table };
    }

    [Fact]
    public void Read_parses_tiers_rewards_and_metadata_into_fail_closed_planner_config()
    {
        var config = ReadFixture();

        Assert.True(config.Available);
        Assert.Equal([1, 2, 3], config.DailyTiers.Select(tier => tier.Day));
        Assert.Equal([new SignReward(7, 30), new SignReward(1002, 2)], config.DailyTiers[0].Rewards);
        Assert.Equal(new SignReward(7, 30), config.DailyTiers[0].PrimaryReward);
        Assert.Equal([new SignReward(1, 20)], config.DailyTiers[1].Rewards);
        Assert.Equal([new SignReward(11, 5)], config.DailyTiers[2].Rewards);

        Assert.Equal([0, 1, 2, 3], config.GradeTiers.Select(tier => tier.GradeIndex));
        Assert.Equal([7, 14, 21, 28], config.GradeTiers.Select(tier => tier.ThresholdDay));
        Assert.Equal([new SignReward(7, 60)], config.GradeTiers[0].Rewards);
        Assert.Equal([new SignReward(1002, 100), new SignReward(1, 5)], config.GradeTiers[1].Rewards);
        Assert.Equal([new SignReward(1001, 100)], config.GradeTiers[2].Rewards);
        Assert.Equal([new SignReward(1, 100)], config.GradeTiers[3].Rewards);
        Assert.True(config.GradeConfigValid);

        Assert.Equal(30, config.CircleDays);
        Assert.Equal(30, config.NewEndDay);
        Assert.Equal(60, config.CircleEndDay);
        Assert.Equal(1, config.PatchCostItemId);
        Assert.False(config.PatchEnables);

        var planner = config.ToPlannerConfig();
        Assert.NotNull(planner);
        Assert.True(planner.IsValid);
        Assert.Equal([7, 14, 21, 28], planner.GradeDays);
    }

    [Fact]
    public void Read_accepts_numeric_string_thresholds_and_missing_grade_rewards_without_inventing_items()
    {
        var withStrings = SignStaticConfigReader.Read(ConfigWithGrade(JsonNode.Parse("""["7","14"]""")));
        var withoutRewards = SignStaticConfigReader.Read(ConfigWithGrade(JsonNode.Parse("[7, 14]")));

        Assert.True(withStrings.GradeConfigValid);
        Assert.Equal([7, 14], withStrings.GradeTiers.Select(tier => tier.ThresholdDay));
        Assert.True(withStrings.ToPlannerConfig()!.IsValid);
        Assert.True(withoutRewards.GradeConfigValid);
        Assert.All(withoutRewards.GradeTiers, tier => Assert.Empty(tier.Rewards));
        Assert.All(withoutRewards.GradeTiers, tier => Assert.Null(tier.PrimaryReward));
        Assert.True(withoutRewards.ToPlannerConfig()!.IsValid);
    }

    [Theory]
    [InlineData("[7, 7]")]
    [InlineData("[14, 7]")]
    [InlineData("[0, 7]")]
    [InlineData("[-1, 7]")]
    [InlineData("[7.5, 14]")]
    [InlineData("[7, \"x\", 14]")]
    [InlineData("[7, null, 14]")]
    [InlineData("[]")]
    public void Read_marks_malformed_grade_thresholds_invalid_and_planner_fails_closed(string gradeJson)
    {
        var config = SignStaticConfigReader.Read(ConfigWithGrade(JsonNode.Parse(gradeJson)));

        Assert.True(config.Available);
        Assert.False(config.GradeConfigValid);
        var planner = config.ToPlannerConfig();
        Assert.NotNull(planner);
        Assert.False(planner.IsValid);
    }

    [Fact]
    public void Read_marks_available_table_without_meta_grade_as_invalid_planner_config()
    {
        var config = SignStaticConfigReader.Read(ConfigWithGrade(null, includeGrade: false));

        Assert.True(config.Available);
        Assert.False(config.GradeConfigValid);
        Assert.Empty(config.GradeTiers);
        Assert.Equal([1], config.DailyTiers.Select(tier => tier.Day));
        Assert.False(config.ToPlannerConfig()!.IsValid);
    }

    [Fact]
    public void Read_returns_unavailable_config_for_missing_empty_or_malformed_static_table()
    {
        var missing = SignStaticConfigReader.Read(new JsonObject());
        var nullInput = SignStaticConfigReader.Read(null);
        var emptyRows = SignStaticConfigReader.Read(JsonNode.Parse("""{"c_sign":{"colMap":{"id":"id"},"list":[]}}"""));
        var malformed = SignStaticConfigReader.Read(JsonNode.Parse("""{"c_sign":{"list":"not-an-array"}}"""));

        foreach (var config in new[] { missing, nullInput, emptyRows, malformed })
        {
            Assert.False(config.Available);
            Assert.Empty(config.DailyTiers);
            Assert.Empty(config.GradeTiers);
            Assert.Null(config.ToPlannerConfig());
            Assert.False(config.PatchEnables);
        }
    }
}
