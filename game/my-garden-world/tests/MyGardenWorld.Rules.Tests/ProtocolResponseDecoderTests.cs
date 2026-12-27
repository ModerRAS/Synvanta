using System.Text.Json.Nodes;
using MyGardenWorld.Rules.Protocol;

namespace MyGardenWorld.Rules.Tests;

public sealed class ProtocolResponseDecoderTests
{
    private const string Source = """
        mo.DS.setSingle("G.IRoot", {id:0,name:1,when:"2:Date",child:"3:IChild",optional:"4:INumMap",flags:"5:string[]",counts:"6:{[key:string]:number}",byId:"7:{[id:number]:number}",record:"8:{[uid: number]:number}",absent:9});
        mo.DS.setSingle("G.IMapObjects", {children:"0:{[key:string]:IChild}"});
        mo.DS.setSingle("G.IChild", {nestedId:0,label:"1:string",when:"2:Date"});
        mo.DS.setSingle("G.Sub.IRoot", {id:0,child:"1:IChildSub"});
        mo.DS.setSingle("G.Sub.IChildSub", {value:0,when:"1:Date"});
        """;

    private static ProtocolResponseDecoder CreateDecoder() => new(ProtocolSchemaCompiler.Compile(Source));

    [Fact]
    public void Decodes_object_fields_recursively_resolves_relative_child_schema_and_preserves_untyped_values()
    {
        var decoder = CreateDecoder();
        var raw = JsonNode.Parse("""
            {"0":42,"1":"garden","2":1798365600000,"3":{"0":7,"1":"kid","2":0},"4":{"uid":1,"x":2},"5":[1,"2",3],"6":{"a":1,"b":2},"7":{"10":3},"8":{"9":4},"extra":"ignored"}
            """);

        var decoded = decoder.DecodeValue(raw, "G.IRoot");

        var expected = JsonNode.Parse("""
            {"id":42,"name":"garden","when":"2026-12-27T10:00:00.000Z","child":{"nestedId":7,"label":"kid","when":"1970-01-01T00:00:00.000Z"},"optional":{"uid":1,"x":2},"flags":[1,"2",3],"counts":{"a":1,"b":2},"byId":{"10":3},"record":{"9":4}}
            """);
        Assert.True(JsonNode.DeepEquals(expected, decoded), decoded?.ToJsonString());
        Assert.Null(decoded!["absent"]);
        Assert.Null(decoded["extra"]);
    }

    [Fact]
    public void Resolves_unqualified_nested_schema_against_the_enclosing_schemas_namespace()
    {
        var decoder = CreateDecoder();
        var raw = JsonNode.Parse("""{"0":1,"1":{"0":9,"1":1798365600000}}""");

        var decoded = decoder.DecodeValue(raw, "G.Sub.IRoot");

        var expected = JsonNode.Parse("""{"id":1,"child":{"value":9,"when":"2026-12-27T10:00:00.000Z"}}""");
        Assert.True(JsonNode.DeepEquals(expected, decoded), decoded?.ToJsonString());
    }

    [Fact]
    public void Decodes_map_values_using_their_element_schema_without_touching_keys()
    {
        var decoder = CreateDecoder();
        var raw = JsonNode.Parse("""{"0":{"first":{"0":1,"1":"one"},"second":{"0":2,"1":"two","2":1798365600000}}}""");

        var decoded = decoder.DecodeValue(raw, "G.IMapObjects");

        var expected = JsonNode.Parse("""{"children":{"first":{"nestedId":1,"label":"one"},"second":{"nestedId":2,"label":"two","when":"2026-12-27T10:00:00.000Z"}}}""");
        Assert.True(JsonNode.DeepEquals(expected, decoded), decoded?.ToJsonString());
    }

