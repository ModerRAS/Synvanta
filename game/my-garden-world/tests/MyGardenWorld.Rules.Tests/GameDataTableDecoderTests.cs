using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using MyGardenWorld.Rules.Configuration;
using MyGardenWorld.Rules.Protocol;

namespace MyGardenWorld.Rules.Tests;

public sealed class GameDataTableDecoderTests
{
    private const string Key = "27";

    private static string Encrypt(string text, string key = Key) => GameTextCodec.Encode(text, key);

    private static string JsonText(JsonNode? node) => node?.ToJsonString(new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) ?? "null";

    private static JsonObject BuildMainConfig()
    {
        var colMap = """
            {"id":"J","name":"K","flag":"L","encoded":"Q","json":"R","count":"P","nested":"N","$":"id"}
            """;
        var defaults = """{"K":"DefaultName","P":77}""";
        return new JsonObject
        {
            [Encrypt("c_test")] = new JsonObject
            {
                ["a"] = Key,
                ["f"] = 1,
                ["m"] = Encrypt(colMap),
                ["c"] = new JsonObject { ["P"] = 1, ["Q"] = 3, ["R"] = 4 },
                ["list"] = new JsonArray(new JsonObject
                {
                    ["d"] = Encrypt(defaults),
                    ["v"] = new JsonObject
                    {
                        ["1"] = new JsonObject
                        {
                            ["J"] = 53,
                            ["K"] = "Rose",
                            ["L"] = true,
                            ["Q"] = Encrypt("秘密花园"),
                            ["R"] = Encrypt("""{"level":3,"name":"幼苗"}"""),
                            ["P"] = 68,
                            ["N"] = new JsonObject { ["a"] = 62, ["b"] = new JsonArray(56, "x", 9) },
                            ["Z"] = 999,
                        },
                        ["2"] = new JsonObject { ["J"] = 55 },
                        ["-1"] = new JsonObject { ["P"] = 66 },
                    },
                }),
            },
        };
    }

    private static JsonObject BuildFormulaConfig(bool hasFormulaFlag)
    {
        var table = new JsonObject
        {
            ["a"] = Key,
            ["colMap"] = new JsonObject { ["id"] = "J", ["neg"] = "7", ["$"] = "id" },
            ["list"] = new JsonArray(new JsonObject
            {
                ["v"] = new JsonObject
                {
                    ["-1"] = new JsonObject { ["7"] = 10 },
                },
            }),
        };
        if (hasFormulaFlag)
        {
            table["f"] = 1;
        }

        return new JsonObject { [Encrypt("c_t")] = table };
    }

    [Fact]
    public void DecryptCharCodes_handles_bracketless_and_bracketed_arrays_and_rejects_bad_input()
    {
        const string vector = "48,89,62,36,30,16,25";
        Assert.Equal("G.ISign", GameDataTableDecoder.DecryptCharCodes(vector));
        Assert.Equal("G.ISign", GameDataTableDecoder.DecryptCharCodes(" [" + vector + "] "));
        Assert.Equal("秘密花园", GameDataTableDecoder.DecryptCharCodes(Encrypt("秘密花园"), Key));
        Assert.Equal(string.Empty, GameDataTableDecoder.DecryptCharCodes("  "));
        Assert.Equal(string.Empty, GameDataTableDecoder.DecryptCharCodes(null));
        Assert.Throws<FormatException>(() => GameDataTableDecoder.DecryptCharCodes("not char codes"));
        Assert.Throws<FormatException>(() => GameDataTableDecoder.DecryptCharCodes("[1] trailing"));
    }

    [Fact]
    public void MaybeDecodeJson_decrypts_json_strings_and_falls_back_to_the_original_value()
    {
        var encoded = JsonValue.Create(Encrypt("""{"a":1,"text":"花园"}"""));
        var decoded = GameDataTableDecoder.MaybeDecodeJson(encoded, Key);
        Assert.Equal("""{"a":1,"text":"花园"}""", JsonText(decoded));

        var objectValue = new JsonObject { ["raw"] = true };
        var unchangedObject = GameDataTableDecoder.MaybeDecodeJson(objectValue, Key);
        Assert.True(JsonNode.DeepEquals(objectValue, unchangedObject));
        Assert.NotSame(objectValue, unchangedObject);

        var invalid = JsonValue.Create("not encrypted json");
        Assert.Equal("not encrypted json", GameDataTableDecoder.MaybeDecodeJson(invalid, Key)!.GetValue<string>());
        Assert.Equal("not encrypted json", GameDataTableDecoder.MaybeDecodeJson(invalid, string.Empty)!.GetValue<string>());
        Assert.Null(GameDataTableDecoder.MaybeDecodeJson(null, Key));
    }

