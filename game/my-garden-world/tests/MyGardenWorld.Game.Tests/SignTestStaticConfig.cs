using System.Text.Json.Nodes;

namespace MyGardenWorld.Game.Tests;

internal static class SignTestStaticConfig
{
    public const string Valid = """
        {
          "c_sign": {
            "colMap": {
              "id": "id",
              "$grade": "$grade",
              "$gradeReward": "$gradeReward",
              "$": "id"
            },
            "list": [{
              "v": {
                "-1": {
                  "id": -1,
                  "$grade": [7, 14, 28],
                  "$gradeReward": [[7, 10], [100, 10], [1, 10]]
                }
              }
            }]
          }
        }
        """;

    public const string InvalidGrades = """
        {
          "c_sign": {
            "colMap": {
              "id": "id",
              "$grade": "$grade",
              "$": "id"
            },
            "list": [{
              "v": {
                "1": {"id": 1},
                "-1": {"id": -1, "$grade": [7, 7, 28]}
              }
            }]
          }
        }
        """;

    public static JsonNode ValidNode() => JsonNode.Parse(Valid)!;

    public static JsonNode InvalidGradesNode() => JsonNode.Parse(InvalidGrades)!;
}