    [Fact]
    public void Leaves_unknown_schemas_inummap_nested_map_definitions_and_invalid_shapes_unchanged()
    {
        var decoder = CreateDecoder();
        var raw = JsonNode.Parse("""{"0":{"nested":true},"array":[1,2]}""");

        var unknown = decoder.DecodeValue(raw, "G.Unknown");
        var numberMap = decoder.DecodeValue(raw, "INumMap");
        var nestedMap = decoder.DecodeValue(raw!["0"], "{[key:string]:{x:number}}");
        var invalidShape = decoder.DecodeValue(raw!["array"], "G.IChild");
        var invalidMap = decoder.DecodeValue(raw!["array"], "{[key:string]:number}");

        Assert.True(JsonNode.DeepEquals(raw, unknown));
        Assert.True(JsonNode.DeepEquals(raw, numberMap));
        Assert.True(JsonNode.DeepEquals(raw!["0"], nestedMap));
        Assert.True(JsonNode.DeepEquals(raw["array"], invalidShape));
        Assert.True(JsonNode.DeepEquals(raw["array"], invalidMap));
    }

    [Theory]
    [InlineData("number")]
    [InlineData("string")]
    [InlineData("boolean")]
    [InlineData("any")]
    [InlineData("number | '*'")]
    public void Leaves_unsupported_or_primitive_declared_types_as_raw_values(string type)
    {
        var decoder = CreateDecoder();
        var raw = JsonNode.Parse("""{"keep":"me"}""");

        var decoded = decoder.DecodeValue(raw, type);

        Assert.True(JsonNode.DeepEquals(raw, decoded));
    }

    [Fact]
    public void Date_decoding_converts_numeric_milliseconds_and_preserves_other_shapes()
    {
        var decoder = CreateDecoder();

        Assert.Equal("2026-12-27T10:00:00.000Z", decoder.DecodeValue(JsonValue.Create(1798365600000L), "Date")!.GetValue<string>());
        Assert.Equal("2026-12-27T10:00:00.500Z", decoder.DecodeValue(JsonValue.Create(1798365600500L), "Date")!.GetValue<string>());
        Assert.Equal("2026-12-27", decoder.DecodeValue(JsonValue.Create("2026-12-27"), "Date")!.GetValue<string>());
        Assert.Equal(10000000000000000L, decoder.DecodeValue(JsonValue.Create(10000000000000000L), "Date")!.GetValue<long>());
    }

    [Fact]
    public void Resolves_every_type_form_like_the_old_protocol_codec()
    {
        Assert.Equal("number", ProtocolResponseDecoder.ResolveType("number"));
        Assert.Equal("string", ProtocolResponseDecoder.ResolveType("string", "G.Sub"));
        Assert.Equal("Date", ProtocolResponseDecoder.ResolveType("Date", "G.Sub"));
        Assert.Equal("INumMap", ProtocolResponseDecoder.ResolveType("INumMap"));
        Assert.Equal("{[key:string]:number}", ProtocolResponseDecoder.ResolveType("{[key:string]:number}", "G.Sub"));
        Assert.Equal("G.Sub.IChild[]", ProtocolResponseDecoder.ResolveType("IChild[]", "G.Sub"));
        Assert.Equal("G.Other.IChild[]", ProtocolResponseDecoder.ResolveType("G.Other.IChild[]", "G.Sub"));
        Assert.Equal("G.Sub.IChild", ProtocolResponseDecoder.ResolveType("IChild", "G.Sub"));
        Assert.Null(ProtocolResponseDecoder.ResolveType(null, "G.Sub"));
    }

    [Fact]
    public void Decode_frame_reads_obfuscated_schema_name_decodes_value_and_exposes_envelope_metadata()
    {
        var decoder = CreateDecoder();
        var frame = new JsonObject
        {
            ["v"] = JsonNode.Parse("""{"0":5,"1":"name","2":1798365600000}"""),
            ["d"] = GameTextCodec.Encode("G.IRoot"),
            ["m"] = "boom",
            ["r"] = 1798365600123L,
            ["t"] = 1798365600456L,
        };

        var decoded = decoder.DecodeFrame(frame);

        var expected = JsonNode.Parse("""{"id":5,"name":"name","when":"2026-12-27T10:00:00.000Z"}""");
        Assert.True(JsonNode.DeepEquals(expected, decoded.Value), decoded.Value?.ToJsonString());
        Assert.Equal("G.IRoot", decoded.SchemaName);
        Assert.Equal("boom", decoded.ErrorMessage);
        Assert.Equal(1798365600123L, decoded.ReceivedUnixMs);
        Assert.Equal(1798365600456L, decoded.ResponseUnixMs);
    }