    [Fact]
    public void DecodeRows_decodes_delta_numbers_nested_values_encrypted_fields_defaults_and_row_ids()
    {
        var config = BuildMainConfig();
        var table = GameDataTableDecoder.FindTable(config, "c_test");
        var rows = GameDataTableDecoder.DecodeRows(table, "c_test");

        Assert.Equal(3, rows.Count);
        Assert.Equal("""{"id":1,"name":"Rose","flag":true,"encoded":"秘密花园","json":{"level":3,"name":"幼苗"},"count":10,"nested":{"a":6,"b":[0,"x",9]}}""", JsonText(rows[0]));
        Assert.Equal("""{"id":2,"name":"DefaultName","count":77}""", JsonText(rows[1]));
        Assert.Equal("""{"name":"DefaultName","count":10,"id":-1}""", JsonText(rows[2]));
    }

    [Fact]
    public void DecodeRows_abs_normalized_delta_for_negative_meta_row_only_when_formula_flag_is_truthy()
    {
        var withFlag = GameDataTableDecoder.FindTable(BuildFormulaConfig(true), "c_t");
        var withoutFlag = GameDataTableDecoder.FindTable(BuildFormulaConfig(false), "c_t");

        var flaggedRows = GameDataTableDecoder.DecodeRows(withFlag, "c_t");
        var unflaggedRows = GameDataTableDecoder.DecodeRows(withoutFlag, "c_t");

        Assert.Equal("""{"neg":9,"id":-1}""", JsonText(flaggedRows[0]));
        Assert.Equal("""{"neg":11,"id":-1}""", JsonText(unflaggedRows[0]));
    }

    [Fact]
    public void DecodeRows_uses_configured_id_field_and_falls_back_to_string_ids_when_missing()
    {
        var config = new JsonObject
        {
            [Encrypt("c_custom")] = new JsonObject
            {
                ["a"] = Key,
                ["colMap"] = new JsonObject { ["uid"] = "U", ["$"] = "uid" },
                ["list"] = new JsonArray(new JsonObject
                {
                    ["v"] = new JsonObject { ["7"] = new JsonObject { ["U"] = "hello" } },
                }),
            },
            ["plain"] = new JsonObject
            {
                ["colMap"] = new JsonObject { ["name"] = "K" },
                ["list"] = new JsonArray(new JsonObject
                {
                    ["v"] = new JsonObject { ["abc"] = new JsonObject { ["K"] = "plain" } },
                }),
            },
        };

        var all = GameDataTableDecoder.DecodeAll(config);
        var custom = all.Single(table => table.Name == "c_custom");
        var plain = all.Single(table => table.Name == "plain");

        Assert.Equal("""{"uid":"hello","id":7}""", JsonText(custom.Rows[0]));
        Assert.Equal("""{"name":"plain","id":"abc"}""", JsonText(plain.Rows[0]));
    }

    [Fact]
    public void FindTable_and_DecodeAll_resolve_encrypted_and_plain_names_and_return_empty_for_missing()
    {
        var config = BuildMainConfig();
        config["plain"] = new JsonObject
        {
            ["colMap"] = new JsonObject { ["name"] = "K" },
            ["list"] = new JsonArray(new JsonObject
            {
                ["v"] = new JsonObject { ["1"] = new JsonObject { ["K"] = "plain" } },
            }),
        };

        var found = GameDataTableDecoder.FindTable(config, "c_test");
        var all = GameDataTableDecoder.DecodeAll(config);

        Assert.NotNull(found);
        Assert.Equal(["c_test", "plain"], all.Select(table => table.Name));
        Assert.Null(GameDataTableDecoder.FindTable(config, "missing"));
        Assert.Empty(GameDataTableDecoder.DecodeRows(null, "c_test"));
        Assert.Empty(GameDataTableDecoder.DecodeRows(new JsonObject { ["a"] = Key }, "c_test"));
    }

    [Fact]
    public void DecodeRows_uses_zero_row_delta_for_non_numeric_row_ids_with_a_numeric_prefix()
    {
        var table = new JsonObject
        {
            ["a"] = Key,
            ["colMap"] = new JsonObject { ["option"] = "P" },
            ["list"] = new JsonArray(new JsonObject
            {
                ["v"] = new JsonObject
                {
                    ["1011_8"] = new JsonObject { ["P"] = new JsonObject { ["wire"] = 100 } },
                },
            }),
        };

        var rows = GameDataTableDecoder.DecodeRows(table, "c_guide");

        Assert.Equal("""{"option":{"wire":65},"id":"1011_8"}""", JsonText(rows[0]));
    }
}