    [Fact]
    public void Decode_frame_without_schema_or_with_null_value_returns_raw_value_and_optional_error()
    {
        var decoder = CreateDecoder();
        var raw = JsonNode.Parse("""{"v":{"0":5},"m":"failure","r":10,"t":11}""");

        var withoutSchema = decoder.DecodeFrame(raw);
        var nullValue = decoder.DecodeFrame(new JsonObject { ["v"] = null, ["d"] = GameTextCodec.Encode("G.IRoot"), ["m"] = "", ["r"] = 1, ["t"] = 2 });

        Assert.True(JsonNode.DeepEquals(raw!["v"], withoutSchema.Value));
        Assert.Null(withoutSchema.SchemaName);
        Assert.Equal("failure", withoutSchema.ErrorMessage);
        Assert.Equal(10L, withoutSchema.ReceivedUnixMs);
        Assert.Equal(11L, withoutSchema.ResponseUnixMs);
        Assert.Null(nullValue.Value);
        Assert.Null(nullValue.SchemaName);
        Assert.Null(nullValue.ErrorMessage);
        Assert.Equal(1L, nullValue.ReceivedUnixMs);
        Assert.Equal(2L, nullValue.ResponseUnixMs);
    }

    [Fact]
    public void Text_codec_matches_old_javascript_reference_vector_and_round_trips()
    {
        Assert.Equal("[48,89,62,36,30,16,25]", GameTextCodec.Encode("G.ISign"));
        Assert.Equal("G.ISign", GameTextCodec.Decode("[48,89,62,36,30,16,25]"));
        const string text = "G.ISign花朵";
        Assert.Equal(text, GameTextCodec.Decode(GameTextCodec.Encode(text)));
        Assert.Throws<FormatException>(() => GameTextCodec.Decode("not-json"));
        Assert.Throws<FormatException>(() => GameTextCodec.Decode("null"));
    }

    [Fact]
    public void Decodes_the_actual_sign_schema_shape_from_compiled_game_schema_declaration()
    {
        var schemas = ProtocolSchemaCompiler.Compile("""
            mo.DS.setSingle("G.ISign", {uid:0,totSign:1,cycle:2,bTime_cycle:"3:Date",doneCount:4,patches:5,lTime:"6:Date",recordIdxOfSeven:7,lTime_seven:"8:Date",uTime:"9:Date",cTime:"10:Date",pTime:"11:Date",pTdyCnt:12,gradeRecord:13,ext:"100:ISignExt"});
            mo.DS.setSingle("G.ISignExt", {signMap:0,signIds:1});
            """);
        var decoder = new ProtocolResponseDecoder(schemas);
        var raw = JsonNode.Parse("""{"0":42,"1":7,"2":1,"3":0,"4":14,"5":[0,1],"6":1798365600000,"7":2,"8":0,"9":0,"10":0,"11":0,"12":3,"13":[0,1],"100":{"0":{},"1":[]}}""");

        var decoded = decoder.DecodeValue(raw, "G.ISign");

        var expected = JsonNode.Parse("""{"uid":42,"totSign":7,"cycle":1,"bTime_cycle":"1970-01-01T00:00:00.000Z","doneCount":14,"patches":[0,1],"lTime":"2026-12-27T10:00:00.000Z","recordIdxOfSeven":2,"lTime_seven":"1970-01-01T00:00:00.000Z","uTime":"1970-01-01T00:00:00.000Z","cTime":"1970-01-01T00:00:00.000Z","pTime":"1970-01-01T00:00:00.000Z","pTdyCnt":3,"gradeRecord":[0,1],"ext":{"signMap":{},"signIds":[]}}""");
        Assert.True(JsonNode.DeepEquals(expected, decoded), decoded?.ToJsonString());
    }
}
